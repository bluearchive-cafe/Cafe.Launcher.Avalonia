using Avalonia.Media;
using MaterialColorUtilities.Utils;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// ArgbColor 与 Avalonia Color/SolidColorBrush 之间的转换层。
/// 仅依赖核心 MaterialColorUtilities 包并手动桥接，避免引入带第三方 token 框架的 Avalonia 集成包。
/// </summary>
internal static class MaterialColorMapper
{
    /// <summary>将 M3 的 ArgbColor 转换为 Avalonia Color。</summary>
    public static Color ToAvaloniaColor(ArgbColor color) =>
        Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue);

    /// <summary>将 Avalonia Color 转换为 M3 的 ArgbColor。</summary>
    public static ArgbColor ToArgbColor(Color color) =>
        new(color.A, color.R, color.G, color.B);

    /// <summary>将 M3 的 ArgbColor 转换为 SolidColorBrush。</summary>
    public static SolidColorBrush ToBrush(ArgbColor color) =>
        new(ToAvaloniaColor(color));
}
