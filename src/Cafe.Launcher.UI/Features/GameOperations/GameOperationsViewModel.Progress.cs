using System;
using System.ComponentModel;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal partial class GameOperationsViewModel
{
    private static readonly PropertyChangedEventArgs[] FloatingTaskPresentationProperties =
    [
        new(nameof(IsTaskCardVisible)),
        new(nameof(ShowTaskPercent)),
        new(nameof(ShowTaskProgress)),
        new(nameof(CompactTaskTitle)),
        new(nameof(CompactTaskSummary)),
        new(nameof(CompactTaskSpeed)),
        new(nameof(TaskActionText))
    ];

    private static readonly PropertyChangedEventArgs IsTaskStalledChangedArgs = new(nameof(IsTaskStalled));
    private static readonly PropertyChangedEventArgs PrimaryActionTextChangedArgs = new(nameof(PrimaryActionText));
    private static readonly PropertyChangedEventArgs PrimaryActionIconChangedArgs = new(nameof(PrimaryActionIcon));

    private bool taskIsInstall;
    private bool isTaskWindowPresenting = true;
    private bool isTaskSurfaceUnobscured = true;
    private bool pendingTaskNotification;

    public bool IsTaskStalled => activityTracker.IsTaskStalled;
    public bool IsTaskCardVisible => HasTask && !IsInstallPreparing;
    public bool ShowTaskPercent => IsTaskExecuting && !IsProgressIndeterminate;
    public bool ShowTaskProgress => IsTaskExecuting;
    public string TaskActionText => progressFormatter.FormatTaskActionText(
        IsTaskStopping,
        IsPaused,
        IsTaskStalled,
        activityTracker.DisplayedProgressStage,
        taskKind,
        taskIsInstall,
        activityTracker.CurrentProgress);
    public string CompactTaskTitle => progressFormatter.FormatCompactTaskTitle(
        HasTaskResult,
        TaskTitle,
        IsTaskStopping,
        IsPaused,
        IsTaskStalled,
        activityTracker.DisplayedProgressStage,
        activityTracker.CurrentProgress);
    public string CompactTaskSummary => progressFormatter.FormatCompactTaskSummary(
        HasTaskResult,
        TaskMessage,
        IsTaskStopping,
        IsTaskStalled,
        IsPaused,
        activityTracker.CurrentProgress,
        ProgressSize,
        ProgressDetail);
    public string CompactTaskSpeed => !IsTaskExecuting || IsPaused || IsTaskStopping || IsTaskStalled
        || activityTracker.CurrentProgress?.Stage != GameOperationStage.Downloading
        || activityTracker.CurrentProgress.IsCheckingDownload ? "" : ProgressSpeed;

    /// <summary>Only the foreground window can display a result toast; hidden results wait for restoration.</summary>
    public void SetTaskSurfaceVisibility(bool windowPresenting, bool unobscured)
    {
        isTaskWindowPresenting = windowPresenting;
        isTaskSurfaceUnobscured = unobscured;
        if (!windowPresenting || !pendingTaskNotification || !HasTaskResult) return;
        pendingTaskNotification = false;
        ShowTaskResultNotification();
    }

    private void StartTaskActivity()
    {
        if (activityTracker.Start())
        {
            OnPropertyChanged(IsTaskStalledChangedArgs);
        }
    }

    private void ResetTaskPauseMeasurement()
    {
        if (activityTracker.ResetPauseMeasurement())
        {
            OnPropertyChanged(IsTaskStalledChangedArgs);
        }
    }

    /// <summary>Checks elapsed time since measured work, never treating repainting as progress.</summary>
    internal void CheckTaskActivity(TimeSpan idleTime, TimeSpan? transferIdleTime = null)
    {
        if (!IsTaskExecuting || IsPaused || IsTaskStopping) return;

        var check = activityTracker.CheckTaskActivity(idleTime, transferIdleTime, ProgressSpeed);
        if (check.StallChanged)
        {
            OnPropertyChanged(IsTaskStalledChangedArgs);
        }

        if (check.TransferDisplayChanged && check.ZeroSpeedText is not null)
        {
            ProgressSpeed = check.ZeroSpeedText;
        }

        if (!check.StallChanged && !check.TransferDisplayChanged)
        {
            return;
        }

        RefreshFloatingTaskPresentation();
        if (check.StallChanged)
        {
            OnPropertyChanged(PrimaryActionTextChangedArgs);
            OnPropertyChanged(PrimaryActionIconChangedArgs);
        }
    }

    private void ApplyFileActivity(GameOperationProgress progress)
    {
        var update = activityTracker.RecordProgress(progress);
        if (update.StallChanged)
        {
            OnPropertyChanged(IsTaskStalledChangedArgs);
        }

        if (update.SpeedUpdated)
        {
            ProgressSpeed = update.FormattedSpeed;
        }
    }

    private void RefreshFloatingTaskPresentation()
    {
        foreach (var args in FloatingTaskPresentationProperties)
        {
            OnPropertyChanged(args);
        }
    }
}
