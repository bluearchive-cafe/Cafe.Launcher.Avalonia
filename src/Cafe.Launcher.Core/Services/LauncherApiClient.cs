using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// Yostar 启动器 API（信封响应端点）与远程清单客户端。
/// 传输层职责（代理感知租约、SSRF 校验、重定向、状态码检查、缓冲与重试）统一由
/// <see cref="IRemoteHttpTransport"/> 承担；本类仅负责 API 协议语义：请求路径、
/// 按时间戳签名的 Authorization 请求头（每次尝试及每次重定向跳转均由传输层的
/// <see cref="RemoteRequestOptions.ConfigureRequest"/> 重新生成）、信封业务码校验以及清单 URL 改写。
/// </summary>
internal sealed class LauncherApiClient
{
    private readonly YostarGameProfile gameProfile;
    private readonly IRemoteHttpTransport transport;
    private readonly AuthorizationHeaderFactory authorizationHeaderFactory;
    private readonly PatchUrlGroupService patchUrlGroupService;
    private readonly ILauncherDiagnostics? diagnostics;

    /// <summary>
    /// 远程清单与信封接口在瞬时故障时的最大尝试次数（首次尝试 + 重试）。
    /// 退避间隔为 500ms、1000ms，重试范围为 <see cref="RemoteRetryScope.Transient"/>。
    /// 信封业务错误码属于服务端权威响应，不会重试。与 <see cref="FileDownloadService.RetryDomainOrder"/>
    /// 同样采用有界重试策略，但因清单属于小型元数据而非大文件下载，重试次数更少。
    /// </summary>
    private const int MaxFetchAttempts = 3;
    private static readonly TimeSpan[] FetchBackoff =
    [
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(1000)
    ];

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public LauncherApiClient(
        YostarGameProfile gameProfile,
        IRemoteHttpTransport transport,
        AuthorizationHeaderFactory authorizationHeaderFactory,
        PatchUrlGroupService patchUrlGroupService,
        ILauncherDiagnostics? diagnostics = null)
    {
        this.gameProfile = gameProfile;
        this.transport = transport;
        this.authorizationHeaderFactory = authorizationHeaderFactory;
        this.patchUrlGroupService = patchUrlGroupService;
        this.diagnostics = diagnostics;
    }

    public Task<GameConfigResponse> GetGameConfigAsync(
        CancellationToken cancellationToken = default)
    {
        return GetEnvelopeDataAsync(
            "/api/launcher/game/config",
            CoreJsonContext.Default.GameConfigEnvelope,
            cancellationToken);
    }

