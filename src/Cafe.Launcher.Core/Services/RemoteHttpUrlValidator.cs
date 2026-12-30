using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

internal sealed class RemoteHttpUrlValidator
{
    /// <summary>用于直连地址校验的主机名解析委托。</summary>
    internal delegate Task<IPAddress[]> HostResolver(string host, CancellationToken cancellationToken);

    /// <summary>直连路径默认使用的操作系统 DNS 解析器。</summary>
    internal static HostResolver SystemHostResolver { get; } = Dns.GetHostAddressesAsync;

    /// <summary>
    /// 合法公网 DNS 解析结果在请求间复用的缓存有效期。
    /// 这是减少解析 I/O 的缓存，而非防 DNS 重绑定机制：实际拨号会独立再次解析（无连接固定），
    /// 若域名记录翻转为私网地址，在缓存过期前仍可能被拨号，TTL 仅缩短校验到拨号的时间窗口而非消除它。
    /// 被拦截、私网、空结果或失败的解析绝不缓存，每次请求都会重新解析。
    /// </summary>
    internal static readonly TimeSpan DefaultCacheLifetime = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <see cref="Exception.Data"/> 标记键：拒绝来自「目标解析到本机/内网/保留地址」，
    /// 而不是 URL 形状非法（scheme、端口、userinfo）。表现层经
    /// <see cref="RemoteHttpRequestService.IsBlockedAddressRejection"/> 读出标记，
    /// 把笼统的网络归因换成可行动的 hosts/代理指引。
    /// </summary>
    internal const string BlockedAddressDataKey = "Cafe.Launcher.BlockedAddress";

    private readonly HostResolver resolveHostAsync;
    private readonly TimeSpan cacheLifetime;
    private readonly Func<DateTimeOffset> utcNow;
    private readonly Func<bool>? allowBlockedNetworkAddresses;
    private readonly ConcurrentDictionary<string, CacheEntry> resolutionCache =
        new(StringComparer.Ordinal);

    internal RemoteHttpUrlValidator()
        : this(SystemHostResolver)
    {
    }

    internal RemoteHttpUrlValidator(
        HostResolver resolveHostAsync,
        TimeSpan? cacheLifetime = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<bool>? allowBlockedNetworkAddresses = null)
    {
        this.resolveHostAsync = resolveHostAsync;
        this.cacheLifetime = cacheLifetime ?? DefaultCacheLifetime;
        this.utcNow = utcNow ?? GetUtcNow;
        this.allowBlockedNetworkAddresses = allowBlockedNetworkAddresses;
    }

    private static DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow;

    private static InvalidOperationException BlockedAddress(string message)
    {
        var exception = new InvalidOperationException(message);
        exception.Data[BlockedAddressDataKey] = true;
        return exception;
    }

