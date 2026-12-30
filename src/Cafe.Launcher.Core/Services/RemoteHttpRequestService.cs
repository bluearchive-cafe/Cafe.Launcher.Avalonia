using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 供 <see cref="RemoteHttpTransport"/> 与游戏文件下载通道共用的手动重定向发送器：
/// 负责逐跳 URL 复验、按出口方式决定是否跳过本地 SSRF DNS 校验、重定向次数限制
/// 以及拒绝 HTTPS→HTTP 降级。响应正文缓冲由传输层负责，本类型不处理响应体。
/// </summary>
public static class RemoteHttpRequestService
{
    private const int MaxRedirects = 5;

    /// <summary>
    /// <see cref="Exception.Data"/> 标记键：本次失败发生在直连出口，且目标主机在
    /// 失败前的 DNS 解析整体落在 Fake-IP 应答段（198.18/15、fc00::/7）。异常类型
    /// 保持不变——传输层的错误模式契约是"没有第二种异常类型"；表示层经由
    /// <see cref="HasFakeIpDnsMarker"/> 读出标记，把笼统的网络归因换成针对性的
    /// Fake-IP 指引。
    /// </summary>
    internal const string FakeIpDnsDataKey = "Cafe.Launcher.FakeIpDns";

    /// <summary>
    /// <see cref="Exception.Data"/> 标记键：本次失败是目标给出的确定性答复——重定向超限、
    /// 重定向缺少 Location、HTTPS→HTTP 降级，或在 <see cref="RemoteHttpTransport"/> 中的
    /// 正文超限。对同一 URI 再发一次不会改变结果，因此 <c>RemoteRetryScope.Network</c> 的
    /// 「无响应即瞬时失败」判据必须把它们排除在外。异常类型保持不变（传输层的错误模式
    /// 契约没有第二种异常类型），标记随异常链由重试判据读取。
    /// </summary>
    internal const string DeterministicFailureDataKey = "Cafe.Launcher.DeterministicFailure";

    /// <summary>创建一个重试也无法修复的确定性 <see cref="HttpRequestException"/>。</summary>
    internal static HttpRequestException CreateDeterministicFailure(string message)
    {
        var exception = new HttpRequestException(message);
        exception.Data[DeterministicFailureDataKey] = true;
        return exception;
    }

    /// <summary>检查异常是否已标记为确定性失败（重试无法改变结果）。</summary>
    internal static bool IsDeterministicFailure(Exception exception) =>
        exception.Data.Contains(DeterministicFailureDataKey);

