using System;
using Avalonia.Media;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// Colour parsing, adjustment and contrast calculations.
/// </summary>
internal static class ColorUtils
{
    /// <summary>
    /// Parses a colour held as a hex string, falling back to the declared default theme colour
    /// when it is absent or malformed. The fallback is what makes this the shared entry point:
    /// callers are reading user-editable colour fields, not validating input.
    /// </summary>
    public static Color ParseColorOrDefault(string? value) =>
        Color.TryParse(value, out var color)
            ? color
            : Color.Parse(LauncherConstants.DefaultThemeColor);

    /// <summary>
    /// Adjusts a colour's RGB channels by a uniform factor (e.g. 1.15 = 15% brighter, 0.85 = 15% darker).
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
    /// Returns the light or dark on-colour with the better contrast against <paramref name="color"/>.
    /// </summary>
    public static Color GetReadableOnAccentColor(Color color)
    {
        var lightContrast = GetContrastRatio(Colors.White, color);
        var darkContrast = GetContrastRatio(DarkOnColorCandidate, color);
        return darkContrast > lightContrast ? DarkOnColorCandidate : Colors.White;
    }

    /// <summary>
    /// Computes WCAG contrast ratio between two sRGB colours (WCAG 2.x, 1.0–21.0).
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
    /// Computes WCAG relative luminance for an sRGB colour.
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
