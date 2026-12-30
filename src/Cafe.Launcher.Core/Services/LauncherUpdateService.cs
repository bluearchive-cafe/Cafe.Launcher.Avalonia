using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 通过服务端代理端点（失败时回退 GitHub API）检查启动器自更新。
/// </summary>
/// <remarks>
/// 发行通道与仓库地址来自注入的 <see cref="LauncherProductProfile"/>：
/// 它们跟随的是「谁在发行这个启动器」，不是哪款游戏。
/// </remarks>
internal sealed class LauncherUpdateService : ILauncherUpdateService
{
    private readonly LauncherProductProfile productProfile;
    private readonly IRemoteHttpTransport transport;
    private readonly string currentVersion;
    private readonly ILauncherDiagnostics? diagnostics;

    /// <summary>生产环境构造函数，接收 DI 注入的依赖。</summary>
    public LauncherUpdateService(
        LauncherProductProfile productProfile,
        IRemoteHttpTransport transport,
        ILauncherDiagnostics diagnostics,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.productProfile = productProfile;
        this.transport = transport;
        currentVersion = buildIdentity?.LauncherVersion ?? "";
        this.diagnostics = diagnostics;
    }

    /// <summary>
    /// 可注入构造函数，允许传入自定义传输层与版本号覆盖以便测试。
    /// </summary>
    internal LauncherUpdateService(
        LauncherProductProfile productProfile,
        IRemoteHttpTransport transport,
        string? currentVersionOverride = null,
        ILauncherDiagnostics? diagnosticsOverride = null,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.productProfile = productProfile;
        this.transport = transport;
        currentVersion = currentVersionOverride ?? buildIdentity?.LauncherVersion ?? "";
        diagnostics = diagnosticsOverride;
    }