    public Task<Uri> ValidateAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException("Remote URL must be absolute.");
        }

        return ValidateAsync(uri, cancellationToken);
    }

    public Task<Uri> ValidateAsync(
        Uri uri,
        CancellationToken cancellationToken = default) =>
        ValidateAsync(uri, connectionUsesProxy: false, cancellationToken);

    public async Task<Uri> ValidateAsync(
        Uri uri,
        bool connectionUsesProxy,
        CancellationToken cancellationToken = default)
    {
        if (uri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Remote URL must use HTTP or HTTPS.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("Remote URL must not contain user information.");
        }

        if (!uri.IsDefaultPort && uri.Port is not (80 or 443))
        {
            throw new InvalidOperationException("Remote URL uses a blocked port.");
        }

        var hostWithoutTrailingDot = uri.Host.TrimEnd('.');
        if (string.Equals(hostWithoutTrailingDot, "localhost", StringComparison.OrdinalIgnoreCase)
            || hostWithoutTrailingDot.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            throw BlockedAddress("Remote URL resolves to a blocked host.");
        }

        if (IPAddress.TryParse(uri.Host, out var literalAddress))
        {
            if (!IsPublicAddress(literalAddress))
            {
                throw BlockedAddress("Remote URL resolves to a blocked network address.");
            }

            return uri;
        }

        // 当请求经由用户配置的代理出口时，启动器不会向本地解析出的地址发起连接，
        // DNS 解析与建连均由代理完成。此时在本地做 DNS 解析既无意义又会误伤：
        // 代理往往正是在本地 DNS 被拦截或污染的网络环境下启用的，本地 SSRF 校验会误拒代理可正常访问的请求。
        // 上方的 scheme、端口、userinfo、localhost 域名与字面 IP 检查仍然照常生效。
        if (connectionUsesProxy)
        {
            return uri;
        }

        // 设置-高级的兼容开关：hosts 型 GitHub 加速器把域名改写为回环/内网地址并在本机
        // 提供服务，本地解析结果正是其工作前提。开关默认关闭，开启后只跳过「解析结果必须
        // 是公网」这一条——scheme、端口、userinfo、localhost 名字与字面地址的检查都在上面
        // 完成且不放宽。
        if (allowBlockedNetworkAddresses?.Invoke() == true)
        {
            return uri;
        }

        var addresses = await ResolveHostCachedAsync(uri.IdnHost, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            throw BlockedAddress(
                "Remote URL resolves to a blocked network address. No addresses resolved");
        }

        // Fake-IP 应答段（IPv4 198.18/15、IPv6 ULA fc00::/7）不参与私网判定：fake-ip 模式的
        // 代理软件（Clash/mihomo，fake-ip-range 默认 198.18.0.1/16；fake-ip-range6 由用户配置，
        // 官方示例 fdfe::/64、sing-box 默认 fc00::/18 均落在 ULA）用这两段回答所有域名，双栈
        // 用户的正常解析必然整段落在这里。该放行在 IPv6 上与 IPv4 保持一致，风险代价有界
        // （仅 GET、端口限 80/443、跨主机重定向剥离凭据、响应不回传攻击方）。
        if (addresses.Any(address => !IsPublicAddress(address) && !IsFakeIpRange(address)))
        {
            var blocked = addresses.Where(a => !IsPublicAddress(a) && !IsFakeIpRange(a)).ToArray();
            throw BlockedAddress(
                $"Remote URL resolves to a blocked network address. Blocked: {string.Join(", ", blocked.Select(a => a.ToString()))}");
        }

        return uri;
    }

    /// <summary>
    /// 报告 <paramref name="host"/> 最近一次在缓存有效期内的直连 DNS 解析是否全部落在
    /// Fake-IP 应答段（fake-ip 模式代理软件在本地应答 DNS 的典型特征）。
    /// 发送核心在网络失败后查询此项，为异常附加 Fake-IP DNS 标记，供错误展示层给出针对性指引
    /// 而非笼统的网络错误提示。字面 IP 主机不会经过 DNS 解析，因此始终返回 false。
    /// </summary>
    public bool IsFakeIpResolution(string host)
    {
        return resolutionCache.TryGetValue(host, out var entry)
            && utcNow() < entry.ExpiresAt
            && entry.IsFakeIp;
    }

    /// <summary>
    /// 通过底层解析器解析 <paramref name="host"/>，若缓存有效期内已有合法结果则直接复用。
    /// 启动器在每次请求与每次重定向跳都会校验相同的少数 CDN/API 主机（全新安装会发起数千次文件下载），
    /// 缓存可避免重复的解析开销。仅当结果不含真正的被拦截地址（全为公网地址或直连路径容忍的 Fake-IP
    /// 应答段）时才写入缓存；私网/被拦截/空结果及解析异常均不缓存，以防记录翻转为私网后仍被放行，
    /// 同时保证瞬时 DNS 失败可重试。缓存项同时记录结果是否全部属于 Fake-IP 段以供失败标注使用。
    /// </summary>
    private async Task<IPAddress[]> ResolveHostCachedAsync(
        string host,
        CancellationToken cancellationToken)
    {
        if (resolutionCache.TryGetValue(host, out var entry) && utcNow() < entry.ExpiresAt)
        {
            return entry.Addresses;
        }

        IPAddress[] addresses;
        try
        {
            addresses = await resolveHostAsync(host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException exception)
        {
            // DNS 预校验先于 HttpClient 发送，必须抛出与 HttpClient 相同的网络失败类型，
            // 才能进入调用方的重试、备用端点及失败提示。
            throw new HttpRequestException(
                HttpRequestError.NameResolutionError,
                $"DNS resolution failed for remote host '{host}'.",
                exception);
        }
        if (addresses.Length > 0 && addresses.All(address => IsPublicAddress(address) || IsFakeIpRange(address)))
        {
            resolutionCache[host] = new CacheEntry(
                addresses,
                utcNow() + cacheLifetime,
                addresses.All(IsFakeIpRange));
        }

        return addresses;
    }

    private readonly record struct CacheEntry(IPAddress[] Addresses, DateTimeOffset ExpiresAt, bool IsFakeIp);

    internal static RemoteHttpUrlValidator CreateForTesting() =>
        new(static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.216.34")]));

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return IsPublicAddress(address.MapToIPv4());
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] switch
            {
                0 or 10 or 127 => false,
                169 when bytes[1] == 254 => false,
                172 when bytes[1] is >= 16 and <= 31 => false,
                192 when bytes[1] == 0 => false,
                192 when bytes[1] == 168 => false,
                >= 224 => false,

                // CGNAT（100.64/10）与基准测试段（198.18/15）刻意按公网放行：
                // fake-ip 模式的代理软件把 DNS 应答落在 198.18/15、部分 CDN 边缘节点落在 100.64/10，
                // 拦截会破坏真实用户的横幅与下载。放行的风险代价有界——仅 GET、端口限 80/443、
                // 跨主机重定向剥离凭据、响应不回传攻击方；未重新评估前勿收紧此规则。
                100 when bytes[1] is >= 64 and <= 127 => true,
                198 when bytes[1] is >= 18 and <= 19 => true,
                _ => true
            };
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return false;
        }

        var ipv6 = address.GetAddressBytes();
        // 只接受全局单播 2000::/3：回环、未指定、链路本地、组播、站点本地与 ULA
        // 全部落在其外；6to4（2002::/16）与 Teredo（2001::/32）虽然按分配属于
        // 全局单播，但内层封装的是任意 IPv4 目标，单看外层地址无法排除私网，
        // 因此一并拒绝。文档段 2001:db8::/32 同样排除。
        return (ipv6[0] & 0xE0) == 0x20
            && !(ipv6[0] == 0x20 && ipv6[1] == 0x01 && ipv6[2] == 0x0D && ipv6[3] == 0xB8)
            && !(ipv6[0] == 0x20 && ipv6[1] == 0x02)
            && !(ipv6[0] == 0x20 && ipv6[1] == 0x01 && ipv6[2] == 0x00 && ipv6[3] == 0x00);
    }

    /// <summary>
    /// 判定地址是否落在 Fake-IP 应答段：IPv4 为 RFC 2544 基准段 198.18/15（Clash/mihomo
    /// 的 fake-ip-range 默认 198.18.0.1/16），IPv6 为 ULA fc00::/7（fake-ip-range6 无统一
    /// 默认值——mihomo 官方示例 fdfe:dcba:9876::1/64 落在 fd00::/8，sing-box 默认
    /// fc00::/18——实际部署全部位于 ULA 段内）。IPv4-mapped IPv6 先展开回 IPv4 再判定。
    /// 该判定不改变 IsPublicAddress 的结论，仅在直连路径的私网拦截中放行 Fake-IP 应答段，
    /// 并驱动失败标注 <see cref="IsFakeIpResolution"/>。
    /// </summary>
    internal static bool IsFakeIpRange(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return IsFakeIpRange(address.MapToIPv4());
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 198 && bytes[1] is >= 18 and <= 19;
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return false;
        }

        var ipv6 = address.GetAddressBytes();
        return (ipv6[0] & 0xFE) == 0xFC;
    }
}
