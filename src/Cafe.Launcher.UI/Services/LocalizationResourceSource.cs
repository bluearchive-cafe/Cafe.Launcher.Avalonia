namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 按有效启动器语言解析单条本地化文本。通过注入使每个服务实例持有各自的资源源，
/// 便于测试隔离而无需修改进程级静态表。
/// </summary>
internal interface ILocalizationResourceSource
{
    /// <summary>返回 <paramref name="key"/> 对应的文本；该语言下不存在条目时返回 <see langword="null"/>。</summary>
    string? GetString(string effectiveLanguage, string key);
}

/// <summary>通过自动生成的资源管理器读取内嵌的 LauncherStrings 资源。</summary>
internal sealed class ResourceManagerLocalizationSource : ILocalizationResourceSource
{
    public ResourceManagerLocalizationSource() => Resources.LauncherResourceCatalog.EnsureValid();

    public string? GetString(string effectiveLanguage, string key) =>
        Resources.LauncherStrings.ResourceManager.GetString(
            key, LauncherCultureResolver.GetCultureFor(effectiveLanguage));
}
