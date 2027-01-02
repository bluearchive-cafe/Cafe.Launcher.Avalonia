using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal partial class GameOperationsViewModel : IModalContentViewModel
{
    [ObservableProperty] private bool launchWhenFinished;
    public event Action<bool, GameOperationResult>? TaskFinished;

    private readonly TaskResultReminder taskReminder;
    private GameOperationResult? taskResult;
    private GameOperationKind taskKind;
    private string taskPath = "";
    private long taskVersion;
    private CancellationTokenSource? installSizeCancellation;
    private long? installDownloadBytes;
    private bool taskCreateDesktopShortcut;
    private bool suppressTaskPresentationNotifications;

    /// <summary>请求主壳层展示非模态任务面板（遵循现有的草稿与确认框保护条件）。</summary>
    public event Action? TaskSurfaceRequested;

    [ObservableProperty] private bool createInstallDesktopShortcut = true;

    public string InstallDownloadSizeText => localizer.F(LocalizationKeys.TaskInstallDownloadSize, FormatInstallSize(installDownloadBytes));
    public string InstallRequiredSizeText
    {
        get
        {
            long? required = FileSizeFormatter.TryParseHumanReadable(currentSnapshot?.Remote.GameConfig?.DecompressionSize ?? "", out var bytes)
                ? bytes : null;
            if (installDownloadBytes is { } download) required = Math.Max(required ?? 0, download);
            return localizer.F(LocalizationKeys.TaskInstallRequiredSize, FormatInstallSize(required));
        }
    }

    private static string FormatInstallSize(long? bytes) => bytes is { } value ? $"{value / (1024d * 1024 * 1024):0.00} GB" : "—";

    [ObservableProperty] private bool isTaskDialogVisible;
    [ObservableProperty] private bool isInstallPreparing;
    [ObservableProperty] private bool isTaskExecuting;
    [ObservableProperty] private bool isTaskStopping;
    [ObservableProperty] private bool isInstallPathBusy;
    [ObservableProperty] private string installPathDraft = "";
    [ObservableProperty] private string? installPathError;

    /// <summary>由主壳层注入的目录选择回调，避免游戏操作与设置界面耦合。</summary>
    public Func<string, Task<string?>>? PickInstallPathAsync { get; set; }
    /// <summary>通过配置管理方提交用户明确选定的安装路径。</summary>
    public Func<string, Task<bool>>? CommitInstallPathAsync { get; set; }

    public bool HasTaskResult => taskResult is not null;
    public bool HasTask => IsTaskExecuting || HasTaskResult;

    /// <summary>
    /// 主按钮交给保留结果标题的条件：失败与中断结果保留任务上下文，直到关闭结果或开始下一项
    /// 任务；成功结果不再用「修复完成／安装完成」命名主按钮——Ready 时由「开始游戏」表达，
    /// 安装状态一旦变为需要更新或修复，就由当前状态重新命名，避免过期成功结果挡住新入口。
    /// 结果卡片本身仍保留，直到用户关闭或下一项任务实际开始。
    /// </summary>
    public bool IsTaskResultOnPrimary => HasTaskResult && taskResult is not { Success: true };
    public bool IsTaskResultVisible => HasTaskResult && !IsInstallPreparing;
    public bool IsTaskFailed => taskResult is { Success: false, ErrorCode: not GameOperationErrorCode.Stopped };
    public bool CanStopTask => IsTaskExecuting && !IsTaskStopping;
    public bool CanManageGame => !IsMigrating && !shell.IsBusy && !IsTaskExecuting && !IsUninstallExecuting;
    public bool IsGameSessionActive => sessionMonitor.State is GameSessionState.Starting or GameSessionState.Running;
    public bool CanTerminateGame => CanManageGame && currentSnapshot is not null;
    public bool CanRepairGame => CanManageGame && currentSnapshot is { } snapshot
        && GameOperationAttempt.Evaluate(GameOperation.Repair, snapshot).Decision == GameOperationDecision.Allowed;
    public bool CanUninstallGame => CanManageGame && currentSnapshot is { } snapshot
        && GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Decision == GameOperationDecision.Allowed;
    public bool CanLaunchTaskResult => IsTaskResultVisible && taskResult?.Success == true
        && !IsGameSessionActive
        && currentSnapshot?.RuntimeState == LauncherRuntimeState.Ready && CanManageGame;
    public bool CanRetryTask => IsTaskResultVisible && (IsTaskFailed || taskResult?.ErrorCode == GameOperationErrorCode.Stopped) && CanManageGame
        && taskResult!.ErrorCode is not (GameOperationErrorCode.PathMissing or GameOperationErrorCode.CdnConfiguration
            or GameOperationErrorCode.RemoteConfiguration or GameOperationErrorCode.GameRunning
            or GameOperationErrorCode.InsufficientDiskSpace or GameOperationErrorCode.InvalidState);
    public bool CanStartInstall => CanCommitInstall && (!shell.IsInstallBlockedByDiskSpace
        || !GamePathValidator.PathComparer.Equals(InstallPathDraft, currentSnapshot?.LocalGame.GamePath));
    public bool CanViewTaskLog => HasTask;
    public bool CanChooseInstallPath => IsInstallPreparing && !IsInstallPathBusy && CanManageGame;
    public bool CanCommitInstall => CanChooseInstallPath && !string.IsNullOrWhiteSpace(InstallPathDraft);
    public string TaskTitle => progressFormatter.FormatTaskTitle(
        IsInstallPreparing,
        IsTaskStopping,
        taskResult,
        IsTaskFailed,
        taskKind,
        taskIsInstall,
        ProgressTitle);
    public string TaskIcon => GameOperationProgressFormatter.ResolveTaskIcon(
        IsInstallPreparing,
        IsTaskStopping,
        taskResult,
        IsTaskFailed,
        IsPaused,
        IsTaskStalled,
        activityTracker.DisplayedProgressStage,
        activityTracker.CurrentProgress,
        ProgressIconKind);
    public string TaskMessage => taskResult?.Message ?? "";
    public Features.Diagnostics.ErrorDetails? TaskError => IsTaskFailed && taskResult is { } result
        ? new(TaskTitle, TaskMessage, localizer.T(result.ErrorCode is GameOperationErrorCode.Network
            or GameOperationErrorCode.CdnConfiguration or GameOperationErrorCode.RemoteConfiguration
                ? LocalizationKeys.GameNetworkAdvice : LocalizationKeys.GameOperationAdvice),
            $"{taskKind}: {result.ErrorCode}\nAffected: {result.AffectedFileCount}\nFailed: {result.FailedFileCount}")
        : null;
    public string TaskPath => IsInstallPreparing ? InstallPathDraft : taskPath;
    public string TaskCloseText => localizer.T(IsTaskExecuting ? LocalizationKeys.TaskHide : LocalizationKeys.Close);

    public string PrimaryActionText => ResolvePrimaryAction().Text;
    public string PrimaryActionIcon => ResolvePrimaryAction().Icon;
    public bool CanUsePrimaryAction => ResolvePrimaryAction().IsEnabled;

    private PrimaryActionResolution ResolvePrimaryAction()
    {
        var context = new PrimaryActionContext(
            IsTaskExecuting,
            CanLaunchTaskResult,
            IsTaskResultOnPrimary,
            CanManageGame,
            IsGameSessionActive,
            currentSnapshot?.RuntimeState,
            TaskActionText,
            TaskTitle,
            TaskIcon,
            InstallButtonText,
            InstallButtonIconKind);
        return PrimaryActionResolver.ResolvePrimaryAction(in context, localizer);
    }

    [RelayCommand]
    private async Task PrimaryActionAsync()
    {
        var action = ResolvePrimaryAction();
        if (!action.IsEnabled) return;

        switch (action.Kind)
        {
            case PrimaryActionKind.ShowTask: ShowTask(); break;
            case PrimaryActionKind.LaunchTaskResult: await LaunchTaskResultAsync(); break;
            case PrimaryActionKind.TerminateGame: await RequestTerminateGameAsync(); break;
            case PrimaryActionKind.StartGame: await StartGameAsync(); break;
            case PrimaryActionKind.OpenInstallPreparation: await OpenInstallPreparationAsync(); break;
            case PrimaryActionKind.InstallOrUpdate: await InstallOrUpdateAsync(); break;
        }
    }

    /// <summary>打开安装准备界面；在新操作正式准入执行前保留上一次任务结果。</summary>
    [RelayCommand]
    private async Task OpenInstallPreparationAsync()
    {
        if (!CanManageGame) return;
        installSizeCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        installSizeCancellation = cancellation;
        InstallPathDraft = currentSnapshot?.LocalGame.GamePath ?? "";
        CreateInstallDesktopShortcut = true;
        installDownloadBytes = null;
        IsInstallPreparing = true;
        IsTaskDialogVisible = true;
        RefreshTaskPresentation();
        try
        {
            if (currentSnapshot is not { } snapshot) return;
            var size = await executor.GetInstallDownloadSizeAsync(snapshot, cancellation.Token);
            if (cancellation.IsCancellationRequested || disposed) return;
            installDownloadBytes = size;
            RefreshTaskPresentation();
        }
        catch (OperationCanceledException) { /* 关闭安装准备界面时会同步取消只读的大小预估。 */ }
        catch (Exception) { /* 大小预估失败时保持未知占位，实际安装流程会执行独立检查。 */ }
        finally
        {
            if (ReferenceEquals(installSizeCancellation, cancellation)) installSizeCancellation = null;
        }
    }

    [RelayCommand]
    private void ShowTask()
    {
        if (!HasTask || IsInstallPreparing || IsInstallPathBusy) return;
        IsInstallPreparing = false;
        TaskSurfaceRequested?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(CanCloseTask))]
    private void CloseTask()
    {
        if (!CanCloseTask()) return;
        var wasPreparing = IsInstallPreparing;
        IsTaskDialogVisible = false;
        IsInstallPreparing = false;
        if (!wasPreparing && !IsTaskExecuting)
        {
            taskResult = null;
            taskReminder.Clear();
        }
        InstallPathError = null;
        RefreshTaskPresentation();
    }

    private bool CanCloseTask() => !IsInstallPathBusy;

    [RelayCommand]
    private async Task ChooseInstallPathAsync()
    {
        if (!IsInstallPreparing || IsInstallPathBusy || !CanManageGame || PickInstallPathAsync is null) return;
        IsInstallPathBusy = true;
        try
        {
            var picked = await PickInstallPathAsync(InstallPathDraft);
            if (!string.IsNullOrWhiteSpace(picked)) InstallPathDraft = picked;
        }
        catch (Exception) { InstallPathError = localizer.T(LocalizationKeys.GamePathUpdateFailed); }
        finally { IsInstallPathBusy = false; }
    }

    [RelayCommand]
    private async Task ConfirmInstallAsync() => await CommitInstallationAsync(install: true);

    [RelayCommand]
    private async Task IdentifyInstalledGameAsync() => await CommitInstallationAsync(install: false);

    private async Task CommitInstallationAsync(bool install)
    {
        if (!CanChooseInstallPath || (install && !CanStartInstall) || CommitInstallPathAsync is null) return;
        IsInstallPathBusy = true;
        try
        {
            if (!install)
            {
                if (PickInstallPathAsync is not { } picker) return;
                string? picked;
                try { picked = await picker(InstallPathDraft); }
                catch (Exception) { InstallPathError = localizer.T(LocalizationKeys.GamePathUpdateFailed); return; }
                if (string.IsNullOrWhiteSpace(picked)) return;
                InstallPathDraft = picked;
            }
            if (!await CommitInstallPathAsync(InstallPathDraft))
            {
                InstallPathError = localizer.T(LocalizationKeys.GamePathUpdateFailed);
                return;
            }
            InstallPathError = null;
            if (currentSnapshot is null) return;
            IsInstallPathBusy = false;
            if (install)
            {
                if (shell.IsInstallBlockedByDiskSpace) return;
                taskCreateDesktopShortcut = CreateInstallDesktopShortcut;
                await journey.InstallOrUpdateAsync(currentSnapshot, taskCreateDesktopShortcut);
            }
            else
            {
                IsTaskDialogVisible = false;
                IsInstallPreparing = false;
            }
        }
        finally { IsInstallPathBusy = false; }
    }

    [RelayCommand]
    private async Task RetryTaskAsync()
    {
        if (!CanRetryTask || currentSnapshot is null) return;
        if (!GamePathValidator.PathComparer.Equals(Path.TrimEndingDirectorySeparator(taskPath),
                Path.TrimEndingDirectorySeparator(currentSnapshot.LocalGame.GamePath)))
        {
            snackbarService.Show(localizer.T(LocalizationKeys.OperationUnavailableForCurrentState), MessageSeverity.Warning);
            return;
        }
        if (taskKind == GameOperationKind.Repair) await RepairAsync();
        else await journey.InstallOrUpdateAsync(currentSnapshot, taskCreateDesktopShortcut);
    }

    [RelayCommand]
    private async Task LaunchTaskResultAsync()
    {
        if (!CanLaunchTaskResult) return;
        await StartGameAsync();
        if (OperationError is null && !dialogs.RepairConfirm.IsVisible) CloseTask();
    }

    [RelayCommand]
    private async Task ViewTaskLogAsync()
    {
        await AsyncEvent.InvokeSequentiallyAsync(OpenLogViewerRequested);
    }

    internal void BeginTask(GameOperationKind kind, bool automatic)
    {
        var previousSuppress = suppressTaskPresentationNotifications;
        suppressTaskPresentationNotifications = true;
        try
        {
            LaunchWhenFinished = false;
            taskVersion++;
            taskResult = null;
            taskKind = kind;
            taskIsInstall = kind == GameOperationKind.Download
                && (currentSnapshot is null || currentSnapshot.RuntimeState == LauncherRuntimeState.NotInstalled);
            taskPath = currentSnapshot?.LocalGame.GamePath ?? "";
            IsTaskStopping = false;
            IsInstallPreparing = false;
            IsTaskDialogVisible = false;
            taskReminder.Clear();
            IsTaskExecuting = true;
            StartTaskActivity();
        }
        finally
        {
            suppressTaskPresentationNotifications = previousSuppress;
            if (!suppressTaskPresentationNotifications)
            {
                RefreshTaskPresentation();
            }
        }
    }

    private void CompleteTask(GameOperationResult result)
    {
        if (disposed || journey.IsShuttingDown) return;
        if (dialogs.StopConfirm.IsVisible) dialogs.StopConfirm.CancelCommand.Execute(null);
        var previousSuppress = suppressTaskPresentationNotifications;
        suppressTaskPresentationNotifications = true;
        try
        {
            if (IsTaskStopping) LaunchWhenFinished = false;
            taskResult = result;
            if (result.Success && issueKind is GameIssueKind.Launch or GameIssueKind.Folder or GameIssueKind.UpdateCheck)
                OperationError = null;
            IsTaskExecuting = false;
            IsTaskStopping = false;
            CanPauseOperation = false;
            activityTracker.Stop();
        }
        finally
        {
            suppressTaskPresentationNotifications = previousSuppress;
            if (!suppressTaskPresentationNotifications)
            {
                RefreshTaskPresentation();
            }
        }
        taskReminder.Report(result);
        TaskFinished?.Invoke(taskKind == GameOperationKind.Repair, result);
    }

    async Task IGameOperationJourneyHost.FollowUpTaskAsync()
    {
        var requested = LaunchWhenFinished;
        LaunchWhenFinished = false;
        if (requested && !disposed && !journey.IsShuttingDown && CanLaunchTaskResult
            && !string.IsNullOrWhiteSpace(taskPath)
            && GamePathValidator.PathComparer.Equals(taskPath, currentSnapshot?.LocalGame.GamePath))
            await LaunchTaskResultAsync();
    }

    private void OnShellTaskStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.IsBusy) or nameof(ShellViewModel.IsInstallBlockedByDiskSpace)) RefreshTaskPresentation();
    }

    partial void OnIsTaskExecutingChanged(bool value) => RefreshTaskPresentation();
    partial void OnIsTaskStoppingChanged(bool value) => RefreshTaskPresentation();
    partial void OnIsInstallPreparingChanged(bool value)
    {
        if (!value) installSizeCancellation?.Cancel();
        RefreshTaskPresentation();
    }
    partial void OnInstallPathDraftChanged(string value)
    {
        InstallPathError = string.IsNullOrWhiteSpace(value) ? localizer.T(LocalizationKeys.GamePathUpdateFailed) : null;
        RefreshTaskPresentation();
    }
    partial void OnIsInstallPathBusyChanged(bool value)
    {
        CloseTaskCommand.NotifyCanExecuteChanged();
        RefreshTaskPresentation();
    }

    private static readonly PropertyChangedEventArgs[] TaskProgressPresentationProperties =
    [
        new(nameof(TaskTitle)),
        new(nameof(TaskIcon)),
        new(nameof(PrimaryActionText)),
        new(nameof(PrimaryActionIcon))
    ];

    private static readonly PropertyChangedEventArgs[] TaskPresentationProperties =
    [
        new(nameof(HasTask)),
        new(nameof(HasTaskResult)),
        new(nameof(IsTaskResultOnPrimary)),
        new(nameof(IsTaskResultVisible)),
        new(nameof(IsTaskFailed)),
        new(nameof(IsGameSessionActive)),
        new(nameof(CanTerminateGame)),
        new(nameof(CanRepairGame)),
        new(nameof(CanUninstallGame)),
        new(nameof(CanStopTask)),
        new(nameof(CanManageGame)),
        new(nameof(CanUsePrimaryAction)),
        new(nameof(CanLaunchTaskResult)),
        new(nameof(CanRetryTask)),
        new(nameof(CanStartInstall)),
        new(nameof(CanChooseInstallPath)),
        new(nameof(CanViewTaskLog)),
        new(nameof(CanCommitInstall)),
        new(nameof(TaskTitle)),
        new(nameof(TaskIcon)),
        new(nameof(TaskMessage)),
        new(nameof(TaskError)),
        new(nameof(TaskPath)),
        new(nameof(InstallDownloadSizeText)),
        new(nameof(InstallRequiredSizeText)),
        new(nameof(TaskCloseText)),
        new(nameof(PrimaryActionText)),
        new(nameof(PrimaryActionIcon))
    ];

    private void RefreshTaskProgressPresentation()
    {
        foreach (var args in TaskProgressPresentationProperties)
        {
            OnPropertyChanged(args);
        }

        RefreshFloatingTaskPresentation();
    }

    private void RefreshTaskPresentation()
    {
        if (suppressTaskPresentationNotifications)
        {
            return;
        }

        RefreshFloatingTaskPresentation();
        foreach (var args in TaskPresentationProperties)
        {
            OnPropertyChanged(args);
        }
    }
}
