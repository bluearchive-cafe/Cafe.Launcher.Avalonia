using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public sealed partial class GameOperationsViewModelTests
{
    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, LocalizationKeys.Downloading)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download, LocalizationKeys.TaskUpdating)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, LocalizationKeys.Repairing)]
    public void FloatingTask_UsesTaskSpecificActionWithoutOpeningAModal(LauncherRuntimeState runtime, GameOperationKind kind, LocalizationKeys label)
    {
        var context = CreateContext();
        context.ViewModel.ApplySnapshot(new LauncherStatusSnapshot { RuntimeState = runtime });
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = kind, Stage = GameOperationStage.Downloading, Progress = 42 });
        Assert.True(context.ViewModel.IsTaskCardVisible);
        Assert.False(context.ViewModel.IsTaskDialogVisible);
        var reveals = 0;
        context.ViewModel.TaskSurfaceRequested += () => reveals++;
        Assert.Equal(context.Localizer.T(label), context.ViewModel.PrimaryActionText);
        context.ViewModel.PrimaryActionCommand.Execute(null);
        Assert.Equal(1, reveals);
        Assert.False(context.ViewModel.IsTaskDialogVisible);
    }

    [Fact]
    public void FileReadProgress_ResetsStallEvenWhenIntegerPercentageIsUnchanged()
    {
        var context = CreateContext();
        var first = new GameOperationProgress { OperationKind = GameOperationKind.Repair, Stage = GameOperationStage.FileCheck,
            Progress = 42, ActivitySequence = 1, TotalFileCount = 10 };
        context.ViewModel.ApplyProgress(first);
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(31));
        Assert.True(context.ViewModel.IsTaskStalled);
        context.ViewModel.ApplyProgress(first);
        Assert.True(context.ViewModel.IsTaskStalled);
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = first.OperationKind, Stage = first.Stage,
            Progress = 42, ActivitySequence = 2, TotalFileCount = 10 });
        Assert.False(context.ViewModel.IsTaskStalled);
        Assert.Equal(42, context.ViewModel.ProgressValue);
        Assert.Equal(context.Localizer.F(LocalizationKeys.TaskProcessedFiles, 0, 10), context.ViewModel.CompactTaskSummary);
    }

    [Fact]
    public void PausedTask_DoesNotBecomeStalledOrShowDownloadEstimates()
    {
        var context = CreateContext();
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Paused, IsPaused = true, DownloadedSize = 20, TotalSize = 100 });
        context.ViewModel.CheckTaskActivity(TimeSpan.FromMinutes(5));
        Assert.False(context.ViewModel.IsTaskStalled);
        Assert.Empty(context.ViewModel.CompactTaskSpeed);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskDownloadPaused), context.ViewModel.PrimaryActionText);
        Assert.Equal("20B / 100B", context.ViewModel.CompactTaskSummary);
    }

    [Fact]
    public void StaleDownloadSpeed_StaysClearedDuringFileReadsUntilMoreBytesTransfer()
    {
        var context = CreateContext();
        var progress = new GameOperationProgress { OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading, DownloadedSize = 100, TotalSize = 1000,
            BytesPerSecond = 100, ActivitySequence = 1 };
        context.ViewModel.ApplyProgress(progress);
        Assert.NotEmpty(context.ViewModel.ProgressSpeed);
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        Assert.Equal("0B/s", context.ViewModel.ProgressSpeed);
        // 当某个传输阻塞时，其他文件仍可能继续读取；其快照会保留上次测得的速率，但不得借此恢复已过期的下载速度。
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = progress.OperationKind,
            Stage = progress.Stage, DownloadedSize = 100, TotalSize = 1000, BytesPerSecond = 100, ActivitySequence = 2 });
        Assert.Empty(context.ViewModel.ProgressSpeed);
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = progress.OperationKind,
            Stage = progress.Stage, DownloadedSize = 200, TotalSize = 1000, BytesPerSecond = 100 });
        Assert.NotEmpty(context.ViewModel.ProgressSpeed);
    }

    [Fact]
    public void FloatingTask_UsesFileCountsAndMarksPostDownloadChecksIndeterminate()
    {
        var context = CreateContext();
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading, Progress = 100, IsCheckingDownload = true, TotalFileCount = 5, ProcessedFileCount = 2 });
        Assert.Equal(context.Localizer.F(LocalizationKeys.TaskProcessedFiles, 2, 5), context.ViewModel.CompactTaskSummary);
        Assert.True(context.ViewModel.IsProgressIndeterminate);
        Assert.False(context.ViewModel.ShowTaskPercent);
        Assert.Empty(context.ViewModel.CompactTaskSpeed);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskChecking), context.ViewModel.PrimaryActionText);
        Assert.Equal(context.Localizer.T(LocalizationKeys.VerifyingDownloadedFiles), context.ViewModel.ProgressDetail);
        Assert.Equal("Magnify", context.ViewModel.PrimaryActionIcon);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair)]
    public void FloatingTask_DownloadShowsTransferredAndTotalSizeWithoutOpeningDetails(LauncherRuntimeState runtime, GameOperationKind kind)
    {
        var context = CreateContext();
        context.ViewModel.ApplySnapshot(new LauncherStatusSnapshot { RuntimeState = runtime });
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = kind,
            Stage = GameOperationStage.Downloading, DownloadedSize = 10 * 1024 * 1024, TotalSize = 20 * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024, Progress = 50 });
        Assert.Equal("10MB / 20MB", context.ViewModel.CompactTaskSummary);
        Assert.Equal("2MB/s", context.ViewModel.CompactTaskSpeed);
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = kind,
            Stage = GameOperationStage.Paused, IsPaused = true, DownloadedSize = 10 * 1024 * 1024, TotalSize = 20 * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024, Progress = 50 });
        Assert.Equal("10MB / 20MB", context.ViewModel.CompactTaskSummary);
        Assert.Empty(context.ViewModel.CompactTaskSpeed);
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 0)]
    public void TaskResult_OnlyNotifiesWhenObscuredAndQueuesWhileHidden(bool windowVisible, bool unobscured, int immediate)
    {
        var context = CreateContext();
        var notices = SubscribeToasts(context);
        context.ViewModel.SetTaskSurfaceVisibility(windowVisible, unobscured);
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download });
        ((IGameOperationJourneyHost)context.ViewModel).Present(new GameOperationPresentation.Completed(new GameOperationResult { Success = true }));
        Assert.Equal(immediate, notices.Count);
        context.ViewModel.SetTaskSurfaceVisibility(true, true);
        context.ViewModel.SetTaskSurfaceVisibility(true, true);
        Assert.Equal(windowVisible ? immediate : 1, notices.Count);
        Assert.True(context.ViewModel.HasTaskResult);
        Assert.False(context.ViewModel.IsTaskDialogVisible);
    }

    [Fact]
    public void ClosedResult_DoesNotDeliverAnOldQueuedNotificationAfterRestore()
    {
        var context = CreateContext();
        var notices = SubscribeToasts(context);
        context.ViewModel.SetTaskSurfaceVisibility(false, false);
        context.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download });
        ((IGameOperationJourneyHost)context.ViewModel).Present(new GameOperationPresentation.Completed(new GameOperationResult { Success = true }));
        context.ViewModel.CloseTaskCommand.Execute(null);
        context.ViewModel.SetTaskSurfaceVisibility(true, true);
        Assert.Empty(notices);
        Assert.False(context.ViewModel.IsTaskCardVisible);
    }

    [Fact]
    public void CheckTaskActivity_WhenPresentationStateUnchanged_DoesNotEmitRedundantNotifications()
    {
        var context = CreateContext();
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            DownloadedSize = 100,
            TotalSize = 1000,
            BytesPerSecond = 100,
            ActivitySequence = 1
        });

        var notifications = new List<string?>();
        context.ViewModel.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        // 既未停滞也未传输空闲：不应触发任何属性变更通知。
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        Assert.Empty(notifications);

        // 传输进入空闲（>= 3 秒）：将速度清零一次并刷新悬浮任务卡。
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
        Assert.NotEmpty(notifications);
        Assert.Equal("0B/s", context.ViewModel.ProgressSpeed);

        // 后续 tick 中速度已清零且仍未停滞：不应再触发通知。
        notifications.Clear();
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));
        Assert.Empty(notifications);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.UpdateCheck, LocalizationKeys.TaskChecking)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, GameOperationStage.RepairCheck, LocalizationKeys.TaskChecking)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, GameOperationStage.FileCheck, LocalizationKeys.TaskVerifying)]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.VerificationRetry, LocalizationKeys.TaskRetrying)]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.Idle, LocalizationKeys.Preparing)]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.DiskCheck, LocalizationKeys.Preparing)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, GameOperationStage.RepairConfirmation, LocalizationKeys.Preparing)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, GameOperationStage.ApplyingFiles, LocalizationKeys.Repairing)]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.ApplyingFiles, LocalizationKeys.TaskInstalling)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download, GameOperationStage.ApplyingFiles, LocalizationKeys.TaskUpdating)]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, GameOperationStage.DownloadCompleted, LocalizationKeys.TaskInstalling)]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, GameOperationStage.RepairCompleted, LocalizationKeys.Repairing)]
    public void TaskActionText_MapsEveryStageAndOperationKind(
        LauncherRuntimeState runtimeState,
        GameOperationKind kind,
        GameOperationStage stage,
        LocalizationKeys expectedKey)
    {
        var context = CreateContext();
        context.ViewModel.ApplySnapshot(new LauncherStatusSnapshot { RuntimeState = runtimeState });
        context.ViewModel.BeginTask(kind, automatic: false);
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = kind,
            Stage = stage
        });

        Assert.Equal(context.Localizer.T(expectedKey), context.ViewModel.TaskActionText);
    }

    [Theory]
    [InlineData(GameOperationStage.Idle, false, LocalizationKeys.Preparing)]
    [InlineData(GameOperationStage.UpdateCheck, false, LocalizationKeys.TaskChecking)]
    [InlineData(GameOperationStage.RepairCheck, false, LocalizationKeys.TaskChecking)]
    [InlineData(GameOperationStage.FileCheck, false, LocalizationKeys.TaskVerifying)]
    [InlineData(GameOperationStage.VerificationRetry, false, LocalizationKeys.TaskRetrying)]
    [InlineData(GameOperationStage.ApplyingFiles, false, LocalizationKeys.TaskFinishing)]
    [InlineData(GameOperationStage.DownloadCompleted, false, LocalizationKeys.TaskFinishing)]
    [InlineData(GameOperationStage.RepairCompleted, false, LocalizationKeys.TaskFinishing)]
    [InlineData(GameOperationStage.Downloading, false, LocalizationKeys.Downloading)]
    [InlineData(GameOperationStage.Downloading, true, LocalizationKeys.TaskVerifying)]
    public void CompactTaskTitle_MapsEveryActiveStage(
        GameOperationStage stage,
        bool isCheckingDownload,
        LocalizationKeys expectedKey)
    {
        var context = CreateContext();
        context.ViewModel.BeginTask(GameOperationKind.Download, automatic: false);
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = stage,
            IsCheckingDownload = isCheckingDownload
        });

        Assert.Equal(context.Localizer.T(expectedKey), context.ViewModel.CompactTaskTitle);
    }

    [Fact]
    public void CompactTaskPresentation_CoversStoppingPausedStalledResultAndDetailFallback()
    {
        var context = CreateContext();
        context.ViewModel.ApplySnapshot(ReadySnapshot());
        context.ViewModel.BeginTask(GameOperationKind.Repair, automatic: false);

        // 非下载阶段且未提供 TotalFileCount 时，摘要回退为 ProgressDetail。
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Repair,
            Stage = GameOperationStage.FileCheck,
            TotalFileCount = 0
        });
        Assert.Equal(context.ViewModel.ProgressDetail, context.ViewModel.CompactTaskSummary);

        // 停滞状态会更新标题、摘要和操作文案，并清空速度。
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(35));
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskWaitingProgress), context.ViewModel.CompactTaskTitle);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskNoProgress), context.ViewModel.CompactTaskSummary);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskWaitingProgress), context.ViewModel.TaskActionText);
        Assert.Empty(context.ViewModel.CompactTaskSpeed);

        // 暂停状态优先级高于停滞标题。
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Repair,
            Stage = GameOperationStage.Paused,
            IsPaused = true
        });
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskDownloadPaused), context.ViewModel.CompactTaskTitle);

        // 执行期间，正在停止状态具有最高优先级。
        context.ViewModel.IsTaskStopping = true;
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskStopping), context.ViewModel.CompactTaskTitle);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskFinishing), context.ViewModel.CompactTaskSummary);
        Assert.Equal(context.Localizer.T(LocalizationKeys.TaskStopping), context.ViewModel.TaskActionText);
        Assert.Empty(context.ViewModel.CompactTaskSpeed);

        // 完成后展示 TaskTitle 与 TaskMessage。
        ((IGameOperationJourneyHost)context.ViewModel).Present(new GameOperationPresentation.Completed(
            new GameOperationResult { Success = true, Message = "all verified" }));
        Assert.Equal(context.ViewModel.TaskTitle, context.ViewModel.CompactTaskTitle);
        Assert.Equal("all verified", context.ViewModel.CompactTaskSummary);
    }

    [Fact]
    public void CheckTaskActivity_IgnoresIdleOrStoppingTasksAndEmitsRecoveryNotifications()
    {
        var context = CreateContext();

        // 没有正在执行的任务时，CheckTaskActivity 不执行任何操作。
        context.ViewModel.CheckTaskActivity(TimeSpan.FromMinutes(1));
        Assert.False(context.ViewModel.IsTaskStalled);

        context.ViewModel.BeginTask(GameOperationKind.Download, automatic: false);
        context.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            DownloadedSize = 100,
            TotalSize = 1000,
            BytesPerSecond = 100
        });

        // 先进入停滞状态，再通过较短的 idleTime 恢复。
        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(35));
        Assert.True(context.ViewModel.IsTaskStalled);

        var changedProperties = new List<string?>();
        context.ViewModel.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        context.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(1));
        Assert.False(context.ViewModel.IsTaskStalled);
        Assert.Contains(nameof(GameOperationsViewModel.PrimaryActionText), changedProperties);
        Assert.Contains(nameof(GameOperationsViewModel.PrimaryActionIcon), changedProperties);

        // 处于停止中状态时，CheckTaskActivity 直接返回，不标记为停滞。
        context.ViewModel.IsTaskStopping = true;
        context.ViewModel.CheckTaskActivity(TimeSpan.FromMinutes(2));
        Assert.False(context.ViewModel.IsTaskStalled);
    }
}
