using System.Text.Json.Serialization.Metadata;
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.ResourcePanel;

internal sealed class ResourcePanelApiClient
{
    private readonly string apiBaseUrl;

    /// <summary>
    /// 与看板端 <c>fetchWithRetry</c> 对齐的网络容错参数：30 秒超时、2 次重试、
    /// 按尝试次数线性退避（800ms × attempt）。仅在抛出网络异常（超时或套接字错误，未收到响应）
    /// 时重试，不对非 2xx HTTP 状态码重试，HTTP 状态由调用方处理；重定向与 SSRF 复验由传输层统一负责。
    /// </summary>
    private const int MaxRetries = 2;
    private const int RetryDelayMs = 800;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly IRemoteHttpTransport transport;

    public ResourcePanelApiClient(LauncherProductProfile productProfile, IRemoteHttpTransport transport)
    {
        apiBaseUrl = productProfile.ResourcePanelApiBaseUrl;
        this.transport = transport;
    }

    public async Task<ResourcePanelStatusResponse> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        return await FetchJsonAsync(
            "/status/list",
            ResourcePanelJsonContext.Default.ResourcePanelStatusResponse,
            cancellationToken).ConfigureAwait(false)
            ?? new ResourcePanelStatusResponse();
    }

    public async Task<ResourcePanelConfigResponse> GetConfigAsync(
        string uid,
        CancellationToken cancellationToken = default)
    {
        var path = $"/config/get?uid={Uri.EscapeDataString(uid)}";
        try
        {
            return await FetchJsonAsync(
                path,
                ResourcePanelJsonContext.Default.ResourcePanelConfigResponse,
                cancellationToken).ConfigureAwait(false)
                ?? new ResourcePanelConfigResponse();
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            // 未配置过的 UID 以 404 回答：按空配置处理，而非失败。
            return new ResourcePanelConfigResponse();
        }
    }

    /// <summary>
    /// 保存三项资源模式开关。该接口不返回业务状态封装，以 HTTP 2xx 作为成功判定
    /// （与看板端按 <c>response.ok</c> 判定一致），因此有意不解析响应体。
    /// </summary>
    public async Task SaveConfigAsync(
        string uid,
        string text,
        string voice,
        string media,
        CancellationToken cancellationToken = default)
    {
        var path = "/config/set"
            + $"?uid={Uri.EscapeDataString(uid)}"
            + $"&text={Uri.EscapeDataString(text)}"
            + $"&voice={Uri.EscapeDataString(voice)}"
            + $"&media={Uri.EscapeDataString(media)}";
        var remote = await transport.GetStreamAsync(
            new Uri(apiBaseUrl + path),
            CreateOptions(),
            cancellationToken).ConfigureAwait(false);
        using var body = remote.Content;
    }

    private async Task<T?> FetchJsonAsync<T>(
        string path,
        JsonTypeInfo<T> jsonTypeInfo,
        CancellationToken cancellationToken)
    {
        return await transport.GetJsonAsync(
            new Uri(apiBaseUrl + path),
            jsonTypeInfo,
            CreateOptions(),
            cancellationToken).ConfigureAwait(false);
    }

    private static RemoteRequestOptions CreateOptions() => new()
    {
        MaxAttempts = MaxRetries + 1,
        Backoff = i => TimeSpan.FromMilliseconds(RetryDelayMs * (i + 1)),
        RetryScope = RemoteRetryScope.Network,
        Timeout = RequestTimeout,
        TotalBodyTimeout = RequestTimeout
    };
}
