using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// Controls banner carousel auto-advance scheduling: owns the <see cref="ICarouselTimer"/>,
/// manual-navigation resume delay, and the hover/focus/window-visibility/reduced-motion
/// pause state machine.
/// </summary>
internal sealed class BannerCarouselController : IDisposable
{
    private const int ManualNavResumeDelayMs = 5000;

    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly ICarouselTimer carouselTimer;
    private readonly Func<bool> canAutoAdvance;
    private readonly Func<int> getIntervalMs;
    private readonly Action onTick;
    private readonly Action<bool, bool> onStateChanged;

    private CancellationTokenSource? carouselDelayCts;
    private Task carouselResumeTask = Task.CompletedTask;
    private bool isMotionReduced;
    private bool isBannerPointerOver;
    private bool isBannerFocused;
    private bool isBannerControlsSuppressed;
    private bool isWindowVisible = true;
    private bool disposed;

    /// <summary>Gets whether the underlying carousel timer is currently running.</summary>
    public bool IsTimerRunning => carouselTimer.IsRunning;

    /// <summary>Gets the active manual-navigation resume operation for deterministic synchronization in tests.</summary>
    public Task ResumeTask => carouselResumeTask;

    /// <summary>Gets whether automatic carousel advancement is currently paused.</summary>
    public bool IsPaused => isMotionReduced || isBannerPointerOver || isBannerFocused;

    /// <summary>Gets whether interactive banner controls should currently be shown.</summary>
    public bool IsInteractionActive => !isBannerControlsSuppressed
        && (isBannerPointerOver || isBannerFocused);

    /// <summary>Initializes the carousel controller with its timer, delay seam, and host callbacks.</summary>
    public BannerCarouselController(
        Func<TimeSpan, CancellationToken, Task> delayAsync,
        ICarouselTimer carouselTimer,
        Func<bool> canAutoAdvance,
        Func<int> getIntervalMs,
        Action onTick,
        Action<bool, bool> onStateChanged)
    {
        this.delayAsync = delayAsync;
        this.carouselTimer = carouselTimer;
        this.canAutoAdvance = canAutoAdvance;
        this.getIntervalMs = getIntervalMs;
        this.onTick = onTick;
        this.onStateChanged = onStateChanged;
    }

    /// <summary>Stops the active timer and cancels any pending manual-navigation resume delay.</summary>
    public void ResetForContentReload()
    {
        StopTimer();
        CancelResumeDelay();
    }

    /// <summary>Stops the carousel auto-advance timer.</summary>
    public void StopTimer()
    {
        carouselTimer.Stop();
    }

    /// <summary>Starts the carousel auto-advance timer if visibility, loop, and pause conditions allow.</summary>
    public void StartTimer()
    {
        StopTimer();
        if (disposed || !isWindowVisible || IsPaused || !canAutoAdvance())
        {
            return;
        }

        carouselTimer.Start(TimeSpan.FromMilliseconds(getIntervalMs()), onTick);
    }

    /// <summary>Updates whether the host window is currently visible to the user.</summary>
    public void SetWindowVisible(bool isVisible)
    {
        if (disposed || isWindowVisible == isVisible)
        {
            return;
        }

        isWindowVisible = isVisible;
        if (isWindowVisible)
        {
            StartTimer();
        }
        else
        {
            StopTimer();
        }
    }

    /// <summary>Updates the reduced-motion preference and reconciles timer pause state.</summary>
    public void SetMotionReduced(bool reduceMotion)
    {
        if (disposed)
        {
            return;
        }

        isMotionReduced = reduceMotion;
        UpdatePauseState();
    }

    /// <summary>Updates pointer-hover state over the banner surface.</summary>
    public void SetPointerOver(bool isPointerOver, bool hideControls = false)
    {
        if (disposed)
        {
            return;
        }

        isBannerPointerOver = isPointerOver;
        isBannerControlsSuppressed = hideControls;
        UpdatePauseState();
    }

    /// <summary>Updates keyboard focus-within state over the banner surface.</summary>
    public void SetFocusWithin(bool isFocused)
    {
        if (disposed)
        {
            return;
        }

        isBannerFocused = isFocused;
        isBannerControlsSuppressed = false;
        UpdatePauseState();
    }

    /// <summary>Suspends auto-advance after manual navigation and schedules resumption after the cooldown delay.</summary>
    public void NotifyManualNavigation()
    {
        if (disposed)
        {
            return;
        }

        StopTimer();
        carouselResumeTask = ScheduleResumeAfterDelayAsync();
    }

    /// <summary>Re-evaluates pause and interaction state, notifying the host and starting or stopping the timer.</summary>
    public void UpdatePauseState()
    {
        var paused = IsPaused;
        onStateChanged(paused, IsInteractionActive);
        if (paused)
        {
            CancelResumeDelay();
            StopTimer();
        }
        else
        {
            StartTimer();
        }
    }

    /// <summary>Stops the timer and cancels any pending resume delay.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        StopTimer();
        CancelResumeDelay();
    }

    private void CancelResumeDelay()
    {
        carouselDelayCts?.Cancel();
        carouselDelayCts?.Dispose();
        carouselDelayCts = null;
    }

    private async Task ScheduleResumeAfterDelayAsync()
    {
        if (disposed)
        {
            return;
        }

        CancelResumeDelay();
        carouselDelayCts = new CancellationTokenSource();
        var token = carouselDelayCts.Token;
        try
        {
            await delayAsync(TimeSpan.FromMilliseconds(ManualNavResumeDelayMs), token);
            if (!disposed && isWindowVisible && !IsPaused && canAutoAdvance())
            {
                StartTimer();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
