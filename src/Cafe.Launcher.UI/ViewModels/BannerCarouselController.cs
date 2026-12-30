using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 控制横幅轮播的自动切换调度：持有 <see cref="ICarouselTimer"/>、手动切换后的恢复延时，
/// 以及悬停、焦点、窗口可见性与降动效驱动的暂停状态机。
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

    /// <summary>获取底层轮播计时器当前是否正在运行。</summary>
    public bool IsTimerRunning => carouselTimer.IsRunning;

    /// <summary>获取当前进行中的手动切换恢复任务，供测试做确定性同步。</summary>
    public Task ResumeTask => carouselResumeTask;

    /// <summary>获取轮播自动切换当前是否处于暂停状态。</summary>
    public bool IsPaused => isMotionReduced || isBannerPointerOver || isBannerFocused;

    /// <summary>获取当前是否应显示横幅交互控件。</summary>
    public bool IsInteractionActive => !isBannerControlsSuppressed
        && (isBannerPointerOver || isBannerFocused);

    /// <summary>使用计时器、延时委托与宿主回调初始化轮播控制器。</summary>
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

    /// <summary>在内容重载前停止当前计时器并取消待执行的手动切换恢复延时。</summary>
    public void ResetForContentReload()
    {
        StopTimer();
        CancelResumeDelay();
    }

    /// <summary>停止轮播自动切换计时器。</summary>
    public void StopTimer()
    {
        carouselTimer.Stop();
    }

    /// <summary>在窗口可见、允许自动轮播且未暂停时启动自动切换计时器。</summary>
    public void StartTimer()
    {
        StopTimer();
        if (disposed || !isWindowVisible || IsPaused || !canAutoAdvance())
        {
            return;
        }

        carouselTimer.Start(TimeSpan.FromMilliseconds(getIntervalMs()), onTick);
    }

    /// <summary>更新宿主窗口当前是否对用户可见。</summary>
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

    /// <summary>更新降动效偏好并同步计时器暂停状态。</summary>
    public void SetMotionReduced(bool reduceMotion)
    {
        if (disposed)
        {
            return;
        }

        isMotionReduced = reduceMotion;
        UpdatePauseState();
    }

    /// <summary>更新指针是否悬停在横幅区域之上。</summary>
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

    /// <summary>更新键盘焦点是否位于横幅区域之内。</summary>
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

    /// <summary>在用户手动切换后暂停自动轮播，并在冷却延时后重新调度恢复。</summary>
    public void NotifyManualNavigation()
    {
        if (disposed)
        {
            return;
        }

        StopTimer();
        carouselResumeTask = ScheduleResumeAfterDelayAsync();
    }

    /// <summary>重新评估暂停与交互状态，通知宿主并按需启停计时器。</summary>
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

    /// <summary>停止计时器并取消所有待执行的恢复延时。</summary>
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
