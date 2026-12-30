using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 共享连接池上的租约与客户端工厂：签发支持代理的 <see cref="HttpClientLease"/>
/// （直连客户端共享池化的默认处理器；代理处理器由 <see cref="ProxySettingsService"/> 提供），
/// 并统一管理连接级默认参数。客户端偏好由注入的委托在每次创建租约时实时解析，本类不接受外部偏好推送。
/// </summary>
internal sealed class HttpClientFactory : IDisposable
{
    private readonly SocketsHttpHandler defaultHandler;
    private readonly ProxySettingsService proxySettingsService;
    private readonly Func<bool> enableHttp2Preference;
    private bool disposed;

    /// <summary>
    /// <paramref name="enableHttp2Preference"/> 在每次租约创建时求值，缺省为 HTTP/2 开启。
    /// 偏好与代理模式同源——组合根上的一次闭包读已保存设置——所以没有调用方需要
    /// 「记得推送」，也不会出现某条租约用了过期开关。
    /// </summary>
    public HttpClientFactory(
        ProxySettingsService proxySettingsService,
        Func<bool>? enableHttp2Preference = null)
    {
        this.proxySettingsService = proxySettingsService;
        this.enableHttp2Preference = enableHttp2Preference ?? (static () => true);
        defaultHandler = new SocketsHttpHandler();
        ConfigureConnectionDefaults(defaultHandler);
        defaultHandler.UseProxy = false;
    }

    /// <summary>
    /// 为启动器创建的全部池化处理器（含直连与代理）应用统一的连接级默认参数。
    /// 传入的 <paramref name="handler"/> 应为新构造实例，调用方随后再叠加代理相关配置。
    /// </summary>
    /// <remarks>
    /// <para><c>ConnectTimeout</c> 替代运行时默认的 100 秒：应用内最短请求超时为 15 秒的更新检查，
    /// 若不限制建连超时，无响应的建连会在有限次重试开始前就耗尽整个请求预算。</para>
    /// <para><c>KeepAlivePingDelay</c> 为空闲连接启用 HTTP/2 PING（对 HTTP/1.1 无效）。
    /// 默认启用 HTTP/2 时，失效的多路复用连接可在约 ping 延迟 + ping 超时内暴露，
    /// 而无需等到下次读取触发 60 秒的响应体停滞超时。</para>
    /// </remarks>
    internal static void ConfigureConnectionDefaults(SocketsHttpHandler handler)
    {
        handler.AllowAutoRedirect = false;
        handler.AutomaticDecompression = DecompressionMethods.All;
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(15);
        handler.ConnectTimeout = TimeSpan.FromSeconds(15);
        handler.KeepAlivePingDelay = TimeSpan.FromSeconds(30);
    }

    /// <summary>
    /// 创建并返回一个代理感知的 <see cref="HttpClient"/> 租约。直连模式共享长生命周期的默认处理器；
    /// 代理模式按代理模式共享缓存处理器，并在每次签发租约时对照当前代理指纹重新校验，
    /// 从而在系统代理变更时自动替换处理器。每个租约仅负责释放自身的 <see cref="HttpClient"/> 实例。
    /// </summary>
    public async Task<HttpClientLease> CreateLeaseAsync(
        string proxyMode,
        Uri? baseAddress = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (proxyMode == ProxyModes.Direct)
        {
            return new HttpClientLease(CreateClient(defaultHandler, baseAddress, timeout), ownsClient: true);
        }

        var handler = await proxySettingsService
            .GetOrCreateHandlerAsync(proxyMode, cancellationToken)
            .ConfigureAwait(false);
        var proxyClient = CreateClient(handler, baseAddress, timeout);
        return new HttpClientLease(proxyClient, ownsClient: true)
        {
            ConnectionProxy = handler.UseProxy ? handler.Proxy : null
        };
    }

    /// <summary>
    /// 两条租约分支共用的客户端构造：handler 始终归工厂所有（disposeHandler: false），
    /// 租约只释放自己那个 HttpClient。
    /// </summary>
    private HttpClient CreateClient(SocketsHttpHandler handler, Uri? baseAddress, TimeSpan? timeout)
    {
        var client = new HttpClient(handler, disposeHandler: false);
        if (baseAddress is not null) client.BaseAddress = baseAddress;
        if (timeout.HasValue) client.Timeout = timeout.Value;
        ApplyHttpVersion(client);
        return client;
    }

    private void ApplyHttpVersion(HttpClient client)
    {
        client.DefaultRequestVersion = enableHttp2Preference()
            ? HttpVersion.Version20
            : HttpVersion.Version11;
        client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // 代理处理器的缓存与生命周期由 ProxySettingsService 拥有；
        // 这里只释放直连默认处理器。
        defaultHandler.Dispose();
        GC.SuppressFinalize(this);
    }
}
