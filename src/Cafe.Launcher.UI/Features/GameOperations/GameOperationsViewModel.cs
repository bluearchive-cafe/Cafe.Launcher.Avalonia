using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>游戏操作后端与运行时协作者聚合。</summary>
internal sealed record GameOperationBackends(
    IGameOperationExecutor Executor,
    IGameShortcutService ShortcutService,
    IGameSessionMonitor SessionMonitor,
    ILauncherSettingsService? SettingsService = null,
    IGameWindowStateService? WindowStateService = null,
    GameMigrationService? Migration = null,
    SettingsEditor? MigrationEditor = null);

/// <summary>游戏操作表现层与宿主环境协作者聚合。</summary>
internal sealed record GameOperationPresentationServices(
    LocalizationService Localizer,
    SnackbarService SnackbarService,
    ILauncherDiagnostics Diagnostics,
    ShellViewModel Shell,
    DialogsViewModel Dialogs,
    IErrorDiagnostics ErrorHandling,
    IWindowMetricsService? WindowMetrics = null,
    Func<TimeSpan, Task>? DelayAsync = null);

internal partial class GameOperationsViewModel : ObservableObject, IGameOperationJourneyHost, IGameOperationActivity, IDisposable, ILanguageAwarePresentation
{
    /// <summary>
    /// 暂停/恢复按钮的两个图标名。按「按钮此刻提供什么」命名而不是按状态命名：暂停态下按钮
    /// 提供的是恢复，因此显示播放图标——按状态命名会让这个极性在读代码时看不出来。
    /// </summary>
    private const string PauseIcon = "Pause";

    private const string ResumeIcon = "Play";

    private readonly GameOperationJourney journey;
    private readonly GameOperationProgressFormatter progressFormatter;
    private readonly TaskActivityTracker activityTracker;
    private readonly IGameOperationExecutor executor;
    private readonly IGameSessionMonitor sessionMonitor;
    private readonly LocalizationService localizer;
    private readonly SnackbarService snackbarService;
    private readonly DialogsViewModel dialogs;
    private readonly ShellViewModel shell;
    private readonly IWindowMetricsService? windowMetrics;
    private readonly ILauncherSettingsService? settingsService;
    private LauncherStatusSnapshot? currentSnapshot;
    private long runningStateVersion;
    private long sessionStateVersion;
    private bool disposed;
    private long uninstallRequestId;
    private long uninstallPresentationVersion;

