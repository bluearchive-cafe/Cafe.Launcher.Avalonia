using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cafe.Launcher.Core.Helpers;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 负责启动、安装、修复与卸载的业务流程编排：状态校验、用户确认、重试、刷新与通知。
/// 展示层（GameOperationsViewModel）仅保留状态绑定、进度映射与薄命令委托，
/// 并通过宿主接口驱动刷新、日志查看与窗口最小化等交互。
/// </summary>
internal sealed partial class GameOperationJourney : IDisposable
{
    /// <summary>将下载/安装运行状态变化转发给展示宿主。</summary>
    public event Action? IsRunningChanged
    {
        add => executor.IsRunningChanged += value;
        remove => executor.IsRunningChanged -= value;
    }

    private readonly IGameOperationExecutor executor;
    private readonly IGameShortcutService shortcutService;
    private readonly IGameSessionMonitor sessionMonitor;
    private readonly Func<TimeSpan, Task> delayAsync;
    private readonly LocalizationService localizer;
    private readonly GameLaunchResultFormatter launchResultFormatter;
    private readonly GameDownloadResultFormatter downloadResultFormatter;
    private readonly GameUninstallResultFormatter uninstallResultFormatter;
    private readonly SnackbarService snackbarService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly IErrorDiagnostics errorHandling;
    private readonly IGameOperationJourneyHost host;
    private readonly IGameWindowStateService? gameWindowStateService;

    private readonly ActivityLifetime lifetime = new();
    private readonly CancellationTokenSource windowStateCancellation = new();
    private readonly Lock windowStateSync = new();
    private readonly List<Task> windowStateTasks = [];
    private CancellationTokenSource? activeWindowStateRun;
    private int stopRequested;
    private long uninstallRequestId;

    /// <summary>关闭开始后不再接收新操作，已请求停止的任务仍须完成其 finally 与呈现收尾。</summary>
    public bool IsShuttingDown => lifetime.IsShuttingDown;

    /// <summary>封闭入口、取消窗口状态看护、按进程退出意图停止下载，并等待所有已进入的旅程收尾完成。</summary>
    public async Task PrepareForShutdownAsync()
    {
        Task pending = lifetime.BeginShutdown();
        windowStateCancellation.Cancel();

        // 停止只做一次：重复的停机请求只等同一个排空任务。Cancel 会同步触发回调，
        // 也不能用 IsDownloadRunning 判断是否需要等待：用户停止会先摘除会话，
        // 此时其异常处理与 finally 仍可能在运行。
        if (Interlocked.Exchange(ref stopRequested, 1) == 0)
        {
            executor.Stop(DownloadStopReason.ApplicationExit);
        }

        Task[] windowStates;
        lock (windowStateSync)
        {
            windowStates = windowStateTasks.ToArray();
        }
        await Task.WhenAll(new[] { pending }.Concat(windowStates)).ConfigureAwait(false);
    }

    /// <summary>释放后取消生命周期令牌与在途的窗口状态看护；在飞操作的租约仍会正常释放。</summary>
    public void Dispose()
    {
        if (!windowStateCancellation.IsCancellationRequested)
        {
            windowStateCancellation.Cancel();
        }
        lifetime.Dispose();
    }

    private IDisposable? TryBeginOperation() => lifetime.TryBegin();

    /// <summary>
    /// 启动后最小化到托盘或退出窗口前为 Snackbar 预留的短暂停留时间，两种启动后动作共用此间隔。
    /// </summary>
    private static readonly TimeSpan AfterLaunchSnackbarBeat = TimeSpan.FromMilliseconds(600);

