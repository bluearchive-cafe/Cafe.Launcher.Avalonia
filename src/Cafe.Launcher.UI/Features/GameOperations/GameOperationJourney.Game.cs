using System;
using System.IO;
using Cafe.Launcher.Core.Helpers;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal sealed partial class GameOperationJourney
{
    /// <summary>校验启动器状态后启动游戏。</summary>
    public async Task StartGameAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await RunBusyAsync("Game launch failed.", LocalizationKeys.GameLaunchFailed, async () =>
        {
            var admission = GameOperationAttempt.Evaluate(GameOperation.Launch, snapshot);
            var launchResult = admission.Attempt is { } attempt
                ? await executor.LaunchAsync(attempt)
                : new GameLaunchResult.Rejected(snapshot.RuntimeState);
            var feedback = launchResultFormatter.Format(launchResult);
            host.Present(new GameOperationPresentation.LaunchCheck(feedback.LaunchCheck));

            if (launchResult is GameLaunchResult.RuntimeCompleted { Outcome.Success: true } started)
            {
                await diagnostics.MessageAsync("GameLaunch", feedback.Diagnostic);
                // 会话看护从这一刻接管「游戏到底起没起来」：原生启动时宿主即游戏，
                // 运行器启动时要等游戏进程家族现身。
                sessionMonitor.BeginSession(
                    started.Outcome.RunnerId ?? "",
                    started.KnownExeNames,
                    snapshot.LocalGame.GamePath);
                StartGameWindowStateAction(snapshot, started);
                await ApplyAfterLaunchBehaviorAsync(snapshot.Settings.AfterLaunchBehavior);
            }
            else
            {
                // 启动校验发现文件损坏时直接弹出修复确认框，避免用户仅看到 Toast 后再手动寻找修复入口。
                // 修复会执行完整的 CRC-64 校验，因为启动预检仅比对文件大小，等长但内容损坏的文件需要哈希校验才能识别。
                if (launchResult is GameLaunchResult.ValidationFailed { Validation.HasDamagedFiles: true })
                {
                    host.Present(new GameOperationPresentation.RepairConfirmation(localizer.T(LocalizationKeys.LaunchDamageRepairPrompt)));
                }
                else
                {
                    toastService.ShowWarning(feedback.Message);
                }

                await diagnostics.WarningAsync("GameLaunch", feedback.Diagnostic);
                if (feedback.DiagnosticException is not null)
                {
                    await diagnostics.ErrorAsync("GameLaunch", feedback.DiagnosticException);
                }
            }
        });
    }

    /// <summary>
    /// 最大化/最小化模式需等待游戏窗口创建后才能由操作系统应用窗口状态，
    /// 因此在后台异步监视，避免阻塞启动流程和 Toast 提示。
    /// </summary>
    private void StartGameWindowStateAction(LauncherStatusSnapshot snapshot, GameLaunchResult.RuntimeCompleted started)
    {
        if (gameWindowStateService is not { } service
            || snapshot.Settings.GameWindowMode is not (GameWindowModes.Maximized or GameWindowModes.Minimized)
            || windowStateCancellation.IsCancellationRequested)
        {
            return;
        }

        var query = new RunningGameQuery(started.KnownExeNames, snapshot.LocalGame.GamePath);
        CancellationTokenSource? previousRun;
        CancellationTokenSource runSource;
        Task runTask;
        lock (windowStateSync)
        {
            if (windowStateCancellation.IsCancellationRequested)
            {
                return;
            }

            previousRun = activeWindowStateRun;
            runSource = CancellationTokenSource.CreateLinkedTokenSource(windowStateCancellation.Token);
            activeWindowStateRun = runSource;
            runTask = ApplyGameWindowStateAsync(service, snapshot.Settings.GameWindowMode, query, runSource.Token);
            windowStateTasks.Add(runTask);
        }

        _ = runTask.ContinueWith(
            _ =>
            {
                lock (windowStateSync)
                {
                    windowStateTasks.Remove(runTask);
                    if (ReferenceEquals(activeWindowStateRun, runSource))
                    {
                        activeWindowStateRun = null;
                    }
                }
                runSource.Dispose();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        // 取消前一次启动遗留的窗口监视器，避免两个监视器同时争抢游戏窗口状态。
        try
        {
            previousRun?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task ApplyGameWindowStateAsync(
        IGameWindowStateService service,
        string windowMode,
        RunningGameQuery query,
        CancellationToken cancellationToken)
    {
        try
        {
            await service.ApplyAsync(windowMode, query, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 启动器关闭时静默取消有界窗口监视器，不向用户报错。
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync(
                "GameLaunch",
                "Applying the game window state failed: " + exception.Message,
                CancellationToken.None);
        }
    }

    /// <summary>
    /// 按用户配置的启动后行为处理主窗口。默认行为为最小化到托盘，未识别的值回退到该分支
    /// （配置规范化已过滤未知值，默认分支仅兜底代码中直接构造的快照）。
    /// </summary>
    private async Task ApplyAfterLaunchBehaviorAsync(string behavior)
    {
        switch (behavior)
        {
            case AfterLaunchBehaviors.KeepOpen:
                toastService.ShowSuccess(localizer.T(LocalizationKeys.GameLaunched));
                break;
            case AfterLaunchBehaviors.Exit:
                // 窗口即将退出，先留出短暂间隔让用户看到 Toast（与最小化路径保持一致）。
                toastService.ShowSuccess(localizer.T(LocalizationKeys.GameLaunchedExiting));
                await delayAsync(AfterLaunchToastBeat);
                host.Present(new GameOperationPresentation.Window(GameOperationWindowAction.Exit));
                break;
            default:
                toastService.ShowSuccess(localizer.T(LocalizationKeys.GameLaunchedMinimized));
                await delayAsync(AfterLaunchToastBeat);
                host.Present(new GameOperationPresentation.Window(GameOperationWindowAction.Minimize));
                break;
        }
    }

    /// <summary>
    /// 会话看护判成「启动失败」后的呈现规则：先恢复窗口再报错——Toast 渲染在
    /// 窗口内，窗口还最小化在托盘就等于没报。退出码原样透传，不做成败解读之外的修辞。
    /// </summary>
    public void NotifySessionStartFailed(GameLaunchExitInfo? exit)
    {
        host.Present(new GameOperationPresentation.Window(GameOperationWindowAction.Show));
        toastService.ShowError(localizer.F(LocalizationKeys.GameSessionStartFailed, exit?.ExitCode ?? -1));
        _ = diagnostics.WarningAsync(
            "GameLaunch",
            $"Session monitor: the host process exited with code {exit?.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} "
            + $"after {exit?.Duration.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"} s "
            + "and the game process family never appeared.");
    }

    /// <summary>
    /// 会话看护判成「游戏已退出」后的窗口恢复规则：
    /// 启动后窗口策略为最小化时自动还原窗口，不弹 Toast；其余策略保持静默。
    /// </summary>
    public void NotifySessionExited(LauncherStatusSnapshot? snapshot)
    {
        if (string.Equals(
            snapshot?.Settings.AfterLaunchBehavior,
            AfterLaunchBehaviors.Minimize,
            StringComparison.Ordinal))
        {
            host.Present(new GameOperationPresentation.Window(GameOperationWindowAction.Show));
        }
    }

    /// <summary>
    /// 扫描当前运行中的游戏进程并弹出终止确认框；未检测到运行中进程且无活动会话时直接提示。
    /// </summary>
    public async Task RequestTerminateGameAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await RunBusyAsync("Game process check failed.", LocalizationKeys.TerminateGameError, async () =>
        {
            var running = await executor.FindRunningGameProcessesAsync(snapshot);
            var hasActiveSession = sessionMonitor.State is GameSessionState.Starting or GameSessionState.Running;

            if (running is null)
            {
                if (hasActiveSession)
                {
                    host.Present(new GameOperationPresentation.TerminateGameConfirmation(
                        localizer.T(LocalizationKeys.TerminateGameConfirmMessage)));
                    return;
                }

                toastService.ShowWarning(localizer.T(LocalizationKeys.GameProcessScanUnavailable));
                return;
            }

            if (running.Count == 0)
            {
                if (sessionMonitor.State == GameSessionState.Running)
                {
                    // 实时扫描已包含被跟踪宿主与整族进程：确认无运行中进程时立即收敛会话态，
                    // 避免在看护轮询窗口内把用户卡在「终止游戏」确认框上。
                    sessionMonitor.MarkExitedIfRunning();
                    toastService.Show(localizer.T(LocalizationKeys.TerminateGameNotRunning));
                    return;
                }

                if (!hasActiveSession)
                {
                    toastService.Show(localizer.T(LocalizationKeys.TerminateGameNotRunning));
                    return;
                }
            }

            var message = running.Count > 0
                ? localizer.F(
                    LocalizationKeys.TerminateGameConfirmProcessesMessage,
                    GameProcessNames.DescribeForDisplay(running))
                : localizer.T(LocalizationKeys.TerminateGameConfirmMessage);
            host.Present(new GameOperationPresentation.TerminateGameConfirmation(message));
        });
    }

    /// <summary>在用户确认后终止当前跟踪的宿主与游戏进程家族，并报告结果。</summary>
    public async Task TerminateGameAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await RunBusyAsync("Game process termination failed.", LocalizationKeys.TerminateGameError, async () =>
        {
            var terminatedSession = false;
            sessionMonitor.BeginTermination();
            try
            {
                var result = await executor.TerminateGameAsync(snapshot);
                if (result is null)
                {
                    toastService.ShowWarning(localizer.T(LocalizationKeys.GameProcessScanUnavailable));
                    await diagnostics.WarningAsync("GameProcess", "Game process termination timed out.");
                    return;
                }

                switch (result.Status)
                {
                    case GameProcessTerminationStatus.NotRunning:
                        terminatedSession = true;
                        toastService.Show(localizer.T(LocalizationKeys.TerminateGameNotRunning));
                        await diagnostics.MessageAsync("GameProcess", "Terminate requested; no running game processes found.");
                        break;
                    case GameProcessTerminationStatus.Terminated:
                        terminatedSession = true;
                        var terminatedDisplay = GameProcessNames.DescribeForDisplay(result.TerminatedProcessNames);
                        toastService.ShowSuccess(result.TerminatedProcessNames.Count > 0
                            ? localizer.F(LocalizationKeys.TerminateGameSucceeded, terminatedDisplay)
                            : localizer.T(LocalizationKeys.TerminateGameSucceededGeneric));
                        await diagnostics.MessageAsync(
                            "GameProcess",
                            string.IsNullOrWhiteSpace(result.DiagnosticDetail)
                                ? $"Terminated game processes: {terminatedDisplay}"
                                : $"Terminated game processes: {terminatedDisplay} ({result.DiagnosticDetail})");
                        break;
                    case GameProcessTerminationStatus.PartiallyTerminated:
                        var partialFailedDisplay = GameProcessNames.DescribeForDisplay(result.FailedProcessNames);
                        toastService.ShowWarning(localizer.F(LocalizationKeys.TerminateGamePartialFailure, partialFailedDisplay));
                        await diagnostics.WarningAsync(
                            "GameProcess",
                            $"Partially terminated game processes. Terminated: {GameProcessNames.DescribeForDisplay(result.TerminatedProcessNames)}; "
                            + $"Failed: {partialFailedDisplay}. {result.DiagnosticDetail}");
                        break;
                    case GameProcessTerminationStatus.Failed:
                        var failedDisplay = GameProcessNames.DescribeForDisplay(result.FailedProcessNames);
                        toastService.ShowError(localizer.F(LocalizationKeys.TerminateGameFailed, failedDisplay));
                        await diagnostics.WarningAsync(
                            "GameProcess",
                            $"Failed to terminate game processes: {failedDisplay}. {result.DiagnosticDetail}");
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(snapshot), result.Status, null);
                }
            }
            finally
            {
                sessionMonitor.EndTermination(terminatedSession);
            }
        });
    }

}