    public async Task<BaseConfigResponse> GetBaseConfigAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await GetEnvelopeDataAsync(
            "/api/launcher/base/config",
            CoreJsonContext.Default.BaseConfigEnvelope,
            cancellationToken).ConfigureAwait(false);
        response.LauncherBackgroundImg = ResolveLauncherBackgroundUrl(
            response.LauncherBackgroundImg);
        return response;
    }

    private string? ResolveLauncherBackgroundUrl(string? value)
    {
        return value?.StartsWith(gameProfile.PackageAssetPrefix, StringComparison.Ordinal) == true
            ? gameProfile.OfficialPackageBaseUrl + value
            : value;
    }

    private Task<CdnConfigResponse> GetCdnConfigAsync(
        CancellationToken cancellationToken)
    {
        return GetEnvelopeDataAsync(
            "/api/launcher/advanced/game/download/cdn",
            CoreJsonContext.Default.CdnConfigEnvelope,
            cancellationToken);
    }

    public async Task<CdnConfigResponse> GetCdnConfigAsync(
        string patchUrlGroup,
        CancellationToken cancellationToken = default)
    {
        var response = await GetCdnConfigAsync(cancellationToken).ConfigureAwait(false);
        return RewriteCdnConfig(response, patchUrlGroup);
    }

    public Task<OperationsResourceResponse> GetOperationsResourceAsync(
        CancellationToken cancellationToken = default)
    {
        return GetEnvelopeDataAsync(
            "/api/launcher/operations/resource",
            CoreJsonContext.Default.OperationsResourceEnvelope,
            cancellationToken);
    }

    public Task<SocialMediaResourceResponse> GetSocialMediaResourceAsync(
        CancellationToken cancellationToken = default)
    {
        return GetEnvelopeDataAsync(
            "/api/launcher/social/media/resource",
            CoreJsonContext.Default.SocialMediaResourceEnvelope,
            cancellationToken);
    }

    public Task<InstallationConfigResponse> GetInstallationConfigAsync(
        CancellationToken cancellationToken = default)
    {
        return GetEnvelopeDataAsync(
            "/api/launcher/installation/config",
            CoreJsonContext.Default.InstallationConfigEnvelope,
            cancellationToken);
    }

    private Task<ManifestUrlResponse> GetManifestUrlAsync(
        string version,
        string filePath,
        CancellationToken cancellationToken)
    {
        var requestPath = $"/api/launcher/game/config/json?version={Uri.EscapeDataString(version)}&file_path={Uri.EscapeDataString(filePath)}";
        return GetEnvelopeDataAsync(
            requestPath,
            CoreJsonContext.Default.ManifestUrlEnvelope,
            cancellationToken);
    }

    public async Task<ManifestUrlResponse> GetManifestUrlAsync(
        string version,
        string filePath,
        string patchUrlGroup,
        CancellationToken cancellationToken = default)
    {
        var response = await GetManifestUrlAsync(
            version,
            filePath,
            cancellationToken).ConfigureAwait(false);
        return RewriteManifestUrl(response, patchUrlGroup);
    }

    internal ManifestUrlResponse RewriteManifestUrl(ManifestUrlResponse response, string patchUrlGroup)
    {
        return patchUrlGroupService.RewriteManifestUrl(response, patchUrlGroup);
    }

    public string RestoreOfficialPackageUrl(string url)
    {
        return patchUrlGroupService.RestoreOfficialPackageUrl(url);
    }

    internal CdnConfigResponse RewriteCdnConfig(CdnConfigResponse response, string patchUrlGroup)
    {
        return patchUrlGroupService.RewriteCdnConfig(response, patchUrlGroup);
    }

    public async Task<RemoteManifest> GetRemoteManifestAsync(
        string url,
        CancellationToken cancellationToken = default)
    {
        var requestUri = new Uri(url);
        var manifest = await transport.GetJsonAsync(
            requestUri,
            CoreJsonContext.Default.RemoteManifest,
            new RemoteRequestOptions
            {
                MaxAttempts = MaxFetchAttempts,
                Backoff = i => FetchBackoff[i],
                RetryScope = RemoteRetryScope.Transient,
                Timeout = RequestTimeout
            },
            cancellationToken).ConfigureAwait(false);
        var result = manifest ?? new RemoteManifest();
        if (result.File is null)
        {
            throw new InvalidDataException("Remote manifest has a null file list.");
        }

        foreach (var file in result.File)
        {
            if (file is null || !file.TryParseSizeBytes(out _))
            {
                throw new InvalidDataException($"Invalid or missing file size in remote manifest for '{file?.Path}'.");
            }
        }

        return result;
    }

    private async Task<T> GetEnvelopeDataAsync<T>(
        string path,
        JsonTypeInfo<LauncherApiEnvelope<T>> jsonTypeInfo,
        CancellationToken cancellationToken)
    {
        // gameProfile.ApiBaseUrl 以 '/' 结尾且 path 以 '/' 开头，
        // 使用 Uri 相对解析可替换基路径而非直接拼接出双斜杠。
        var requestUri = new Uri(new Uri(gameProfile.ApiBaseUrl), path);
        var stopwatch = Stopwatch.StartNew();
        var envelope = await transport.GetJsonAsync(
            requestUri,
            jsonTypeInfo,
            new RemoteRequestOptions
            {
                MaxAttempts = MaxFetchAttempts,
                Backoff = i => FetchBackoff[i],
                RetryScope = RemoteRetryScope.Transient,
                Timeout = RequestTimeout,
                ConfigureRequest = request => request.Headers.TryAddWithoutValidation(
                    "Authorization",
                    authorizationHeaderFactory.Create("", gameProfile.AuthorizationVersion))
            },
            cancellationToken).ConfigureAwait(false);
        _ = diagnostics?.DebugAsync(
            "ApiClient",
            $"GET {path} -> {stopwatch.ElapsedMilliseconds}ms",
            CancellationToken.None);

        if (envelope is null)
        {
            // 行为精炼：重试归传输层后，空体不再参与重试预算——它只会以
            // InvalidOperationException 终结一次调用；业务码异常照旧不重试。
            throw new InvalidOperationException("API response body is empty.");
        }

        if (envelope.Code != 200)
        {
            var message = envelope.Message ?? envelope.Msg ?? $"API response code: {envelope.Code}";
            throw new LauncherApiEnvelopeException(message);
        }

        if (envelope.Data is null)
        {
            throw new InvalidOperationException("API response data is empty.");
        }

        return envelope.Data;
    }
}

/// <summary>
/// 表示 API 信封返回了非 200 业务码（例如服务端维护或限流等明确拒绝）。
/// 服务端已给出权威响应而非瞬时网络故障，因此传输层的重试范围刻意不匹配此类异常。
/// 继承自 <see cref="InvalidOperationException"/>，以兼容既有按协议错误处理信封失败的捕获点。
/// </summary>
internal sealed class LauncherApiEnvelopeException : InvalidOperationException
{
    public LauncherApiEnvelopeException(string message) : base(message)
    {
    }
}
