using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 启动器四语言模型的纯解析器：负责将设置语言代码映射为有效启动器语言及 .NET <see cref="CultureInfo"/>，
/// 并提供系统语言检测。无状态，可安全地从任意线程调用。
/// </summary>
internal static class LauncherCultureResolver
{
    /// <summary>
    /// 将语言设置值解析为四种有效启动器语言代码之一（不会返回 <c>"auto"</c>）。
    /// </summary>
    public static string ResolveEffectiveLanguage(string? language)
    {
        return language switch
        {
            LauncherLanguages.English => LauncherLanguages.English,
            LauncherLanguages.SimplifiedChinese => LauncherLanguages.SimplifiedChinese,
            LauncherLanguages.TraditionalChinese => LauncherLanguages.TraditionalChinese,
            LauncherLanguages.Japanese => LauncherLanguages.Japanese,
            _ => ResolveSystemLanguage(CultureInfo.CurrentUICulture.Name)
        };
    }

    /// <summary>
    /// 根据给定的系统区域性名称确定对应的启动器语言。
    /// </summary>
    public static string ResolveSystemLanguage(string? systemCultureName)
    {
        if (string.IsNullOrWhiteSpace(systemCultureName))
            return LauncherLanguages.English;

        var subtags = systemCultureName.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (subtags.Length == 0)
            return LauncherLanguages.English;

        if (string.Equals(subtags[0], "zh", StringComparison.OrdinalIgnoreCase))
        {
            return IsTraditionalChineseRegion(systemCultureName)
                ? LauncherLanguages.TraditionalChinese
                : LauncherLanguages.SimplifiedChinese;
        }

        if (string.Equals(subtags[0], "ja", StringComparison.OrdinalIgnoreCase))
            return LauncherLanguages.Japanese;

        return LauncherLanguages.English;
    }

    /// <summary>
    /// 当区域性名称包含繁体中文文字子标签（Hant）或已识别的繁体中文地区子标签（TW/HK/MO）时返回 <see langword="true"/>。
    /// </summary>
    public static bool IsTraditionalChineseRegion(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
            return false;

        var subtags = cultureName.Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (subtags.Length == 0)
            return false;

        if (subtags.Skip(1).Any(subtag =>
                string.Equals(subtag, "Hant", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (subtags.Skip(1).Any(subtag =>
                string.Equals(subtag, "Hans", StringComparison.OrdinalIgnoreCase)))
            return false;

        return subtags.Skip(1).Any(subtag =>
            string.Equals(subtag, "TW", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subtag, "HK", StringComparison.OrdinalIgnoreCase)
            || string.Equals(subtag, "MO", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 将有效启动器语言映射为具体的 .NET <see cref="CultureInfo"/>；
    /// 遇到无法识别的语言代码时抛出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    public static CultureInfo GetCultureFor(string effectiveLanguage)
    {
        return effectiveLanguage switch
        {
            LauncherLanguages.English => new CultureInfo("en-US"),
            LauncherLanguages.SimplifiedChinese => new CultureInfo("zh-CN"),
            LauncherLanguages.TraditionalChinese => new CultureInfo("zh-TW"),
            LauncherLanguages.Japanese => new CultureInfo("ja-JP"),
            _ => throw new ArgumentOutOfRangeException(
                nameof(effectiveLanguage), effectiveLanguage, "Unsupported effective launcher language.")
        };
    }
}
