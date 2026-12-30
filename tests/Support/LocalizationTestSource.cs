using System;
using System.Collections.Generic;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// 面向测试的按实例本地化资源表，避免自定义资源表泄漏到其他测试的服务实例中。
/// </summary>
internal sealed class LocalizationTestSource : ILocalizationResourceSource
{
    private readonly Dictionary<string, Dictionary<string, string>> resources;

    public LocalizationTestSource(Dictionary<string, Dictionary<string, string>> resources)
    {
        this.resources = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (language, entries) in resources)
        {
            this.resources[language] = new Dictionary<string, string>(entries, StringComparer.Ordinal);
        }
    }

    public string? GetString(string effectiveLanguage, string key) =>
        resources.TryGetValue(effectiveLanguage, out var entries)
        && entries.TryGetValue(key, out var value)
            ? value
            : null;
}
