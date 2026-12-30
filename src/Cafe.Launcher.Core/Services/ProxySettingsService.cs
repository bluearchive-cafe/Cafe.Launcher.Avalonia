using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

internal sealed record SystemProxySettings(string ProxyUrl, IReadOnlyList<string> NoProxy, string? AutoConfigUrl = null);

/// <summary>
/// 统一管理代理配置与处理器缓存。原始系统代理 URL（裸主机名、<c>socks://</c>、
/// 旧式 IE 的 <c>socks=host:port</c> 键值对、通配符绕过列表）仅在读取设置时规范化一次，
/// 构建 <see cref="IWebProxy"/> 与计算缓存指纹均消费规范化后的结果，因此
/// <c>socks://h</c> 与 <c>socks5://h</c> 会共享同一个缓存处理器。
/// </summary>
/// <remarks>
/// <para>
/// 缓存处理器的一致性由结构保证：获取代理处理器的唯一入口是
/// <see cref="GetOrCreateHandlerAsync"/>，其在内部将指纹计算与处理器创建绑定在一起——
/// 系统代理快照变化时必然替换缓存处理器，未变化时必然复用，调用方不会持有脱离对应处理器的指纹。
/// </para>
/// <para>
/// 即使未配置手动代理，指纹仍包含 PAC 脚本地址（<c>AutoConfigURL</c>），以贴合 WinINet
/// 的配置变更刷新机制：否则当仅调整 PAC 地址时，因手动代理标识前后均为空，缓存处理器会一直过期到重启。
/// </para>
/// </remarks>
internal sealed class ProxySettingsService : IDisposable
{
    private readonly Func<SystemProxySettings?> systemProxySettingsProvider;
    private readonly Dictionary<string, CachedProxyHandler> proxyHandlers = new(StringComparer.Ordinal);
    private readonly object proxyHandlerLock = new();
    private volatile bool disposed;

    public ProxySettingsService() : this(() => SystemProxySettingsProvider.GetSettings())
    {
    }

    /// <summary>
    /// 组合根路径：系统代理读取失败的告警经 Core 诊断接缝落到统一日志，
    /// 而不是调用表现层的静态日志入口。
    /// </summary>
    public ProxySettingsService(ILauncherDiagnostics? diagnostics)
        : this(() => SystemProxySettingsProvider.GetSettings(diagnostics))
    {
    }

    internal ProxySettingsService(Func<SystemProxySettings?> systemProxySettingsProvider)
    {
        this.systemProxySettingsProvider = systemProxySettingsProvider;
    }

    private sealed record CachedProxyHandler(string Fingerprint, SocketsHttpHandler Handler);

    /// <summary>
    /// 返回指定代理模式对应的 <see cref="SocketsHttpHandler"/>：在有效代理配置指纹未变化时复用缓存实例。
    /// 直连模式（<see cref="ProxyModes.Direct"/>）每次返回新的非缓存实例——生产路径在进入本方法前会直接路由至
    /// 工厂共享的直连处理器，该分支仅用于语义完备性与测试。
    /// </summary>
    public Task<SocketsHttpHandler> GetOrCreateHandlerAsync(
        string proxyMode,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (proxyMode == ProxyModes.Direct)
        {
            var directHandler = new SocketsHttpHandler();
            HttpClientFactory.ConfigureConnectionDefaults(directHandler);
            directHandler.UseProxy = false;
            return Task.FromResult(directHandler);
        }

        // 单次快照读取同时驱动缓存指纹与处理器构造，确保调用期间指纹与代理配置不会分叉。
        var settings = GetNormalizedSettings();
        var fingerprint = BuildFingerprint(proxyMode, settings);
        lock (proxyHandlerLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (proxyHandlers.TryGetValue(proxyMode, out var cached)
                && cached.Fingerprint == fingerprint)
            {
                return Task.FromResult(cached.Handler);
            }
        }

        // 处理器创建放在锁外执行；若并发租约已抢先缓存等价处理器，或期间发生 Dispose()，
        // 则释放本次新建的未使用处理器。
        // 下方释放旧处理器时，仍包装着该处理器的在途租约（以 disposeHandler:false 持有）
        // 会快速失败，随后由校验重试轮次经新租约恢复。这是刻意接受的权衡：下载中途切换系统代理
        // 最多损失一轮请求而不会破坏正确性，避免引入租约引用计数带来的更高并发复杂度。
        var created = CreateHandler(proxyMode, settings);
        lock (proxyHandlerLock)
        {
            if (disposed)
            {
                created.Dispose();
                ObjectDisposedException.ThrowIf(disposed, this);
            }

            if (proxyHandlers.TryGetValue(proxyMode, out var existing)
                && existing.Fingerprint == fingerprint)
            {
                created.Dispose();
                return Task.FromResult(existing.Handler);
            }

            if (proxyHandlers.TryGetValue(proxyMode, out var stale))
            {
                stale.Handler.Dispose();
            }

            proxyHandlers[proxyMode] = new CachedProxyHandler(fingerprint, created);
            return Task.FromResult(created);
        }
    }

    /// <summary>仅供测试项目使用（通过 <c>InternalsVisibleTo</c> 可见）。</summary>
    internal int CachedHandlerCount
    {
        get { lock (proxyHandlerLock) return proxyHandlers.Count; }
    }

    private static SocketsHttpHandler CreateHandler(
        string proxyMode,
        SystemProxySettings? settings)
    {
        var handler = new SocketsHttpHandler();
        HttpClientFactory.ConfigureConnectionDefaults(handler);
        handler.UseProxy = true;
        handler.Proxy = proxyMode == ProxyModes.Auto
            ? WebRequest.GetSystemWebProxy()
            : BuildConfiguredProxy(settings);
        return handler;
    }

