using System;
using Avalonia;
using Avalonia.Controls;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 基于窗口实现的 <see cref="IWindowMetricsService"/>。活动窗口在构造时挂载（并在关闭时卸载），
/// 确保单例服务不会持有已关闭窗口的引用。尺寸快照在 UI 线程更新（挂载及尺寸/缩放变化时），
/// 使后台线程无需接触 Avalonia 属性即可安全查询。未挂载窗口时（如无头测试）返回默认目标尺寸。
/// </summary>
internal sealed class WindowMetricsService : IWindowMetricsService
{
    private readonly object attachLock = new();
    private TopLevel? owner;
    private PixelSize physicalClientSize = BackgroundImageDecoder.FallbackTarget;

    /// <inheritdoc />
    public event Action? PhysicalSizeChanged;

    /// <summary>注册作为客户区尺寸度量来源的窗口。</summary>
    public void Attach(TopLevel topLevel)
    {
        ArgumentNullException.ThrowIfNull(topLevel);
        lock (attachLock)
        {
            if (ReferenceEquals(owner, topLevel))
            {
                return;
            }

            if (owner is not null)
            {
                owner.PropertyChanged -= OnOwnerPropertyChanged;
                owner.ScalingChanged -= OnOwnerScalingChanged;
            }

            owner = topLevel;
            topLevel.PropertyChanged += OnOwnerPropertyChanged;
            topLevel.ScalingChanged += OnOwnerScalingChanged;
            physicalClientSize = Measure(topLevel);
        }
    }

    /// <summary>窗口关闭时移除其注册。</summary>
    public void Detach(TopLevel topLevel)
    {
        lock (attachLock)
        {
            if (!ReferenceEquals(owner, topLevel))
            {
                return;
            }

            owner.PropertyChanged -= OnOwnerPropertyChanged;
            owner.ScalingChanged -= OnOwnerScalingChanged;
            owner = null;
            physicalClientSize = BackgroundImageDecoder.FallbackTarget;
        }
    }

    public PixelSize GetPhysicalClientSize()
    {
        lock (attachLock)
        {
            return physicalClientSize;
        }
    }

    private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TopLevel.ClientSizeProperty)
        {
            return;
        }

        RefreshSnapshot(sender);
    }

    private void OnOwnerScalingChanged(object? sender, EventArgs e) => RefreshSnapshot(sender);

    private void RefreshSnapshot(object? sender)
    {
        bool sizeChanged;
        lock (attachLock)
        {
            if (sender is not TopLevel topLevel || !ReferenceEquals(topLevel, owner))
            {
                return;
            }

            var previous = physicalClientSize;
            physicalClientSize = Measure(topLevel);
            sizeChanged = previous != physicalClientSize;
        }

        // 订阅方（壁纸按需重解码）依赖此通知；锁外触发避免回调重入锁。
        if (sizeChanged)
        {
            PhysicalSizeChanged?.Invoke();
        }
    }

    private static PixelSize Measure(TopLevel topLevel)
    {
        var scaling = topLevel.RenderScaling;
        var client = topLevel.ClientSize;
        if (client.Width <= 0 || client.Height <= 0)
        {
            // 布局尚未发生（窗口构造后、Show 前）：返回默认目标而非 1×1 坏快照。
            return BackgroundImageDecoder.FallbackTarget;
        }

        return new PixelSize(
            Math.Max(1, (int)Math.Ceiling(client.Width * scaling)),
            Math.Max(1, (int)Math.Ceiling(client.Height * scaling)));
    }
}