    /// <summary>
    /// 检查异常链是否携带「目标解析到本机/内网/保留地址」标记
    /// （<see cref="RemoteHttpUrlValidator.BlockedAddressDataKey"/>）。这类拒绝通常由
    /// hosts 文件或 DNS 劫持把域名指向 <c>127.0.0.1</c> 等地址造成，表现层据此给出
    /// 可行动的指引，而不是笼统的「网络错误」。
    /// </summary>
    public static bool IsBlockedAddressRejection(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.Data.Contains(RemoteHttpUrlValidator.BlockedAddressDataKey))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>检查异常链中是否携带 Fake-IP DNS 失败标记。</summary>
    public static bool HasFakeIpDnsMarker(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current.Data.Contains(FakeIpDnsDataKey))
            {
                return true;
            }
        }

        return false;
    }

    internal static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        Uri initialUri,
        Func<Uri, HttpRequestMessage> createRequest,
        RemoteHttpUrlValidator urlValidator,
        CancellationToken cancellationToken,
        IWebProxy? connectionProxy = null)
    {
        var currentUri = initialUri;
        for (var redirectCount = 0; ; redirectCount++)
        {
            var egressesThroughProxy = EgressesThroughProxy(connectionProxy, currentUri);
            currentUri = await urlValidator
                .ValidateAsync(currentUri, egressesThroughProxy, cancellationToken)
                .ConfigureAwait(false);

            using var request = createRequest(currentUri);
            if (!IsSameAuthority(currentUri, initialUri))
            {
                // .NET 自带的 HttpClient 在跨主机重定向时会剥离 Authorization；
                // 手写循环保持同一约定——调用方经 ConfigureRequest 逐跳重建的
                // 凭据头只允许交给初始授权方，不跟随跨主机跳外泄。
                request.Headers.Remove("Authorization");
            }
            HttpResponseMessage response;
            try
            {
                response = await SendAsync(
                        client,
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (IsAnnotatableNetworkFailure(exception, cancellationToken)
                && !egressesThroughProxy
                && urlValidator.IsFakeIpResolution(currentUri.IdnHost))
            {
                // 直连出口 + Fake-IP DNS 解析 + 连接失败：把可行动的根因钉在异常上
                // （TUN 接管的 fake-ip 能直拨成功，所以只在真失败时标注，不预判）。
                exception.Data[FakeIpDnsDataKey] = true;
                throw;
            }

            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            if (redirectCount >= MaxRedirects)
            {
                response.Dispose();
                throw CreateDeterministicFailure("Remote request exceeded the redirect limit.");
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw CreateDeterministicFailure("Remote redirect response has no Location header.");
            }

            var nextUri = location.IsAbsoluteUri
                ? location
                : new Uri(currentUri, location);
            if (currentUri.Scheme == Uri.UriSchemeHttps
                && nextUri.Scheme == Uri.UriSchemeHttp)
            {
                throw CreateDeterministicFailure("Remote redirect attempted to downgrade HTTPS to HTTP.");
            }

            currentUri = nextUri;
        }
    }

    /// <summary>
    /// 使用客户端配置的 HTTP 版本偏好发送手动创建的请求。
    /// 独立创建的 <see cref="HttpRequestMessage"/> 不会自动继承
    /// <see cref="HttpClient.DefaultRequestVersion"/> 与 <see cref="HttpClient.DefaultVersionPolicy"/>。
    /// </summary>
    public static Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        SendAsync(client, request, HttpCompletionOption.ResponseContentRead, cancellationToken);

    /// <inheritdoc cref="SendAsync(HttpClient, HttpRequestMessage, CancellationToken)"/>
    public static Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        request.Version = client.DefaultRequestVersion;
        request.VersionPolicy = client.DefaultVersionPolicy;
        return client.SendAsync(request, completionOption, cancellationToken);
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.Moved
            or HttpStatusCode.Redirect
            or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static bool IsSameAuthority(Uri left, Uri right) =>
        left.Scheme == right.Scheme
        && left.Host == right.Host
        && left.Port == right.Port;

    /// <summary>
    /// 判断发往 <paramref name="uri"/> 的请求是否实际经由 <paramref name="proxy"/> 出口。
    /// 即使处于代理模式，当系统代理绕过目标（<see cref="IWebProxy.IsBypassed"/>）或将目标本身
    /// 作为路由返回（<see cref="IWebProxy.GetProxy"/> 返回入参 URI）时，连接会退化为直连并
    /// 在本地拨号，此时 URL 校验器的本地 DNS 解析必须保持启用。因此需基于生效代理按 URI
    /// 逐个判定，而非仅凭代理设置枚举判断。
    /// </summary>
    public static bool EgressesThroughProxy(IWebProxy? proxy, Uri uri)
    {
        if (proxy is null || proxy.IsBypassed(uri))
        {
            return false;
        }

        return proxy.GetProxy(uri) is { } via && !via.Equals(uri);
    }

    /// <summary>
    /// 连接级失败家族：连接被拒、不可达以 <see cref="HttpRequestException"/>（无状态码）
    /// 浮出，拨号超时以 <see cref="TaskCanceledException"/> 浮出。调用方主动取消
    /// （<c>cancellationToken.IsCancellationRequested</c>）不是网络失败，不做标注。
    /// </summary>
    private static bool IsAnnotatableNetworkFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or TaskCanceledException
        && !cancellationToken.IsCancellationRequested;
}