    /// <summary>
    /// Auto 模式始终使用实时默认代理探测；System 模式优先使用已配置代理，仅在快照为空或仅含 PAC
    /// 时回退至默认探测（两者在缓存键前缀上保持区分）。仅含 PAC 的快照同样交由默认探测处理，
    /// 由 WinINet 按「自动检测 → PAC → 手动代理」链路自行执行脚本。
    /// </summary>
    private static IWebProxy BuildConfiguredProxy(SystemProxySettings? settings)
    {
        if (settings is null || string.IsNullOrEmpty(settings.ProxyUrl))
        {
            return WebRequest.GetSystemWebProxy();
        }

        // WinINet 会静默使用当前用户凭据响应代理认证质询（407），.NET 内置系统代理对象亦然；
        // 手动构造的 WebProxy 必须显式启用默认凭据，否则需要认证的企业代理会使所有请求失败。
        // 安全边界说明：同用户进程虽可将 ProxyServer 指向自身监听以尝试获取凭据响应，
        // 但这本身已意味着具备同用户代码执行权限，因此此处选择与 WinINet 行为保持一致。
        if (!Uri.TryCreate(settings.ProxyUrl, UriKind.Absolute, out var proxyUri))
        {
            return WebRequest.GetSystemWebProxy();
        }

        return new WebProxy(proxyUri)
        {
            UseDefaultCredentials = true,
            BypassProxyOnLocal = settings.NoProxy.Any(IsLocalBypassToken),
            BypassList = BuildBypassRegexList(settings.NoProxy)
        };
    }

    private static string BuildFingerprint(string proxyMode, SystemProxySettings? settings)
    {
        var identity = settings is null
            ? "system-default"
            : $"{settings.ProxyUrl}|{settings.AutoConfigUrl}|{string.Join(",", settings.NoProxy)}";
        return $"{proxyMode}:{identity}";
    }

    /// <summary>
    /// 唯一的代理配置规范化入口：所有消费方（构造的代理对象与缓存指纹）看到的都是规范化后的 URL，
    /// 避免提供方遗漏规范化而在请求阶段触发 <c>socks://</c> 的 <see cref="NotSupportedException"/>。
    /// </summary>
    private SystemProxySettings? GetNormalizedSettings()
    {
        var settings = systemProxySettingsProvider();
        if (settings is null
            || (string.IsNullOrWhiteSpace(settings.ProxyUrl)
                && string.IsNullOrWhiteSpace(settings.AutoConfigUrl)))
        {
            return null;
        }

        return new SystemProxySettings(
            string.IsNullOrWhiteSpace(settings.ProxyUrl) ? string.Empty : ResolveProxyUrl(settings.ProxyUrl),
            settings.NoProxy,
            string.IsNullOrWhiteSpace(settings.AutoConfigUrl) ? null : settings.AutoConfigUrl.Trim());
    }

    private static bool IsLocalBypassToken(string entry) =>
        string.Equals(entry.Trim(), "<local>", StringComparison.OrdinalIgnoreCase);

    private static string[] BuildBypassRegexList(IEnumerable<string> entries) =>
        entries
            .Select(ConvertBypassEntryToRegex)
            .Where(pattern => pattern is not null)
            .Select(pattern => pattern!)
            .ToArray();

    private static string? ConvertBypassEntryToRegex(string entry)
    {
        var trimmed = entry.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        // 尖括号标记（如 <local>、<-loopback>）不是主机匹配模式：<local> 由调用方映射为
        // BypassProxyOnLocal，其余标记直接忽略。
        if (trimmed.StartsWith('<') && trimmed.EndsWith('>'))
        {
            return null;
        }

        // Windows ProxyOverride / NO_PROXY 使用通配符语法（如 "*.zhihu.com"、"192.168.*"），
        // 而 WebProxy.BypassList 会按 .NET 正则表达式编译每一项。若直接传入 "*zhihu.com"，
        // 首次使用代理时会抛出 RegexParseException，导致所有代理请求失败。
        // 因此先转义正则元字符，再将两个通配符转换为对应正则语法。
        return Regex.Escape(trimmed)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\?", ".", StringComparison.Ordinal);
    }

    private static string ResolveProxyUrl(string value)
    {
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("socks4://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("socks4a://", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        // SocketsHttpHandler 仅接受带版本号的 SOCKS 协议（socks4/socks4a/socks5）；
        // 裸协议 "socks://" 在首次代理请求时会抛出 NotSupportedException，因此将裸协议与
        // 旧式 IE 注册表项 "socks=host:port" 统一规范化为 "socks5://"。
        if (value.StartsWith("socks://", StringComparison.OrdinalIgnoreCase))
        {
            return $"socks5://{value["socks://".Length..]}";
        }

        if (value.Contains('=', StringComparison.Ordinal))
        {
            var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = item.Split('=', 2);
                if (parts.Length == 2)
                {
                    pairs.TryAdd(parts[0].Trim(), parts[1].Trim());
                }
            }

            if (pairs.TryGetValue("http", out var http))
            {
                return $"http://{http}";
            }

            if (pairs.TryGetValue("socks", out var socks))
            {
                return $"socks5://{socks}";
            }

            if (pairs.TryGetValue("https", out var https))
            {
                return $"http://{https}";
            }
        }

        return $"http://{value}";
    }

    public void Dispose()
    {
        lock (proxyHandlerLock)
        {
            if (disposed) return;
            disposed = true;
            foreach (var cached in proxyHandlers.Values)
            {
                cached.Handler.Dispose();
            }

            proxyHandlers.Clear();
        }

        GC.SuppressFinalize(this);
    }
}
