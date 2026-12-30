using System;
using Avalonia.Media;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 颜色解析、明暗调整与对比度计算辅助类。
/// </summary>
internal static class ColorUtils
{
    /// <summary>
    /// 解析十六进制颜色字符串；当值为空或格式无效时回退到默认主题色。
    /// 此回退语义使其适合作为读取用户可编辑颜色字段的统一入口（而非输入校验）。
    /// </summary>
    public static Color ParseColorOrDefault(string? value) =>
        Color.TryParse(value, out var color)
            ? color
            : Color.Parse(LauncherConstants.DefaultThemeColor);

    /// <summary>
    /// 按统一系数缩放颜色的 RGB 通道（例如 1.15 表示提亮 15%，0.85 表示压暗 15%），并保持 Alpha 不变。
    /// </summary>
    public static Color AdjustColor(Color color, double factor)
    {
        static byte Adjust(byte value, double amount) =>
            (byte)Math.Clamp((int)Math.Round(value * amount), 0, 255);

        return Color.FromArgb(
            color.A,
            Adjust(color.R, factor),
            Adjust(color.G, factor),
            Adjust(color.B, factor));
    }

    /// <summary>
    /// 深色 on-color 候选（近黑蓝灰）：浅色种子背景上比纯黑更协调的可读前景，与白色竞争。
    /// 算法内部参考值，非 UI token；对比度契约见 DesignTokenContrastTests。
    /// </summary>
    private static readonly Color DarkOnColorCandidate = Color.FromRgb(0x12, 0x18, 0x20);

    /// <summary>
    /// 返回与 <paramref name="color"/> 对比度更高的浅色（纯白）或深色前景候选色。
    /// </summary>
    public static Color GetReadableOnAccentColor(Color color)
    {
        var lightContrast = GetContrastRatio(Colors.White, color);
        var darkContrast = GetContrastRatio(DarkOnColorCandidate, color);
        return darkContrast > lightContrast ? DarkOnColorCandidate : Colors.White;
    }

    /// <summary>
    /// 计算两个 sRGB 颜色之间的 WCAG 对比度（WCAG 2.x，范围 1.0–21.0）。
    /// </summary>
    public static double GetContrastRatio(Color first, Color second)
    {
        var firstLuminance = GetRelativeLuminance(first);
        var secondLuminance = GetRelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// 计算 sRGB 颜色的 WCAG 相对亮度。
    /// </summary>
    public static double GetRelativeLuminance(Color color) =>
        (0.2126 * SrgbToLinear(color.R / 255d))
        + (0.7152 * SrgbToLinear(color.G / 255d))
        + (0.0722 * SrgbToLinear(color.B / 255d));

    private static double SrgbToLinear(double value) =>
        value <= 0.04045
            ? value / 12.92
            : Math.Pow((value + 0.055) / 1.055, 2.4);
}
