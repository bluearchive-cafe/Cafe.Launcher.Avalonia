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
    /// <summary>Starts the game after validating the supplied launcher state.</summary>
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
                // 运行器启动时要等游戏进程家族现身（ADR-035）。
                sessionMonitor.BeginSession(
                    started.Outcome.RunnerId ?? "",
                    started.KnownExeNames,
                    snapshot.LocalGame.GamePath);
                StartGameWindowStateAction(snapshot, started);
                await ApplyAfterLaunchBehaviorAsync(snapshot.Settings.AfterLaunchBehavior);
            }
            else
            {
                // Launch verification found damaged files: offer repair directly, matching the
                // official launcher's damage prompt, instead of a toast the user has to act on by
                // finding the repair command themselves. The repair is the full CRC-64 pass rather
                // than the official's manifest-diff shortcut, because this check only compares
                // sizes — a same-size but corrupt file needs hashing to be caught.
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
    /// Maximized/minimized modes need the game window to exist before the OS can apply the state;
    /// run that watcher in the background so the launch flow and toasts never wait for the window.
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

        // Supersede an earlier launch's watcher so two watchers never fight over the game window.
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
            // Launcher shutdown cancels the bounded window watcher without user-facing noise.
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
    /// Applies the user's post-launch preference. Minimizing to tray is the shipped behavior, so an
    /// unrecognized value falls back to it — normalization already rejects unknown codes, and the
    /// default arm only covers a snapshot built in code rather than read from disk.
    /// </summary>
    private async Task ApplyAfterLaunchBehaviorAsync(string behavior)
    {
        switch (behavior)
        {
            case AfterLaunchBehaviors.KeepOpen:
                toastService.ShowSuccess(localizer.T(LocalizationKeys.GameLaunched));
                break;
            case AfterLaunchBehaviors.Exit:
                // The window is about to disappear, so the toast gets one short beat to be read
                // before the process goes away — the same beat the minimize path gives itself.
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
    /// 会话看护判成「启动失败」后的呈现规则（ADR-035）：先恢复窗口再报错——Toast 渲染在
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
    /// 会话看护判成「游戏已退出」后的窗口恢复规则（ADR-035 2026-12-09 修订）：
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