    /// <summary>
    /// 通过服务端代理端点（失败时回退 GitHub API）检查启动器自更新。
    /// <paramref name="updateChannel"/> 决定是否纳入测试预发布版本：
    /// <see cref="UpdateChannels.Beta"/> 包含预发布版本，<see cref="UpdateChannels.Stable"/> 跳过它们；
    /// 带具名代号的版本（如 <c>2.0.0-nexon</c>）按稳定版处理。
    /// </summary>
    public async Task<LauncherUpdateCheckResult> CheckForUpdateAsync(
        string updateChannel,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var releases = await FetchReleasesAsync(cancellationToken).ConfigureAwait(false);

            if (releases is null || releases.Count == 0)
            {
                return LauncherUpdateCheckResult.Failed(message: "No release metadata was returned.");
            }

            if (!LauncherVersionParser.TryParse(currentVersion, out _))
            {
                return LauncherUpdateCheckResult.Failed(message: "The current launcher version is invalid.");
            }

            var validReleases = releases
                .Where(release => LauncherVersionParser.TryParse(release.Version, out _))
                .ToList();
            if (validReleases.Count == 0)
            {
                return LauncherUpdateCheckResult.Failed(message: "No valid release versions were returned.");
            }

            // 按语义化版本降序排列，使最新版本排在首位。
            validReleases.Sort((a, b) =>
            {
                if (IsNewerVersion(a.Version, b.Version)) return -1;
                if (IsNewerVersion(b.Version, a.Version)) return 1;
                return 0;
            });

            // 渠道过滤：Beta 渠道包含全部版本；Stable 渠道跳过测试预发布版本
            // （alpha/beta/rc），同时保留带具名代号的版本（如 2.0.0-nexon）。
            var targetRelease = updateChannel == UpdateChannels.Beta
                ? validReleases[0]
                : validReleases.FirstOrDefault(r => !LauncherVersionParser.IsPrereleaseVersion(r.Version));

            if (targetRelease is null)
            {
                return LauncherUpdateCheckResult.Succeeded(
                    currentVersion,
                    [],
                    isUpdateAvailable: false);
            }

            if (!LauncherReleaseTrustValidator.TryValidateFiles(
                targetRelease.Version,
                targetRelease.Files,
                productProfile.GitHubReleaseDownloadPathPrefix,
                productProfile.LauncherDownloadMirrorBaseUrl,
                out var validationError))
            {
                if (diagnostics is not null)
                {
                    await diagnostics.MessageAsync(
                        "LauncherUpdate",
                        $"Launcher update check failed — invalid release file data{Environment.NewLine}" +
                        $"version: {targetRelease.Version}{Environment.NewLine}{validationError}",
                        CancellationToken.None).ConfigureAwait(false);
                }

                return LauncherUpdateCheckResult.Failed(message: validationError);
            }

            var isUpdateAvailable = IsNewerVersion(targetRelease.Version, currentVersion);
            return LauncherUpdateCheckResult.Succeeded(
                targetRelease.Version,
                Array.AsReadOnly(targetRelease.Files.ToArray()),
                isUpdateAvailable,
                targetRelease.ReleaseNotes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (TryDescribeUpdateCheckError(ex) is { } reason)
        {
            // 传输层契约把 URL 校验拒绝（scheme、端口、私网地址等）映射为 InvalidOperationException；
            // 被拒绝的 URL 视为检查失败而非进程崩溃。
            if (diagnostics is not null)
            {
                await diagnostics.ErrorAsync(
                    "LauncherUpdate",
                    $"Launcher update check failed — {reason}",
                    ex,
                    CancellationToken.None).ConfigureAwait(false);
            }

            return LauncherUpdateCheckResult.Failed(exception: ex);
        }
    }

    private static string? TryDescribeUpdateCheckError(Exception exception) => exception switch
    {
        HttpRequestException => "HTTP request error",
        JsonException => "JSON deserialization error",
        TaskCanceledException => "request timeout",
        InvalidOperationException => "request URL was rejected",
        _ => null
    };

    private static bool IsProxyFallbackException(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or JsonException or InvalidOperationException
        || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private async Task<List<LauncherReleaseResponse>?> FetchReleasesAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            return await FetchProxyReleasesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsProxyFallbackException(exception, cancellationToken))
        {
            // 缓慢的代理端点会表现为 TaskCanceledException（HttpClient 超时）而非 HttpRequestException，
            // 这正是最需要回退到 GitHub 的场景，因此两者均降级回退。URL 校验拒绝（按传输层契约抛出
            // InvalidOperationException，例如 DNS 污染返回私网地址）同样表示代理无可用响应，
            // 而 GitHub 端点会独立解析与校验。调用方主动取消仍继续向上抛出。
            return await FetchGitHubReleasesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<List<LauncherReleaseResponse>?> FetchProxyReleasesAsync(
        CancellationToken cancellationToken)
    {
        // LauncherApiBaseUrl 以 '/' 结尾且路径以 '/' 开头，直接拼接会产生双斜杠，
        // 使用 Uri 相对解析可替换为目标路径。此处不做传输层重试：端点失败直接降级回退至 GitHub。
        var requestUri = new Uri(new Uri(productProfile.LauncherApiBaseUrl), productProfile.LauncherReleasesPath);
        return await transport.GetJsonAsync(
            requestUri,
            CoreJsonContext.Default.ListLauncherReleaseResponse,
            new RemoteRequestOptions
            {
                Timeout = TimeSpan.FromSeconds(15)
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>GitHub API 请求的公共选项：超时与带版本的 User-Agent。</summary>
    private RemoteRequestOptions CreateGitHubRequestOptions() => new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        ConfigureRequest = request => request.Headers.UserAgent.ParseAdd(
            LauncherUserAgent.Create(currentVersion))
    };

    private async Task<List<LauncherReleaseResponse>> FetchGitHubReleasesAsync(
        CancellationToken cancellationToken)
    {
        var requestUri = new Uri(productProfile.GitHubReleasesApiUrl);
        var releases = await transport.GetJsonAsync(
            requestUri,
            CoreJsonContext.Default.ListGitHubRelease,
            CreateGitHubRequestOptions(),
            cancellationToken).ConfigureAwait(false) ?? [];
        return releases
            .Where(release => !release.Draft)
            .Select(release => new LauncherReleaseResponse
            {
                Version = NormalizeGitHubTag(release.TagName),
                ReleaseDate = release.PublishedAt,
                ReleaseNotes = release.Body,
                Files = release.Assets
                    .Where(asset => string.Equals(asset.State, "uploaded", StringComparison.OrdinalIgnoreCase))
                    .Select(asset => new ReleaseFile
                    {
                        Name = asset.Name,
                        Url = asset.BrowserDownloadUrl,
                        Size = asset.Size
                    })
                    .ToList()
            })
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<string> LoadReleaseNotesAsync(
        string version,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var requestUri = new Uri(
                new Uri(productProfile.LauncherApiBaseUrl),
                productProfile.GetLauncherReleaseNotesPath(version));
            var response = await transport.GetJsonAsync(
                requestUri,
                CoreJsonContext.Default.LauncherReleaseNotesResponse,
                new RemoteRequestOptions
                {
                    Timeout = TimeSpan.FromSeconds(15)
                },
                cancellationToken).ConfigureAwait(false);
            return response?.ReleaseNotes ?? "";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsProxyFallbackException(exception, cancellationToken))
        {
            // 旧服务端无该端点（404）或代理故障时才回退 GitHub 直连；代理应答的空说明是权威结果。
            return await LoadGitHubReleaseNotesAsync(version, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> LoadGitHubReleaseNotesAsync(
        string version,
        CancellationToken cancellationToken)
    {
        try
        {
            var requestUri = new Uri(productProfile.GitHubReleaseByTagApiUrl + "v" + Uri.EscapeDataString(version));
            var release = await transport.GetJsonAsync(
                requestUri,
                CoreJsonContext.Default.GitHubRelease,
                CreateGitHubRequestOptions(),
                cancellationToken).ConfigureAwait(false);
            return release?.Body ?? "";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException
            or JsonException
            or InvalidOperationException
            or TaskCanceledException)
        {
            if (diagnostics is not null)
            {
                await diagnostics.MessageAsync(
                    "LauncherUpdate",
                    $"Release notes could not be loaded: {exception.Message}",
                    CancellationToken.None).ConfigureAwait(false);
            }

            return "";
        }
    }

    private static string NormalizeGitHubTag(string tagName) =>
        tagName.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? tagName[1..]
            : tagName;

    internal static bool IsNewerVersion(string latestVersion, string currentVersion)
    {
        if (!LauncherVersionParser.TryParse(latestVersion, out var latest)
            || !LauncherVersionParser.TryParse(currentVersion, out var current))
        {
            return false;
        }

        return LauncherVersionParser.Compare(latest, current) > 0;
    }

    internal sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; } = "";

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("published_at")]
        public DateTime? PublishedAt { get; set; }

        [JsonPropertyName("body")]
        public string Body { get; set; } = "";

        [JsonPropertyName("assets")]
        public List<GitHubReleaseAsset> Assets { get; set; } = [];
    }

    internal sealed class GitHubReleaseAsset
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = "";

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("state")]
        public string State { get; set; } = "";
    }
}

public sealed class LauncherUpdateCheckResult
{
    private LauncherUpdateCheckResult(
        bool isSuccessful,
        bool isUpdateAvailable,
        string latestVersion,
        IReadOnlyList<ReleaseFile> files,
        string releaseNotes,
        Exception? failureException = null,
        string? failureMessage = null)
    {
        IsSuccessful = isSuccessful;
        IsUpdateAvailable = isUpdateAvailable;
        LatestVersion = latestVersion;
        Files = files;
        ReleaseNotes = releaseNotes;
        FailureException = failureException;
        FailureMessage = failureMessage;
    }

    public bool IsSuccessful { get; }
    public bool IsUpdateAvailable { get; }
    public string LatestVersion { get; }

    public IReadOnlyList<ReleaseFile> Files { get; }
    public string ReleaseNotes { get; }
    public Exception? FailureException { get; }
    public string? FailureMessage { get; }

    internal static LauncherUpdateCheckResult Succeeded(
        string latestVersion,
        IReadOnlyList<ReleaseFile> files,
        bool isUpdateAvailable,
        string releaseNotes = "")
    {
        return new LauncherUpdateCheckResult(
            isSuccessful: true,
            isUpdateAvailable,
            latestVersion,
            files,
            releaseNotes);
    }

    internal static LauncherUpdateCheckResult Failed(
        Exception? exception = null,
        string? message = null)
    {
        return new LauncherUpdateCheckResult(
            isSuccessful: false,
            isUpdateAvailable: false,
            latestVersion: "",
            files: [],
            releaseNotes: "",
            failureException: exception,
            failureMessage: message);
    }
}
