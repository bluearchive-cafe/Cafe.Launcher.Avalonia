using System;
using System.Net.Http;
using Cafe.Launcher.Core.Helpers;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 游戏文件下载通道的批次级连接抽象：每个下载批次对应一个带代理感知租约的传输实例，
/// 使数千个文件共享同一条经校验、支持手动重定向的发送路径，而无需在每次调用中层层传递
/// 原始 <see cref="HttpClient"/> 及其连接代理。
/// </summary>
public interface IDownloadTransport : IDisposable
{
    /// <summary>
    /// 通过手动重定向循环发送单次请求：逐跳重校验 URL、按出口代理策略跳过本地地址校验、
    /// 限制重定向次数并拒绝 HTTPS 到 HTTP 的降级。非 2xx 响应由调用方自行处理，传输层不强制状态码。
    /// </summary>
    Task<HttpResponseMessage> SendAsync(
        Uri uri,
        Func<Uri, HttpRequestMessage> createRequest,
        CancellationToken cancellationToken);
}

/// <summary>为每个下载批次创建独立的 <see cref="IDownloadTransport"/>。</summary>
public interface IDownloadTransportSource
{
    Task<IDownloadTransport> CreateAsync(string proxyMode, CancellationToken cancellationToken);
}

/// <summary>基于单个代理感知租约的生产环境下载传输实现。</summary>
internal sealed class LeaseBackedDownloadTransport(
    HttpClientLease lease,
    RemoteHttpUrlValidator urlValidator) : IDownloadTransport
{
    public async Task<HttpResponseMessage> SendAsync(
        Uri uri,
        Func<Uri, HttpRequestMessage> createRequest,
        CancellationToken cancellationToken) =>
        await RemoteHttpRequestService.SendAsync(
            lease.Client,
            uri,
            createRequest,
            urlValidator,
            cancellationToken,
            connectionProxy: lease.ConnectionProxy).ConfigureAwait(false);

    public void Dispose() => lease.Dispose();
}

/// <summary>
/// 生产环境传输源：从共享的 <see cref="HttpClientFactory"/> 申请适用于下载批次的长超时租约。
/// </summary>
internal sealed class LeaseBackedDownloadTransportSource(
    HttpClientFactory httpClientFactory,
    RemoteHttpUrlValidator urlValidator,
    TimeSpan leaseTimeout) : IDownloadTransportSource
{
    // ResponseHeadersRead 只以此限制响应头等待；响应体另有无字节超时，持续传输不设总时长限制。
    internal static readonly TimeSpan DefaultHeaderTimeout = TimeSpan.FromSeconds(60);

    public async Task<IDownloadTransport> CreateAsync(
        string proxyMode,
        CancellationToken cancellationToken)
    {
        var lease = await httpClientFactory
            .CreateLeaseAsync(proxyMode, baseAddress: null, leaseTimeout, cancellationToken)
            .ConfigureAwait(false);
        return new LeaseBackedDownloadTransport(lease, urlValidator);
    }
}
