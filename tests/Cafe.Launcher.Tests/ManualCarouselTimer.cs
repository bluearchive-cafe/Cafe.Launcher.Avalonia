using System;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.Tests;

/// <summary>手动发送轮播 tick，停止时清除回调。</summary>
internal sealed class ManualCarouselTimer : ICarouselTimer
{
    private Action? onTick;

    public bool IsRunning => onTick is not null;

    public void Start(TimeSpan interval, Action onTick) => this.onTick = onTick;

    public void Stop() => onTick = null;

    public void Fire() => onTick?.Invoke();
}