    /// <summary>初始化游戏操作流程的执行边界与展示宿主。</summary>
    public GameOperationJourney(
        IGameOperationExecutor executor,
        IGameShortcutService shortcutService,
        IGameSessionMonitor sessionMonitor,
        LocalizationService localizer,
        SnackbarService snackbarService,
        ILauncherDiagnostics diagnostics,
        IErrorDiagnostics errorHandling,
        Func<TimeSpan, Task> delayAsync,
        IGameOperationJourneyHost host,
        IGameWindowStateService? gameWindowStateService = null)
    {
        this.executor = executor;
        this.shortcutService = shortcutService;
        this.sessionMonitor = sessionMonitor;
        this.delayAsync = delayAsync;
        this.localizer = localizer;
        launchResultFormatter = new GameLaunchResultFormatter(localizer);
        downloadResultFormatter = new GameDownloadResultFormatter(localizer);
        uninstallResultFormatter = new GameUninstallResultFormatter(localizer);
        this.snackbarService = snackbarService;
        this.diagnostics = diagnostics;
        this.errorHandling = errorHandling;
        this.host = host;
        this.gameWindowStateService = gameWindowStateService;
    }

    /// <summary>获取当前是否有下载或修复流程正在运行。</summary>
    public bool IsDownloadRunning => executor.IsDownloadRunning;

    /// <summary>获取当前活跃的下载流程是否处于暂停状态。</summary>
    public bool IsPaused => executor.IsPaused;

    private void ShowOperationUnavailable() =>
        GameOperationRejections.WarnUnavailable(localizer, snackbarService);

    /// <summary>
    /// 全新安装落到一个已有内容的目录上时，先说明「启动器只管清单内那部分」。判据是两件事
    /// 同时成立：状态是「未安装」（启动器不认这份安装），而目录里已经有条目（盘上还有东西）。
    /// 单独任何一件都不足以提示——空目录上的全新安装没有任何意外，已安装状态走的是更新。
    /// </summary>
    private void NotifyInstallOverExistingContent(LauncherStatusSnapshot snapshot)
    {
        if (snapshot.RuntimeState != LauncherRuntimeState.NotInstalled)
        {
            return;
        }

        var gamePath = snapshot.LocalGame.GamePath;
        if (!InstallDirectoryContent.HasEntries(gamePath))
        {
            return;
        }

        snackbarService.Show(localizer.F(LocalizationKeys.InstallOverExistingContentNotice, gamePath));
    }

    /// <summary>
    /// 修复的两道闸门（请求时与确认后）共用同一判据与同一处提示：返回 true 表示已拒绝并已提示，
    /// 调用方直接中止。准入仍由 <see cref="GameOperationAttempt.Evaluate"/> 判定，此处仅处理
    /// 修复被拒绝时的就地警告与中止。
    /// </summary>
    private bool RejectRepairIfUnavailable(LauncherStatusSnapshot snapshot)
    {
        if (GameOperationAttempt.Evaluate(GameOperation.Repair, snapshot).Decision
            != GameOperationDecision.RejectedForCurrentState)
        {
            return false;
        }

        ShowOperationUnavailable();
        return true;
    }

    private async Task ShowOperationResultAsync(GameOperationResult result)
    {
        if (IsShuttingDown) return;
        host.Present(new GameOperationPresentation.Completed(result));
        await host.FollowUpTaskAsync();
    }

    private async Task<bool> RefreshAfterTaskAsync()
    {
        try { return await RequestRefresh(GameOperationsRefreshMode.SkipPersistedResume); }
        catch (Exception exception)
        {
            await errorHandling.RecordAsync("Post-operation refresh failed.", exception);
            return false;
        }
    }

