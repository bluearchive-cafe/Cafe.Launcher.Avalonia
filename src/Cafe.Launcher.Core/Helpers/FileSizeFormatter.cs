using System;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 供 ViewModel 与服务共用的文件大小格式化与解析工具。
/// </summary>
public static class FileSizeFormatter
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Format(long bytes)
    {
        var (value, unit) = FormatParts(bytes);
        return $"{value}{unit}";
    }

    /// <summary>
    /// 数值与单位分开返回，供界面把单位排成小字（如 22px 的数字配 12px 的 <c>GB</c>）。
    /// <see cref="Format"/> 拼接二者，两者对同一字节数必须给出同一组结果。
    /// </summary>
    public static (string Value, string Unit) FormatParts(long bytes)
    {
        if (bytes <= 0)
        {
            return ("0", "B");
        }

        var unit = (int)Math.Floor(Math.Log(bytes) / Math.Log(1024));
        if (unit >= Units.Length)
        {
            unit = Units.Length - 1;
        }

        var value = bytes / Math.Pow(1024, unit);
        return ($"{value:0.##}", Units[unit]);
    }

    /// <summary>
    /// 解析清单 <c>Size</c> 字段中的整数文件大小（单位：字节）；无法解析时返回 0。
    /// </summary>
    public static long ParseSize(string value)
    {
        return long.TryParse(value, out var size) ? size : 0;
    }

    /// <summary>
    /// 解析人类可读的大小字符串（如 "10GB"、"10 GB"、"1.5GB" 或纯字节数 "1024"）。
    /// 输入为空或无法识别时返回 <see langword="false"/>（不抛出异常）。
    /// 用于将接口返回的 <c>DecompressionSize</c> 字段与可用磁盘字节数进行比较。
    /// </summary>
    public static bool TryParseHumanReadable(string value, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.AsSpan().Trim();
        int i = 0;
        while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.'))
        {
            i++;
        }

        var numberText = text[..i];
        // 跳过数值与单位之间的空白字符（如 "10 GB"）。
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        var unitStart = i;
        while (i < text.Length && !char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        var unit = unitStart == i ? "" : text[unitStart..i].Trim().ToString();
        while (i < text.Length && char.IsWhiteSpace(text[i]))
        {
            i++;
        }

        if (numberText.IsEmpty
            || i != text.Length
            || !decimal.TryParse(numberText, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var number)
            || number < 0)
        {
            return false;
        }

        var factor = UnitFactor(unit);
        if (factor < 0)
        {
            return false;
        }

        if (number > long.MaxValue / factor)
        {
            return false;
        }

        var roundedBytes = decimal.Round(number * factor, 0, MidpointRounding.AwayFromZero);
        if (roundedBytes > long.MaxValue)
        {
            return false;
        }

        bytes = decimal.ToInt64(roundedBytes);
        return true;
    }

    private static decimal UnitFactor(string unit)
    {
        return unit.ToUpperInvariant() switch
        {
            "" or "B" => 1,
            "KB" => 1024,
            "MB" => 1024 * 1024,
            "GB" => 1024 * 1024 * 1024,
            "TB" => 1024L * 1024 * 1024 * 1024,
            _ => -1,
        };
    }
}
