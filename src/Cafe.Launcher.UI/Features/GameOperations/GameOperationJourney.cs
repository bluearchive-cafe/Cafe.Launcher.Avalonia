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
/// Owns the journey rules for launch, install, repair, and uninstall:
/// state validation, confirmations, retry, refresh, and notifications.
/// The presentation module (GameOperationsViewModel) stays pure — state
/// binding, progress mapping, and thin command delegation — and drives
/// refresh / log-viewer / minimize through the host interface.
/// </summary>
internal sealed partial class GameOperationJourney : IDisposable
{
    /// <summary>Forwards installation running-state changes to the presentation host.</summary>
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
    private readonly ToastService toastService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly IErrorHandlingService errorHandling;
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
        sessionMonitor.StateChanged -= OnSessionMonitorStateChanged;
        if (!windowStateCancellation.IsCancellationRequested)
        {
            windowStateCancellation.Cancel();
        }
        lifetime.Dispose();
    }

    /// <summary>
    /// Cancels the active window-state watcher once the monitored game session is over; a
    /// windowed watch otherwise stays alive for the whole session (including title-screen
    /// transitions). Launching again replaces and cancels the old watcher separately.
    /// </summary>
    private void OnSessionMonitorStateChanged()
    {
        if (sessionMonitor.State is not (GameSessionState.Exited or GameSessionState.StartFailed))
        {
            return;
        }

        CancellationTokenSource? activeRun;
        lock (windowStateSync)
        {
            activeRun = activeWindowStateRun;
        }

        try
        {
            activeRun?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The watcher finished and disposed its source just before this notification.
        }
    }

    private IDisposable? TryBeginOperation() => lifetime.TryBegin();

    /// <summary>
    /// The toast gets one short beat to be read before the window is taken away by the
    /// minimize-to-tray or exit that follows; both post-launch arms share the same beat.
    /// </summary>
    private static readonly TimeSpan AfterLaunchToastBeat = TimeSpan.FromMilliseconds(600);

    /// <summary>Initializes the execution seam and presentation host for game operations.</summary>
    public GameOperationJourney(
        IGameOperationExecutor executor,
        IGameShortcutService shortcutService,
        IGameSessionMonitor sessionMonitor,
        LocalizationService localizer,
        ToastService toastService,
        ILauncherDiagnostics diagnostics,
        IErrorHandlingService errorHandling,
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
        this.toastService = toastService;
        this.diagnostics = diagnostics;
        this.errorHandling = errorHandling;
        this.host = host;
        this.gameWindowStateService = gameWindowStateService;
        // A windowed watch lives as long as the game session; when the session ends (game
        // exited or the host died before the family appeared) that watch is released.
        sessionMonitor.StateChanged += OnSessionMonitorStateChanged;
    }

    /// <summary>Gets whether a download or repair workflow is currently running.</summary>
    public bool IsDownloadRunning => executor.IsDownloadRunning;

    /// <summary>Gets whether the active download workflow is paused.</summary>
    public bool IsPaused => executor.IsPaused;

    private void ShowOperationUnavailable() =>
        GameOperationRejections.WarnUnavailable(localizer, toastService);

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

        toastService.Show(localizer.F(LocalizationKeys.InstallOverExistingContentNotice, gamePath));
    }

    /// <summary>
    /// 修复的两道闸门（请求时与确认后）共用同一判据与同一处渲染：返回 true 表示已拒绝并已报出，
    /// 调用方直接中止。准入仍由 <see cref="GameOperationAttempt.Evaluate"/> 判定，这里只处理「被拒绝
    /// 对修复意味着什么」——就地警告并停下（ADR-027）。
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
            await errorHandling.HandleErrorAsync("Post-operation refresh failed.", exception,
                new ErrorHandlingOptions { ShowToast = false });
            return false;
        }
    }

    private void ReportUpdateCheck(LauncherStatusSnapshot snapshot)
    {
        var latestVersion = snapshot.Remote.GameConfig?.GameLatestVersion ?? localizer.T(LocalizationKeys.Unknown);
        switch (snapshot.RuntimeState)
        {
            case LauncherRuntimeState.UpdateAvailable:
                toastService.Show(localizer.F(LocalizationKeys.GameCheckUpdateAvailable, latestVersion));
                break;
            case LauncherRuntimeState.Ready:
                toastService.ShowSuccess(localizer.F(LocalizationKeys.GameCheckUpdateUpToDate, latestVersion));
                break;
            case LauncherRuntimeState.RemoteUnavailable:
                toastService.ShowWarning(localizer.T(LocalizationKeys.GameRemoteStateUnavailable));
                break;
            case LauncherRuntimeState.NotInstalled:
                toastService.Show(localizer.T(LocalizationKeys.GameNotInstalled));
                break;
            case LauncherRuntimeState.BelowLowestVersion:
                toastService.ShowWarning(localizer.T(LocalizationKeys.GameBelowLowestVersion));
                break;
            case LauncherRuntimeState.Corrupted:
                toastService.ShowWarning(localizer.T(LocalizationKeys.GameCorruptedInstallationState));
                break;
            case LauncherRuntimeState.IoFailure:
                toastService.ShowWarning(localizer.T(LocalizationKeys.GameInstallationStateReadFailed));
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
    /// <remarks>
    /// 三个入口（启动游戏、检查更新、创建快捷方式）此前各写一遍同一段 try/catch/finally，差异只有
    /// 日志上下文与失败文案键。带 <c>refreshHandled</c> 后置处理或自定义
    /// <see cref="ErrorHandlingOptions"/> 的入口（修复、卸载、续传）仍在调用点显式展开——那些是
    /// 入口自己的语义，不是这段骨架的一部分。
    /// </remarks>
    private async Task RunBusyAsync(string errorContext, LocalizationKeys failureMessageKey, Func<Task> body)
    {
        host.Present(new GameOperationPresentation.Busy(true));

        try
        {
            await body();
        }
        catch (Exception exception)
        {
            await errorHandling.HandleErrorAsync(errorContext, exception,
                new ErrorHandlingOptions { ToastMessage = localizer.F(failureMessageKey, exception.Message) });
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
        }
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
