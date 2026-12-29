using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal readonly record struct TaskActivityUpdate(
    bool StallChanged,
    bool SpeedUpdated,
    string FormattedSpeed);

internal readonly record struct TaskActivityCheckResult(
    bool StallChanged,
    bool TransferDisplayChanged,
    string? ZeroSpeedText);

/// <summary>
/// Tracks active task progress monotonicity, EMA download speed smoothing,
/// stall detection, and the UI-thread activity timer lifecycle.
/// </summary>
internal sealed class TaskActivityTracker : IDisposable
{
    private readonly Action<TimeSpan> onActivityTick;
    private DispatcherTimer? taskActivityTimer;
    // 同阶段进度单调钳制状态（AUD-PERF-006）：见 ClampProgress。
    private GameOperationStage displayedProgressStage = GameOperationStage.Idle;
    private int displayedProgressFloor;
    private long lastTaskActivity;
    private long lastTransferActivity;
    private GameOperationProgress? currentProgress;
    private double smoothedDownloadRate;
    private bool isTaskStalled;

    public TaskActivityTracker(Action<TimeSpan> onActivityTick)
    {
        this.onActivityTick = onActivityTick;
    }

    public GameOperationStage DisplayedProgressStage => displayedProgressStage;

    public GameOperationProgress? CurrentProgress => currentProgress;

    public bool IsTaskStalled => isTaskStalled;

    public void ResetProgressStage()
    {
        displayedProgressStage = GameOperationStage.Idle;
        displayedProgressFloor = 0;
    }

    /// <summary>
    /// 并行校验/下载的进度回调由多个线程池线程经 Dispatcher.Post 汇入，到达次序
    /// 不保证递增：递增与回调非原子，百分比可瞬时回退（AUD-PERF-006）。同一阶段
    /// 内钳制为单调；阶段切换时重置下界——新阶段（含重试轮经 VerificationRetry
    /// 折返 FileCheck）合法地从低百分比重新开始。
    /// </summary>
    public int ClampProgress(GameOperationStage stage, int rawProgress)
    {
        var value = Math.Clamp(rawProgress, 0, 100);
        if (stage != displayedProgressStage)
        {
            displayedProgressStage = stage;
            displayedProgressFloor = 0;
        }
        else if (value < displayedProgressFloor)
        {
            value = displayedProgressFloor;
        }

        displayedProgressFloor = value;
        return value;
    }

    public bool Start()
    {
        currentProgress = null;
        smoothedDownloadRate = 0;
        var stallChanged = isTaskStalled;
        isTaskStalled = false;
        lastTaskActivity = lastTransferActivity = Stopwatch.GetTimestamp();
        if (Application.Current is not null)
        {
            if (taskActivityTimer is null)
            {
                // 无参 DispatcherTimer 绑定调用线程的 Dispatcher（Avalonia 12）：先断言在 UI 线程。
                Dispatcher.UIThread.VerifyAccess();
                taskActivityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                taskActivityTimer.Tick += OnTaskActivityTick;
            }

            taskActivityTimer.Start();
        }

        return stallChanged;
    }

    public void Stop() => taskActivityTimer?.Stop();

    public bool ResetPauseMeasurement()
    {
        lastTaskActivity = lastTransferActivity = Stopwatch.GetTimestamp();
        smoothedDownloadRate = 0;
        var stallChanged = isTaskStalled;
        isTaskStalled = false;
        return stallChanged;
    }

    /// <summary>Checks elapsed time since measured work, never treating repainting as progress.</summary>
    public TaskActivityCheckResult CheckTaskActivity(
        TimeSpan idleTime,
        TimeSpan? transferIdleTime,
        string currentProgressSpeed)
    {
        var stalled = idleTime >= TimeSpan.FromSeconds(30);
        var stallChanged = isTaskStalled != stalled;
        if (stallChanged)
        {
            isTaskStalled = stalled;
        }

        var transferDisplayChanged = false;
        string? zeroSpeedText = null;
        if (currentProgress?.Stage == GameOperationStage.Downloading
            && (transferIdleTime ?? Stopwatch.GetElapsedTime(lastTransferActivity)) >= TimeSpan.FromSeconds(3))
        {
            var zeroSpeed = $"{FileSizeFormatter.Format(0)}/s";
            if (!string.Equals(currentProgressSpeed, zeroSpeed, StringComparison.Ordinal))
            {
                zeroSpeedText = zeroSpeed;
                transferDisplayChanged = true;
            }

            smoothedDownloadRate = 0;
        }

        return new TaskActivityCheckResult(stallChanged, transferDisplayChanged, zeroSpeedText);
    }

    public TaskActivityUpdate RecordProgress(GameOperationProgress progress)
    {
        var previous = currentProgress;
        var stallChanged = false;
        if (previous is null || previous.Stage != progress.Stage || previous.IsPaused != progress.IsPaused
            || progress.ActivitySequence > previous.ActivitySequence || progress.ProcessedFileCount > previous.ProcessedFileCount
            || progress.DownloadedSize != previous.DownloadedSize || progress.Progress > previous.Progress)
        {
            lastTaskActivity = Stopwatch.GetTimestamp();
            if (isTaskStalled)
            {
                isTaskStalled = false;
                stallChanged = true;
            }
        }

        var speedUpdated = false;
        var formattedSpeed = "";
        if (progress.Stage == GameOperationStage.Downloading && !progress.IsPaused && !progress.IsCheckingDownload)
        {
            if (previous?.Stage != progress.Stage)
            {
                smoothedDownloadRate = 0;
            }

            if (progress.BytesPerSecond > 0
                && (previous is null || previous.Stage != progress.Stage || previous.DownloadedSize != progress.DownloadedSize))
            {
                smoothedDownloadRate = smoothedDownloadRate <= 0
                    ? progress.BytesPerSecond
                    : .25 * progress.BytesPerSecond + .75 * smoothedDownloadRate;
                lastTransferActivity = Stopwatch.GetTimestamp();
            }

            formattedSpeed = smoothedDownloadRate > 0 ? $"{FileSizeFormatter.Format((long)smoothedDownloadRate)}/s" : "";
            speedUpdated = true;
        }
        else
        {
            smoothedDownloadRate = 0;
        }

        currentProgress = progress;
        return new TaskActivityUpdate(stallChanged, speedUpdated, formattedSpeed);
    }

    public void Dispose()
    {
        if (taskActivityTimer is null)
        {
            return;
        }

        taskActivityTimer.Stop();
        taskActivityTimer.Tick -= OnTaskActivityTick;
        taskActivityTimer = null;
    }

    private void OnTaskActivityTick(object? sender, EventArgs e) =>
        onActivityTick(Stopwatch.GetElapsedTime(lastTaskActivity));
}
