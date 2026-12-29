using System;
using Avalonia;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Testing;

internal sealed class StubWindowMetricsService(PixelSize initialSize) : IWindowMetricsService
{
    private PixelSize size = initialSize;
    private Action? physicalSizeChanged;

    public int Subscriptions { get; private set; }

    public event Action? PhysicalSizeChanged
    {
        add
        {
            physicalSizeChanged += value;
            Subscriptions++;
        }
        remove
        {
            physicalSizeChanged -= value;
            Subscriptions--;
        }
    }

    public PixelSize GetPhysicalClientSize() => size;

    public void SetSize(PixelSize newSize) => size = newSize;

    public void ResizeTo(PixelSize newSize)
    {
        size = newSize;
        physicalSizeChanged?.Invoke();
    }
}
