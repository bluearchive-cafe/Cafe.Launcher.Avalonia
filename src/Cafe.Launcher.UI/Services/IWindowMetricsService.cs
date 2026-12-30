using System;
using Avalonia;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 暴露已关联窗口的物理客户区像素尺寸。调用方据此将随输出分辨率缩放的工作
/// （如壁纸解码）限制在窗口实际可显示的尺寸内，避免处理最终会被缩小的多余像素。
/// </summary>
internal interface IWindowMetricsService
{
    /// <summary>
    /// 返回物理客户区尺寸（ClientSize × RenderScaling）。
    /// 尚未关联窗口或窗口布局尚未产生有效尺寸时，返回 1920×1080 默认值。
    /// </summary>
    PixelSize GetPhysicalClientSize();

    /// <summary>
    /// 物理客户区尺寸变化（窗口缩放或 DPI 变化）后在 UI 线程上触发。
    /// 依赖先前尺寸限制工作的订阅方应在此重新检查。
    /// </summary>
    event Action? PhysicalSizeChanged;
}
