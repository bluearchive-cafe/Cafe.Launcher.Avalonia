using System;
using Avalonia.Threading;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 横幅轮播的周期性计时源。生产实现运行在 Avalonia UI 线程调度器上；
/// 测试中可替换为手动触发的计时器，以在不引入真实延迟的情况下验证轮播时序逻辑。
/// </summary>
internal interface ICarouselTimer
{
    /// <summary>获取当前是否已启用周期性计时。</summary>
    bool IsRunning { get; }

    /// <summary>按 <paramref name="interval" /> 间隔启动周期性计时，并替换已有调度。</summary>
    void Start(TimeSpan interval, Action onTick);

    /// <summary>停止周期性计时；后续过期的计时事件不得再触发回调。</summary>
    void Stop();
}

/// <summary>基于 UI 调度器计时器的生产环境 <see cref="ICarouselTimer"/> 实现。</summary>
internal sealed class DispatcherCarouselTimer : ICarouselTimer
{
    private DispatcherTimer? timer;

    /// <inheritdoc />
    public bool IsRunning => timer?.IsEnabled == true;

    /// <summary>在当前 UI 调度器上启动周期性计时，并替换已有调度。</summary>
    /// <exception cref="InvalidOperationException">从非 Avalonia UI 线程调用时抛出。</exception>
    public void Start(TimeSpan interval, Action onTick)
    {
        // 无参 DispatcherTimer 会绑定到调用线程对应的 Avalonia 调度器。
        Dispatcher.UIThread.VerifyAccess();
        Stop();
        timer = new DispatcherTimer { Interval = interval };
        timer.Tick += (_, _) => onTick();
        timer.Start();
    }

    /// <inheritdoc />
    public void Stop()
    {
        timer?.Stop();
        timer = null;
    }
}
