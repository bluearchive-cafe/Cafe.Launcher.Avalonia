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

    /// <summary>前台切换和模态栈变化都重新判断，避免恢复窗口时重复提示已可见的结果。</summary>
    public void SetTaskSurfaceVisibility(bool windowPresenting, bool unobscured, bool awaitingDecision = false) =>
        taskReminder.SetVisibility(windowPresenting, unobscured, awaitingDecision);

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

    /// <summary>检查自上次实际工作推进以来经过的时间，判定任务是否停滞以及下载速率是否归零，不把界面重绘视为进度推进。</summary>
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