    private void ReportUpdateCheck(LauncherStatusSnapshot snapshot)
    {
        ResolveIssue(GameIssueKind.UpdateCheck);
        var latestVersion = snapshot.Remote.GameConfig?.GameLatestVersion ?? localizer.T(LocalizationKeys.Unknown);
        switch (snapshot.RuntimeState)
        {
            case LauncherRuntimeState.UpdateAvailable:
                snackbarService.Show(localizer.F(LocalizationKeys.GameCheckUpdateAvailable, latestVersion));
                break;
            case LauncherRuntimeState.Ready:
                snackbarService.Show(localizer.F(LocalizationKeys.GameCheckUpdateUpToDate, latestVersion), MessageSeverity.Success);
                break;
            case LauncherRuntimeState.RemoteUnavailable:
                ReportIssue(localizer.T(LocalizationKeys.GameRemoteStateUnavailable), snapshot.RuntimeState.ToString(), GameIssueKind.UpdateCheck);
                break;
            case LauncherRuntimeState.NotInstalled:
                snackbarService.Show(localizer.T(LocalizationKeys.GameNotInstalled));
                break;
            case LauncherRuntimeState.BelowLowestVersion:
                snackbarService.Show(localizer.T(LocalizationKeys.GameBelowLowestVersion), MessageSeverity.Warning);
                break;
            case LauncherRuntimeState.Corrupted:
                ReportIssue(localizer.T(LocalizationKeys.GameCorruptedInstallationState), snapshot.RuntimeState.ToString(), GameIssueKind.UpdateCheck);
                break;
            case LauncherRuntimeState.IoFailure:
                ReportIssue(localizer.T(LocalizationKeys.GameInstallationStateReadFailed), snapshot.RuntimeState.ToString(), GameIssueKind.UpdateCheck);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.RuntimeState, null);
        }
    }

    private Task<bool> RequestRefresh(GameOperationsRefreshMode mode) =>
        IsShuttingDown ? Task.FromResult(false) : host.RefreshAsync(mode);

    /// <summary>
    /// 无后置处理的入口共用的骨架：进入忙碌、执行、把异常按 (日志上下文, 失败文案键) 报给用户、
    /// 退出忙碌。
    /// </summary>
    private async Task RunBusyAsync(string errorContext, GameIssueKind kind, Func<Task> body)
    {
        host.Present(new GameOperationPresentation.Busy(true));

        try
        {
            await body();
        }
        catch (Exception exception)
        {
            var reason = kind switch
            {
                GameIssueKind.Launch => LocalizationKeys.GameLaunchErrorReason,
                GameIssueKind.Termination => LocalizationKeys.TerminateGameError,
                GameIssueKind.Shortcut => LocalizationKeys.GameShortcutFailed,
                GameIssueKind.UpdateCheck => LocalizationKeys.GameCheckUpdateFailed,
                _ => LocalizationKeys.GameOperationError
            };
            ReportIssue(ErrorDiagnostics.UserMessage(localizer, reason, exception),
                $"{errorContext} {ErrorDiagnostics.Describe(exception)}", kind);
            await errorHandling.RecordAsync(errorContext, exception);
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
        }
    }

    private void ResolveIssue(GameIssueKind kind) => host.Present(new GameOperationPresentation.Issue(null, kind));

    private void ReportIssue(string reason, string details, GameIssueKind kind = GameIssueKind.General, string? suggestion = null)
    {
        var (title, advice) = kind switch
        {
            GameIssueKind.Launch => (LocalizationKeys.GameLaunchErrorTitle, LocalizationKeys.GameLaunchAdvice),
            GameIssueKind.Runtime => (LocalizationKeys.GameLaunchErrorTitle, LocalizationKeys.GameRuntimeAdvice),
            GameIssueKind.Termination => (LocalizationKeys.GameTerminationTitle, LocalizationKeys.GameTerminationAdvice),
            GameIssueKind.UpdateCheck => (LocalizationKeys.GameCheckUpdateFailed, LocalizationKeys.LauncherRecoveryAdvice),
            _ => (LocalizationKeys.GameOperationError, LocalizationKeys.GameOperationAdvice)
        };
        host.Present(new GameOperationPresentation.Issue(new(localizer.T(title), reason,
            suggestion ?? localizer.T(advice), details), kind));
    }

    private bool PrepareShellOnly(LauncherStatusSnapshot? snapshot)
    {
        if (IsShuttingDown || host.IsBusy)
        {
            return false;
        }

        if (snapshot is null)
        {
            return false;
        }

        return true;
    }

    private bool PrepareOperation(LauncherStatusSnapshot snapshot, GameOperationKind kind = GameOperationKind.Download)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return false;
        }

        host.Present(new GameOperationPresentation.Preparing(kind));
        return true;
    }

    private void ApplySnapshotSafe(LauncherStatusSnapshot snapshot)
    {
        host.Present(new GameOperationPresentation.Snapshot(snapshot));
    }
}