    /// <summary>卸载扫描期间尚无分母，显示不定进度；删除阶段显示实际百分比。</summary>
    [ObservableProperty]
    private bool isProgressIndeterminate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInstallPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsControlPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsProgressPanelVisible))]
    [NotifyPropertyChangedFor(nameof(IsAnyPanelVisible))]
    private GameOperationPanelMode panelMode = GameOperationPanelMode.Install;

    public bool IsInstallPanelVisible => PanelMode == GameOperationPanelMode.Install;

    public bool IsControlPanelVisible => PanelMode == GameOperationPanelMode.Control;

    public bool IsProgressPanelVisible => PanelMode == GameOperationPanelMode.Progress;

    /// <summary>
    /// 单一操作任务面板的入场动画锚点：只要任一面板状态占据容器就保持为 true，
    /// 避免状态切换时重复播放一次性入场动画。
    /// </summary>
    public bool IsAnyPanelVisible =>
        PanelMode is GameOperationPanelMode.Install
            or GameOperationPanelMode.Control
            or GameOperationPanelMode.Progress;

    [ObservableProperty]
    private string installButtonText = "";

    [ObservableProperty]
    private string installButtonIconKind = "Download";

    [ObservableProperty]
    private string installButtonToolTip = "";

    [ObservableProperty]
    private string progressTitle = "";

    [ObservableProperty]
    private string progressIconKind = "Sync";

    [ObservableProperty]
    private int progressValue;

    [ObservableProperty]
    private string progressDetail = "";

    [ObservableProperty]
    private string progressSpeed = "";

    [ObservableProperty]
    private string progressSize = "";

    [ObservableProperty]
    private bool isPaused;

    /// <summary>卸载确认、执行与结果共用的特性表面。</summary>
    public UninstallDialogViewModel Uninstall { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ManagementError))]
    private Features.Diagnostics.ErrorDetails? operationError;
    private GameIssueKind issueKind;

    // 这些操作也可从设置中的「当前安装」发起，面板打开时同一错误应在操作处可见。
    public Features.Diagnostics.ErrorDetails? ManagementError =>
        issueKind is GameIssueKind.Folder or GameIssueKind.Uninstall ? OperationError : null;

    [RelayCommand]
    private void DismissOperationError() => OperationError = null;

    /// <summary>扫描与删除期间禁止关闭窗口或发起正常退出。</summary>
    public bool IsUninstallExecuting => Uninstall.IsExecuting;

    /// <summary>
    /// 底部状态行中的会话项：启动中/运行中/已退出/未能启动。
    /// 空闲时只隐藏会话项，不影响同一行的校验、网络、下载源与版本。
    /// </summary>
    [ObservableProperty]
    private string gameSessionStateText = "";

    [ObservableProperty]
    private bool isGameSessionVisible;

    [ObservableProperty]
    private bool canPauseOperation;

    [ObservableProperty]
    private string pauseResumeText = "";

    [ObservableProperty]
    private string pauseResumeIcon = PauseIcon;

    /// <summary>操作完成后需要刷新主壳层状态时触发。</summary>
    public event Func<GameOperationsRefreshMode, Task>? RefreshRequested;

    /// <summary>失败处理或任务视图需要打开日志查看器时触发。</summary>
    public event Func<Task>? OpenLogViewerRequested;

    /// <summary>游戏成功启动且启动后策略为最小化时触发。</summary>
    public event Action? MinimizeRequested;

    /// <summary>游戏成功启动且启动后策略为退出时触发。</summary>
    public event Action? ExitRequested;

    /// <summary>
    /// 需要将启动器窗口恢复到前台时触发（例如会话看护判定启动失败需展示错误提示，或启动后最小化策略下游戏已退出）。
    /// </summary>
    public event Action? ShowRequested;

    bool IGameOperationJourneyHost.IsBusy => journey.IsShuttingDown || shell.IsBusy || IsTaskExecuting || IsInstallPathBusy || IsMigrating;

    LauncherStatusSnapshot? IGameOperationJourneyHost.CurrentSnapshot => currentSnapshot;

    internal GameOperationsViewModel(
        GameOperationBackends backends,
        GameOperationPresentationServices presentation)
    {
        executor = backends.Executor;
        localizer = presentation.Localizer;
        snackbarService = presentation.SnackbarService;
        taskReminder = new TaskResultReminder(snackbarService, localizer, () => TaskTitle, ShowTask);
        dialogs = presentation.Dialogs;
        shell = presentation.Shell;
        windowMetrics = presentation.WindowMetrics;
        settingsService = backends.SettingsService;
        migration = backends.Migration;
        migrationEditor = backends.MigrationEditor;
        shell.PropertyChanged += OnShellTaskStateChanged;
        sessionMonitor = backends.SessionMonitor;
        progressFormatter = new GameOperationProgressFormatter(localizer);
        activityTracker = new TaskActivityTracker(idleTime => CheckTaskActivity(idleTime));
        InstallButtonText = localizer.T(LocalizationKeys.InstallGame);
        journey = new GameOperationJourney(
            backends.Executor,
            backends.ShortcutService,
            backends.SessionMonitor,
            presentation.Localizer,
            presentation.SnackbarService,
            presentation.Diagnostics,
            presentation.ErrorHandling,
            presentation.DelayAsync ?? Task.Delay,
            this,
            backends.WindowStateService);
        journey.IsRunningChanged += OnInstallationIsRunningChanged;
        sessionMonitor.StateChanged += OnGameSessionStateChanged;
        dialogs.RepairConfirm.Confirmed += RepairAsync;
        dialogs.TerminateGameConfirm.Confirmed += TerminateGameAsync;
        Uninstall = new UninstallDialogViewModel(localizer, ConfirmUninstallAsync,
            () => AsyncEvent.InvokeSequentiallyAsync(OpenLogViewerRequested),
            journey.OpenGameFolder, journey.MeasureUninstallFootprintAsync);
        Uninstall.PropertyChanged += OnUninstallPresentationChanged;
        dialogs.StopConfirm.Confirmed += PerformStop;
    }

    public void RefreshLocalizedText()
    {
        ApplyPausePresentation();
        if (activityTracker.CurrentProgress is { } current)
        {
            ProgressTitle = progressFormatter.ResolveProgressPresentation(current.OperationKind).Title;
            ProgressDetail = IsTaskStopping ? localizer.T(LocalizationKeys.TaskStopping)
                : IsPaused ? localizer.T(LocalizationKeys.Paused) : progressFormatter.FormatProgressDetail(current);
        }
        RefreshTaskPresentation();
        taskReminder.Refresh();
        Uninstall.RefreshLocalizedText();
        if (sessionMonitor.State is not GameSessionState.Idle)
        {
            // 语言切换时状态行跟着换词；只重排文案，不重放 StartFailed 的恢复与报错
            // ——那是状态变化时刻的一次性动作。
            ApplySessionStatePresentation();
        }

        if (string.IsNullOrWhiteSpace(ProgressTitle))
        {
            ProgressTitle = localizer.T(LocalizationKeys.Preparing);
        }
    }

    /// <summary>获取打开目录、修复和卸载命令共用的实际游戏安装路径。</summary>
    public string GameManagementPath => currentSnapshot?.LocalGame.GamePath ?? "";

    public void ApplySnapshot(LauncherStatusSnapshot snapshot)
    {
        if (currentSnapshot is { } previous)
        {
            if (!GamePathValidator.PathComparer.Equals(previous.LocalGame.GamePath, snapshot.LocalGame.GamePath))
            {
                OperationError = null;
                taskReminder.Clear();
            }
            else if ((issueKind == GameIssueKind.Runtime && !previous.Settings.GameRuntime.HasSameSettingsState(snapshot.Settings.GameRuntime))
                || (issueKind == GameIssueKind.UpdateCheck && snapshot.RuntimeState is LauncherRuntimeState.Ready or LauncherRuntimeState.UpdateAvailable))
            {
                OperationError = null;
            }
        }
        currentSnapshot = snapshot;
        OnPropertyChanged(nameof(GameManagementPath));
        InstallButtonText = snapshot.RuntimeState switch
        {
            LauncherRuntimeState.NotInstalled => localizer.T(LocalizationKeys.InstallGame),
            LauncherRuntimeState.Corrupted => localizer.T(LocalizationKeys.Repair),
            LauncherRuntimeState.IoFailure or LauncherRuntimeState.RemoteUnavailable => localizer.T(LocalizationKeys.Refresh),
            _ => localizer.T(LocalizationKeys.UpdateGame)
        };
        InstallButtonIconKind = snapshot.RuntimeState switch
        {
            LauncherRuntimeState.NotInstalled => "Download",
            LauncherRuntimeState.Corrupted => "Tools",
            LauncherRuntimeState.IoFailure or LauncherRuntimeState.RemoteUnavailable => "Refresh",
            _ => "Update"
        };
        InstallButtonToolTip = shell.IsInstallBlockedByDiskSpace
            ? shell.InstallDiskSpaceMessage
            : InstallButtonText;
        InstallOrUpdateCommand.NotifyCanExecuteChanged();
        SetIdlePanels(snapshot);
        RefreshTaskPresentation();
    }

    public void SetIdlePanels(LauncherStatusSnapshot? snapshot)
    {
        CanPauseOperation = false;
        PanelMode = snapshot?.RuntimeState == LauncherRuntimeState.Ready
            ? GameOperationPanelMode.Control
            : GameOperationPanelMode.Install;
    }

    private void PrepareOperation(GameOperationPresentation.Preparing preparing)
    {
        shell.IsBusy = true;
        if (IsUninstallExecuting)
        {
            return;
        }
        BeginTask(preparing.Kind, preparing.Automatic);
        PanelMode = GameOperationPanelMode.Progress;
        activityTracker.ResetProgressStage();
        ProgressTitle = localizer.T(LocalizationKeys.Preparing);
        ProgressIconKind = progressFormatter.ResolveProgressPresentation(GameOperationKind.Idle).IconKind;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        ProgressDetail = localizer.T(LocalizationKeys.BuildingFileList);
        ProgressSpeed = "";
        ProgressSize = "";
        IsPaused = false;
        CanPauseOperation = false;
        ApplyPausePresentation();
        RefreshTaskPresentation();
    }

    /// <summary>
    /// 暂停/恢复这一对呈现（按钮文案与图标）由 <see cref="IsPaused"/> 一处推导。
    /// </summary>
    /// <remarks>
    /// 此前这个三元表达式在语言切换、准备复位、命令切换与进度回调四处各写一遍，图标名
    /// 「Pause」「Play」也散在各处——改一次文案要在四个地方对齐。调用方只需先落 <see cref="IsPaused"/>。
    /// </remarks>
    private void ApplyPausePresentation()
    {
        PauseResumeText = IsPaused ? localizer.T(LocalizationKeys.Resume) : localizer.T(LocalizationKeys.Pause);
        PauseResumeIcon = IsPaused ? ResumeIcon : PauseIcon;
    }

    void IGameOperationJourneyHost.Present(GameOperationPresentation update)
    {
        if (disposed) return;
        if (!Dispatcher.UIThread.CheckAccess() && Application.Current is not null)
        {
            Dispatcher.UIThread.Post(() => ((IGameOperationJourneyHost)this).Present(update));
            return;
        }
        switch (update)
        {
            case GameOperationPresentation.Busy busy: shell.IsBusy = busy.Value; break;
            case GameOperationPresentation.Preparing preparing: PrepareOperation(preparing); break;
            case GameOperationPresentation.Completed completed: CompleteTask(completed.Value); break;
            case GameOperationPresentation.Progress progress when IsTaskExecuting || IsUninstallExecuting: ApplyProgress(progress.Value); break;
            case GameOperationPresentation.Snapshot snapshot: ApplySnapshot(snapshot.Value); break;
            case GameOperationPresentation.LaunchCheck check: shell.SetLaunchCheckResult(check.Message); break;
            case GameOperationPresentation.Issue issue:
                if (issue.Value is not null || issue.Kind == issueKind)
                {
                    issueKind = issue.Kind;
                    OperationError = issue.Value;
                }
                break;
            case GameOperationPresentation.RepairConfirmation confirmation: dialogs.RepairConfirm.Show(confirmation.Message); break;
            case GameOperationPresentation.TerminateGameConfirmation confirmation: dialogs.TerminateGameConfirm.Show(confirmation.Message); break;
            case GameOperationPresentation.UninstallConfirmation confirmation:
                uninstallRequestId = confirmation.RequestId;
                uninstallPresentationVersion = Uninstall.Open(confirmation.Value);
                break;
            case GameOperationPresentation.UninstallSize size when size.RequestId == uninstallRequestId:
                Uninstall.ApplyFootprint(uninstallPresentationVersion, size.Value);
                break;
            case GameOperationPresentation.UninstallExecuting:
                taskReminder.Clear();
                OperationError = null;
                taskResult = null;
                IsTaskDialogVisible = false;
                RefreshTaskPresentation();
                Uninstall.BeginExecution();
                break;
            case GameOperationPresentation.UninstallCompleted completed: Uninstall.Complete(completed.Value); break;
            case GameOperationPresentation.Window { Action: GameOperationWindowAction.Minimize }: MinimizeRequested?.Invoke(); break;
            case GameOperationPresentation.Window { Action: GameOperationWindowAction.Exit }: ExitRequested?.Invoke(); break;
            case GameOperationPresentation.Window { Action: GameOperationWindowAction.Show }: ShowRequested?.Invoke(); break;
        }
    }

    Task<bool> IGameOperationJourneyHost.RefreshAsync(GameOperationsRefreshMode mode)
    {
        if (RefreshRequested is null)
        {
            return Task.FromResult(false);
        }

        return RefreshAndReportAsync(mode);
    }

    private async Task<bool> RefreshAndReportAsync(GameOperationsRefreshMode mode)
    {
        await AsyncEvent.InvokeSequentiallyAsync(RefreshRequested, mode);
        return true;
    }

    [RelayCommand]
    private async Task StartGameAsync()
    {
        if (currentSnapshot is { } snapshot)
        {
            // 复制一份快照再写入启动瞬间的设置与窗口尺寸，不污染其他回调共享的 currentSnapshot。
            var launchSnapshot = new LauncherStatusSnapshot
            {
                Settings = settingsService is not null
                    ? await settingsService.ReadAsync()
                    : snapshot.Settings,
                LocalGame = snapshot.LocalGame,
                Remote = snapshot.Remote,
                RuntimeState = snapshot.RuntimeState,
                CheckedAt = snapshot.CheckedAt
            };
            if (launchSnapshot.Settings.GameWindowMode == GameWindowModes.Windowed
                && launchSnapshot.Settings.GameWindowSizeMode == GameWindowSizeModes.FollowLauncher)
            {
                var clientSize = windowMetrics?.GetPhysicalClientSize();
                launchSnapshot.LauncherClientWidth = clientSize?.Width;
                launchSnapshot.LauncherClientHeight = clientSize?.Height;
            }

            await journey.StartGameAsync(launchSnapshot);
        }
    }

    [RelayCommand]
    private async Task CheckForGameUpdateAsync()
    {
        if (currentSnapshot is not null)
            await journey.CheckForUpdateAsync(currentSnapshot);
    }

    [RelayCommand]
    private async Task CreateGameShortcutAsync()
    {
        if (currentSnapshot is not null)
            await journey.CreateDesktopShortcutAsync(currentSnapshot);
    }

    [RelayCommand]
    private void OpenGameFolder()
    {
        if (currentSnapshot is not null)
        {
            journey.OpenGameFolder(currentSnapshot);
        }
    }

    private bool CanInstallOrUpdate() => !shell.IsInstallBlockedByDiskSpace;

    [RelayCommand(CanExecute = nameof(CanInstallOrUpdate))]
    private async Task InstallOrUpdateAsync()
    {
        if (currentSnapshot is not null)
        {
            taskCreateDesktopShortcut = false;
            await journey.InstallOrUpdateAsync(currentSnapshot);
        }
    }

    [RelayCommand]
    private async Task RequestRepairAsync()
    {
        if (currentSnapshot is not null)
        {
            // 闸门与确认框都在旅程里：请求时与确认后两道闸门同址，展示层不再各写一遍
            // 判定与渲染。
            await journey.RequestRepairAsync(currentSnapshot);
        }
    }

    public async Task RepairAsync()
    {
        // 确认框点过之后状态可能又变了：那道闸门现在与请求时的同址（GameOperationJourney），
        // 展示层不再各写一遍，也不再各自记住要把它报出来。
        if (currentSnapshot is not null)
        {
            await journey.RepairAsync(currentSnapshot);
        }
    }

    [RelayCommand]
    private async Task RequestTerminateGameAsync()
    {
        if (currentSnapshot is not null)
        {
            await journey.RequestTerminateGameAsync(currentSnapshot);
        }
    }

    public async Task TerminateGameAsync()
    {
        if (currentSnapshot is not null)
        {
            await journey.TerminateGameAsync(currentSnapshot);
        }
    }

    [RelayCommand]
    private void RequestStop()
    {
        if (IsTaskExecuting && !IsTaskStopping)
        {
            dialogs.ShowStopConfirm();
        }
    }

    /// <summary>
    /// 按意图停止活动工作流。检查点去留是域内策略：调用方只说为什么停，
    /// 由 <see cref="ToStopReason"/> 翻译成下载模块的停止原因。
    /// </summary>
    public void StopOperation(GameOperationStopIntent intent) => journey.Stop(ToStopReason(intent));

    /// <summary>拒绝新的游戏操作并等待下载、修复、续传和任务重试的完整收尾。</summary>
    public Task PrepareForShutdownAsync() => journey.PrepareForShutdownAsync();

    private static DownloadStopReason ToStopReason(GameOperationStopIntent intent) => intent switch
    {
        GameOperationStopIntent.UserStop => DownloadStopReason.UserRequested,
        GameOperationStopIntent.ProcessExit => DownloadStopReason.ApplicationExit,
        _ => throw new ArgumentOutOfRangeException(nameof(intent), intent, "Unhandled stop intent.")
    };

    public Task PerformStop()
    {
        if (IsTaskExecuting)
        {
            IsTaskStopping = true;
            CanPauseOperation = false;
            ProgressDetail = localizer.T(LocalizationKeys.TaskStopping);
        }
        journey.PerformStop();
        return Task.CompletedTask;
    }

    [RelayCommand]
    public void PauseResume()
    {
        if (!CanPauseOperation || IsTaskStopping)
        {
            return;
        }

        if (journey.IsPaused)
        {
            ResetTaskPauseMeasurement();
            journey.Resume();
            IsPaused = false;
            ApplyPausePresentation();
            ProgressDetail = localizer.T(LocalizationKeys.Downloading);
        }
        else
        {
            journey.Pause();
            ResetTaskPauseMeasurement();
            IsPaused = true;
            ApplyPausePresentation();
            ProgressDetail = localizer.T(LocalizationKeys.Paused);
            ProgressSpeed = "";
        }
        RefreshTaskPresentation();
    }

    [RelayCommand]
    private async Task RequestUninstallAsync()
    {
        if (journey.IsShuttingDown || currentSnapshot is null || shell.IsBusy || Uninstall.IsVisible)
        {
            return;
        }

        await journey.RequestUninstallAsync(currentSnapshot);
    }

    public async Task ConfirmUninstallAsync()
    {
        if (journey.IsShuttingDown || !Uninstall.IsConfirmation || !Uninstall.IsVisible
            || Uninstall.Snapshot is not { } snapshot) return;
        var scope = Uninstall.IsCompatibilitySelected
            ? UninstallScope.GameDirectoryAndManagedCompatibility : UninstallScope.GameDirectory;
        await journey.ConfirmUninstallAsync(snapshot, scope);
    }

    private void OnUninstallPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UninstallDialogViewModel.IsExecuting))
        {
            OnPropertyChanged(nameof(IsUninstallExecuting));
            // 刷新可能在卸载到达终态前先清除主壳层的忙碌标记，因此卸载执行态变化时也需刷新派生的操作绑定。
            RefreshTaskPresentation();
        }
    }

    public async Task ResumePersistedDownloadAsync(CancellationToken cancellationToken)
    {
        if (currentSnapshot is not null)
            await journey.ResumePersistedAsync(currentSnapshot, cancellationToken);
    }

    public bool IsDownloadRunning => journey.IsDownloadRunning;

    public void ApplyProgress(GameOperationProgress progress)
    {
        if (disposed || journey.IsShuttingDown)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            if (Application.Current is null)
            {
                ApplyProgressCore(progress);
                return;
            }

            var version = taskVersion;
            var wasExecuting = IsTaskExecuting;
            Dispatcher.UIThread.Post(() =>
            {
                if (version == taskVersion && (!wasExecuting || IsTaskExecuting || IsUninstallExecuting)) ApplyProgress(progress);
            });
            return;
        }

        ApplyProgressCore(progress);
    }

    private void ApplyProgressCore(GameOperationProgress progress)
    {
        if (progress.OperationKind == GameOperationKind.Uninstall)
        {
            Uninstall.ApplyProgress(progress);
            return;
        }
        if (!IsTaskExecuting && HasTaskResult) return;
        if (!IsTaskExecuting) BeginTask(progress.OperationKind, automatic: true);
        if (IsTaskStopping) return;
        PanelMode = GameOperationPanelMode.Progress;
        ProgressValue = activityTracker.ClampProgress(progress.Stage, progress.Progress);
        IsProgressIndeterminate = progress.Progress < 0 || (progress.IsCheckingDownload && !progress.IsPaused)
            || progress.Stage is GameOperationStage.Idle or GameOperationStage.DiskCheck or GameOperationStage.ApplyingFiles
                or GameOperationStage.DownloadCompleted or GameOperationStage.RepairCompleted;
        var progressPresentation = progressFormatter.ResolveProgressPresentation(progress.OperationKind);
        ProgressTitle = progressPresentation.Title;
        ProgressIconKind = progressPresentation.IconKind;
        ProgressDetail = progressFormatter.FormatProgressDetail(progress);
        var clearsDownloadMetrics = progress.Stage is
            GameOperationStage.RepairConfirmation or GameOperationStage.Paused
            or GameOperationStage.DiskCheck or GameOperationStage.VerificationRetry
            or GameOperationStage.VerificationFailed;
        var isActiveDownloadTransfer = progress.Stage == GameOperationStage.Downloading
            && !progress.IsPaused
            && !progress.IsCheckingDownload;
        ProgressSize = progress.TotalSize > 0 && (!clearsDownloadMetrics || progress.IsPaused || progress.Stage == GameOperationStage.Paused)
            ? $"{FileSizeFormatter.Format(progress.DownloadedSize)} / {FileSizeFormatter.Format(progress.TotalSize)}"
            : "";
        if (!isActiveDownloadTransfer)
        {
            ProgressSpeed = clearsDownloadMetrics || progress.BytesPerSecond <= 0
                ? ""
                : $"{FileSizeFormatter.Format(progress.BytesPerSecond)}/s";
        }
        IsPaused = progress.IsPaused;
        CanPauseOperation = progress.CanPause;
        ApplyPausePresentation();
        ApplyFileActivity(progress);
        RefreshTaskProgressPresentation();
    }

    private void OnInstallationIsRunningChanged()
    {
        var version = Interlocked.Increment(ref runningStateVersion);
        if (disposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess() && Application.Current is not null)
        {
            Dispatcher.UIThread.Post(() => NotifyDownloadRunningChanged(version));
            return;
        }

        NotifyDownloadRunningChanged(version);
    }

    private void NotifyDownloadRunningChanged(long version)
    {
        if (disposed || version != Interlocked.Read(ref runningStateVersion))
        {
            return;
        }

        OnPropertyChanged(nameof(IsDownloadRunning));
    }

    private void OnGameSessionStateChanged()
    {
        var version = Interlocked.Increment(ref sessionStateVersion);
        if (disposed)
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess() && Application.Current is not null)
        {
            Dispatcher.UIThread.Post(() => HandleGameSessionStateChanged(version));
            return;
        }

        HandleGameSessionStateChanged(version);
    }

    private void HandleGameSessionStateChanged(long version)
    {
        if (disposed || version != Interlocked.Read(ref sessionStateVersion))
        {
            return;
        }

        ApplySessionStatePresentation();
        RefreshTaskPresentation();
        if (sessionMonitor.State == GameSessionState.StartFailed)
        {
            // 规则在旅程里：先恢复窗口再报错，报错文案与状态行同源。
            journey.NotifySessionStartFailed(sessionMonitor.LastSessionExit);
        }
        else if (sessionMonitor.State == GameSessionState.Exited)
        {
            // 启动后窗口策略为最小化时，游戏退出后自动还原窗口。
            journey.NotifySessionExited(currentSnapshot);
        }
    }

    /// <summary>
    /// 状态行只描述，不表态：<see cref="GameSessionState.StartFailed"/> 的恢复窗口与
    /// 错误提示只在状态变化时触发，语言切换时不重复打开。
    /// </summary>
    private void ApplySessionStatePresentation()
    {
        GameSessionStateText = progressFormatter.FormatSessionStateText(sessionMonitor.State, sessionMonitor.LastSessionExit);
        IsGameSessionVisible = sessionMonitor.State is not GameSessionState.Idle;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        migrationCancellation?.Cancel();
        taskReminder.Clear();
        activityTracker.Dispose();
        installSizeCancellation?.Cancel();
        shell.PropertyChanged -= OnShellTaskStateChanged;
        journey.IsRunningChanged -= OnInstallationIsRunningChanged;
        sessionMonitor.StateChanged -= OnGameSessionStateChanged;
        dialogs.RepairConfirm.Confirmed -= RepairAsync;
        dialogs.TerminateGameConfirm.Confirmed -= TerminateGameAsync;
        Uninstall.PropertyChanged -= OnUninstallPresentationChanged;
        dialogs.StopConfirm.Confirmed -= PerformStop;
        journey.Dispose();
    }

}
