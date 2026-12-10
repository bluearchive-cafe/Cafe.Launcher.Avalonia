using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Cafe.Launcher.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class LauncherUpdateServiceTests
{
    // 降级语义按 URI 区分两端点：server 端与 GitHub 端分别以配置常量组装。
    private static readonly Uri ProxyReleasesUri =
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.LauncherReleasesPath);

    private static readonly Uri GitHubReleasesUri = new(LauncherProfiles.Cafe.GitHubReleasesApiUrl);

    private static Uri ProxyReleaseNotesUri(string version) =>
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.GetLauncherReleaseNotesPath(version));

    private static Uri GitHubReleaseNotesUri(string version) =>
        new(LauncherProfiles.Cafe.GitHubReleaseByTagApiUrl + "v" + version);

    private const string GitHubReleasesJson =
        """
        [
          {
            "tag_name":"v1.0.0-beta.8",
            "draft":false,
            "published_at":"2026-07-19T14:28:42Z",
            "body":"## Beta notes",
            "assets":[
              {
                "name":"Cafe.Launcher_v1.0.0-beta.8_setup.exe",
                "browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0-beta.8/Cafe.Launcher_v1.0.0-beta.8_setup.exe",
                "size":54170696,
                "state":"uploaded"
              }
            ]
          }
        ]
        """;

    [Fact]
    public async Task CheckForUpdateAsync_WhenNewerReleaseExists_ReturnsAllReleaseFilesInApiOrder()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.2.0",
                "releaseNotes": "## Highlights\n\n- Faster updates",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0.zip",
                    "sha512": "",
                    "size": 5000000
                  },
                  {
                    "name": "Cafe.Launcher_Setup_v1.2.0.exe",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_Setup_v1.2.0.exe",
                    "sha512": "def456",
                    "size": 6000000
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.1.1");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("## Highlights\n\n- Faster updates", result.ReleaseNotes);
        Assert.Collection(
            result.Files,
            file =>
            {
                Assert.Equal("Cafe.Launcher_v1.2.0.zip", file.Name);
                Assert.Equal("https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0.zip", file.Url);
                Assert.Equal(5000000, file.Size);
            },
            file =>
            {
                Assert.Equal("Cafe.Launcher_Setup_v1.2.0.exe", file.Name);
                Assert.Equal("https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_Setup_v1.2.0.exe", file.Url);
                Assert.Equal(6000000, file.Size);
            });
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task CheckForUpdateAsync_KeepsOnlyMirrorUrlsUnderTheConfiguredBaseAndVersion()
    {
        const string package = "Cafe.Launcher_v1.2.0_setup.exe";
        var transport = CreateReleasesTransport(
            $$"""
            [
              {
                "version": "1.2.0",
                "files": [
                  {
                    "name": "{{package}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/{{package}}",
                    "mirrorUrl": "https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/{{package}}",
                    "size": 100
                  },
                  {
                    "name": "{{package}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/{{package}}",
                    "mirrorUrl": "https://evil.example/v1/downloads/v1.2.0/{{package}}",
                    "size": 100
                  },
                  {
                    "name": "{{package}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/{{package}}",
                    "mirrorUrl": "https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.1.9/{{package}}",
                    "size": 100
                  }
                ]
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.Equal(
            "https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/" + package,
            result.Files[0].MirrorUrl);
        Assert.Null(result.Files[1].MirrorUrl);
        Assert.Null(result.Files[2].MirrorUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseMatchesCurrentVersion_ReturnsNoUpdate()
    {
        var currentVersion = BuildInfo.LauncherVersion;
        var transport = CreateReleasesTransport(
            $$"""
            [
              {
                "version": "{{currentVersion}}",
                "files": [
                  {
                    "name": "Cafe.Launcher.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{currentVersion}}/Cafe.Launcher.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(BuildInfo.LauncherVersion, result.LatestVersion);
        Assert.Single(result.Files);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenServerReturnsNotFound_ReturnsFailure()
    {
        // 原假体对两端点都应答 404：代理端点的失败会降级到 GitHub 端点，
        // 后者再次 404 后失败才落为返回值。
        var transport = new StubRemoteHttpTransport(
            _ => new HttpRequestException("Not Found", null, HttpStatusCode.NotFound));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyIsUnavailable_UsesGitHubReleases()
    {
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: GitHubReleasesJson,
            proxyFailure: new HttpRequestException("proxy unavailable"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Equal("## Beta notes", result.ReleaseNotes);
        Assert.Single(result.Files);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyOmitsNotes_DefersNotesUntilRequested()
    {
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleasesUri
                ? """
                  [{
                    "version":"1.0.0-beta.8",
                    "files":[{
                      "name":"Cafe.Launcher_v1.0.0-beta.8_win-x64.zip",
                      "url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0-beta.8/Cafe.Launcher_v1.0.0-beta.8_win-x64.zip",
                      "size":100
                    }]
                  }]
                  """
                : uri == ProxyReleaseNotesUri("1.0.0-beta.8")
                    ? """{"releaseNotes":"## Highlights\n\n- Faster updates"}"""
                    : throw new InvalidOperationException($"Unexpected request URI: {uri}"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsUpdateAvailable);
        Assert.Empty(result.ReleaseNotes);
        Assert.Single(transport.RequestedUris);

        var notes = await service.LoadReleaseNotesAsync(result.LatestVersion);

        Assert.Equal("## Highlights\n\n- Faster updates", notes);
        Assert.Equal(ProxyReleaseNotesUri("1.0.0-beta.8"), transport.RequestedUris[1]);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenProxyHasNotes_DoesNotRequestGitHub()
    {
        // 回归：匿名直连 GitHub 会被共享出口 IP 的限流（403）打掉；
        // 代理有说明时不得再发 GitHub 请求。
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? """{"releaseNotes":"## Highlights"}"""
                : throw new InvalidOperationException($"Unexpected request URI: {uri}"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var notes = await service.LoadReleaseNotesAsync("1.2.0");

        Assert.Equal("## Highlights", notes);
        Assert.Equal(ProxyReleaseNotesUri("1.2.0"), Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenProxyFails_FallsBackToGitHub()
    {
        // 旧服务端没有 notes 端点（404）或代理故障时，仍回退 GitHub 直连。
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? new HttpRequestException("Not Found", null, HttpStatusCode.NotFound)
                : uri == GitHubReleaseNotesUri("1.2.0")
                    ? """{"body":"## GitHub notes"}"""
                    : throw new InvalidOperationException($"Unexpected request URI: {uri}"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var notes = await service.LoadReleaseNotesAsync("1.2.0");

        Assert.Equal("## GitHub notes", notes);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(GitHubReleaseNotesUri("1.2.0"), transport.RequestedUris[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadReleaseNotesAsync_WhenUnavailableOrEmpty_ReturnsEmpty(bool fail)
    {
        var transport = new StubRemoteHttpTransport(uri => fail
            ? new HttpRequestException("unavailable")
            : uri == ProxyReleaseNotesUri("1.2.0")
                ? """{"releaseNotes":""}"""
                : throw new InvalidOperationException($"Unexpected request URI: {uri}"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        Assert.Empty(await service.LoadReleaseNotesAsync("1.2.0"));
        // 代理应答的空说明是权威结果，不回退；两端都失败才落空。
        Assert.Equal(fail ? 2 : 1, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenCallerCancels_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var transport = new StubRemoteHttpTransport(_ => new OperationCanceledException(cancellation.Token));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.LoadReleaseNotesAsync("1.2.0", cancellation.Token));
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyReturnsInvalidJson_UsesGitHubReleases()
    {
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: GitHubReleasesJson,
            proxyFailure: new JsonException("malformed proxy payload"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Equal(GitHubReleasesUri, transport.RequestedUris[1]);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenStableChannel_TreatsHyphenatedBuildMetadataAsStable()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.2.0+build-1",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0+build-1_win-x64.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0+build-1/Cafe.Launcher_v1.2.0+build-1_win-x64.zip",
                    "size": 100
                  }
                ]
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0+build-1", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyTimesOut_UsesGitHubReleases()
    {
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: GitHubReleasesJson,
            proxyFailure: new TaskCanceledException("simulated proxy timeout"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Single(result.Files);
    }

    [Theory]
    [InlineData(SocketError.NoData, false)]
    [InlineData(SocketError.HostNotFound, false)]
    [InlineData(SocketError.NoData, true)]
    [InlineData(SocketError.HostNotFound, true)]
    public async Task CheckForUpdateAsync_WhenDnsFails_FallsBackOrReturnsFailure(
        SocketError socketError,
        bool failBothEndpoints)
    {
        // CR-20261020-221945-951F：使用真实校验器与传输层，避免替身先把裸 SocketException
        // 包成 HttpRequestException 而掩盖从 DNS 一直逃逸到设置命令的崩溃路径。
        var resolvedHosts = new List<string>();
        var dnsFailure = new SocketException((int)socketError);
        var validator = new RemoteHttpUrlValidator((host, _) =>
        {
            resolvedHosts.Add(host);
            return host == ProxyReleasesUri.IdnHost || failBothEndpoints
                ? Task.FromException<IPAddress[]>(dnsFailure)
                : Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });
        using var handler = new GitHubReleasesHandler();
        using var client = new HttpClient(handler);
        var transport = new RemoteHttpTransport(
            (_, _, _) => Task.FromResult(new HttpClientLease(client)),
            validator,
            ProxyModes.Direct);
        var service = new LauncherUpdateService(
            LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.Equal(new[] { ProxyReleasesUri.IdnHost, GitHubReleasesUri.IdnHost }, resolvedHosts);
        if (failBothEndpoints)
        {
            Assert.False(result.IsSuccessful);
            Assert.False(result.IsUpdateAvailable);
            var failure = Assert.IsType<HttpRequestException>(result.FailureException);
            Assert.Equal(HttpRequestError.NameResolutionError, failure.HttpRequestError);
            Assert.Same(dnsFailure, failure.InnerException);
            Assert.Equal(0, handler.RequestCount);
        }
        else
        {
            Assert.True(result.IsSuccessful);
            Assert.True(result.IsUpdateAvailable);
            Assert.Equal("1.0.0-beta.8", result.LatestVersion);
            Assert.Single(result.Files);
            Assert.Equal(1, handler.RequestCount);
        }
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyUrlIsRejected_UsesGitHubReleases()
    {
        // 与 RemoteHttpUrlValidator 的拒绝异常同形：传输契约把 URL 校验失败
        // 映射为 InvalidOperationException（CR-20260921-070313-7BDC——本机 DNS
        // 以私网 ULA 应答更新端点曾使检查直接崩溃）。
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: GitHubReleasesJson,
            proxyFailure: new InvalidOperationException(
                "Remote URL resolves to a blocked network address. Blocked: fdfe:dcba:9876::14a"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Single(result.Files);
        Assert.Equal(GitHubReleasesUri, transport.RequestedUris[1]);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenUrlIsRejectedOnBothEndpoints_ReturnsFailure()
    {
        // 两个端点的 DNS 都被拒绝时检查必须落为失败返回值，而不是异常逃逸到
        // Dispatcher（CR-20260921-070313-7BDC 的崩溃形态）。
        var transport = new StubRemoteHttpTransport(_ => new InvalidOperationException(
            "Remote URL resolves to a blocked network address. Blocked: fdfe:dcba:9876::14a"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.IsType<InvalidOperationException>(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenRequiredFieldsAreMissing_ReturnsFailure()
    {
        var transport = CreateReleasesTransport("""[{"files":[]}]""");
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenVersionIsNotSemver_ReturnsFailure()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "latest",
                "files": [
                  {
                    "name": "Cafe.Launcher.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenInvalidVersionPrecedesValidVersion_UsesValidVersion()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "latest",
                "files": [
                  {
                    "name": "latest.zip",
                    "url": "https://example.com/latest.zip",
                    "sha512": "invalid",
                    "size": 100
                  }
                ]
              },
              {
                "version": "1.2.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0.zip",
                    "sha512": "abc123",
                    "size": 5000000
                  }
                ]
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseFileIsOutsideReleaseRepository_ReturnsFailure()
    {
        var transport = CreateReleasesTransport(
            """[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":100}]}]""");
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseFilesAreMissing_ReturnsValidationFailureMessage()
    {
        var transport = CreateReleasesTransport("""[{"version":"1.2.0","files":[]}]""");
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("files must contain at least one entry", result.FailureMessage);
    }

    [Theory]
    [InlineData("""[{"version":"1.2.0","files":[]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"","url":"https://example.com/update.zip","sha512":"","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"","sha512":"","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"file:///tmp/update.zip","sha512":"","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"mailto:updates@example.com","sha512":"","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","sha512":"","size":0}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","sha512":"","size":-1}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"valid.zip","url":"https://example.com/valid.zip","sha512":"","size":100},{"name":"","url":"https://example.com/invalid.zip","sha512":"","size":100}]}]""")]
    public async Task CheckForUpdateAsync_WhenDownloadFileIsInvalid_ReturnsFailure(string response)
    {
        var transport = CreateReleasesTransport(response);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public void IsNewerVersion_WhenStableReleaseMatchesPrereleaseCore_ReturnsTrue()
    {
        Assert.True(LauncherUpdateService.IsNewerVersion("1.2.0", "1.2.0-beta.1"));
    }

    [Fact]
    public void IsNewerVersion_WhenStableVersionsMatch_ReturnsFalse()
    {
        Assert.False(LauncherUpdateService.IsNewerVersion("1.2.0", "1.2.0"));
    }

    [Fact]
    public void IsNewerVersion_WhenLatestCoreIsLower_ReturnsFalse()
    {
        Assert.False(LauncherUpdateService.IsNewerVersion("1.1.9", "1.2.0-beta.1"));
    }

    // ── Channel filtering ──────────────────────────────────────────────────

    [Fact]
    public async Task CheckForUpdateAsync_WhenBetaChannel_PicksFirstRelease()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.1.0-beta.2",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.1.0-beta.2.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.1.0-beta.2/Cafe.Launcher_v1.1.0-beta.2.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              },
              {
                "version": "1.0.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.0.0.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher_v1.0.0.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        // Current version "1.0.0-beta.1" (prerelease) — override version
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.1");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.1.0-beta.2", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenStableChannel_SkipsPrerelease()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "2.0.0-beta.1",
                "files": [
                  {
                    "name": "Cafe.Launcher_v2.0.0-beta.1.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v2.0.0-beta.1/Cafe.Launcher_v2.0.0-beta.1.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              },
              {
                "version": "1.5.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.5.0.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.5.0/Cafe.Launcher_v1.5.0.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.5.0", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenStableChannel_OnlyPrereleasesExist_ReturnsUpToDate()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.5.0-beta.1",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.5.0-beta.1.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.5.0-beta.1/Cafe.Launcher_v1.5.0-beta.1.zip",
                    "sha512": "abc",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenStableChannel_CurrentPrereleaseReceivesStableRelease()
    {
        var transport = CreateReleasesTransport(
            """
            [{
              "version": "1.0.0",
              "files": [{
                "name": "Cafe.Launcher_v1.0.0_setup.exe",
                "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher_v1.0.0_setup.exe",
                "size": 100
              }]
            }]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0-beta.10");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0", result.LatestVersion);
        Assert.Single(result.Files);
    }

    // ── Prerelease label comparison ────────────────────────────────────────

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_HigherNumericSuffix_ReturnsTrue()
    {
        Assert.True(LauncherUpdateService.IsNewerVersion("1.2.0-beta.2", "1.2.0-beta.1"));
    }

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_SameSuffix_ReturnsFalse()
    {
        Assert.False(LauncherUpdateService.IsNewerVersion("1.2.0-beta.1", "1.2.0-beta.1"));
    }

    [Fact]
    public void IsNewerVersion_WhenLatestPrerelease_CurrentStable_ReturnsFalse()
    {
        Assert.False(LauncherUpdateService.IsNewerVersion("1.2.0-beta.1", "1.2.0"));
    }

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_BetaVsAlpha_ReturnsTrue()
    {
        Assert.True(LauncherUpdateService.IsNewerVersion("1.2.0-beta.1", "1.2.0-alpha.1"));
    }

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_NumericLowerThanAlpha_ReturnsFalse()
    {
        Assert.False(LauncherUpdateService.IsNewerVersion("1.2.0-1", "1.2.0-alpha"));
    }

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_MoreFieldsHigher_ReturnsTrue()
    {
        Assert.True(LauncherUpdateService.IsNewerVersion("1.2.0-beta.1.fix", "1.2.0-beta.1"));
    }

    [Fact]
    public void IsNewerVersion_WhenBothPrereleases_Beta11VsBeta2_ReturnsTrue()
    {
        Assert.True(LauncherUpdateService.IsNewerVersion("1.0.0-beta.11", "1.0.0-beta.2"));
    }

    // ── 自更新信任链绑定：声明版本、下载 tag 与包名必须是同一版本 ──────────

    [Theory]
    // 跨 tag：声明新版本，包与清单却指向旧 release 的资产。
    [InlineData("1.2.0", "v1.1.0", "Cafe.Launcher_v1.1.0_win-x64.zip")]
    // 跨版本文件名：tag 对，包名仍是旧版本。
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_win-x64.zip")]
    // 前缀混淆：beta.11 的资产不能冒充 beta.1（纯子串匹配会放过这一例）。
    [InlineData("1.2.0-beta.1", "v1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.11_win-x64.zip")]
    // 稳定版 tag 不能携带预发布命名的包。
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip")]
    // Linux 应用内更新包同样受版本绑定约束。
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.AppImage")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.deb")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.rpm")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.pkg.tar.zst")]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsMismatched_ReturnsFailure(
        string declaredVersion,
        string downloadTag,
        string packageName)
    {
        var transport = CreateReleasesTransport(
            $$"""
            [
              {
                "version": "{{declaredVersion}}",
                "files": [
                  {
                    "name": "{{packageName}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/{{downloadTag}}/{{packageName}}",
                    "size": 100
                  },
                  {
                    "name": "SHA256SUMS",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/{{downloadTag}}/SHA256SUMS",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    [Theory]
    // 合法 stable：安装版包名与 SHA256SUMS 都在同一 tag 下。
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_setup.exe")]
    // 合法 prerelease：便携包名与 SHA256SUMS 都在同一 tag 下。
    [InlineData("1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip")]
    // 合法 Linux 应用内更新包。
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.AppImage")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.deb")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.rpm")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.pkg.tar.zst")]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsBound_Succeeds(
        string version,
        string packageName)
    {
        var transport = CreateReleasesTransport(
            $$"""
            [
              {
                "version": "{{version}}",
                "files": [
                  {
                    "name": "{{packageName}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{version}}/{{packageName}}",
                    "size": 100
                  },
                  {
                    "name": "SHA256SUMS",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{version}}/SHA256SUMS",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(version, result.LatestVersion);
    }

    // ── 自更新包名必须是单一文件名段（AUD-UPD-001）──────────────────────

    [Theory]
    // 反斜杠上跳：同时满足 _setup.exe 后缀与 v1.2.0_ 版本串条件的经典形态。
    [InlineData("v1.2.0_..\\..\\x_setup.exe")]
    [InlineData("v1.2.0_..\\x_win-x64.zip")]
    // 正斜杠同样是分隔符，两个平台都必须拒绝。
    [InlineData("v1.2.0_/tmp/x_setup.exe")]
    // 两种分隔符同现。
    [InlineData("v1.2.0_a\\b/c_setup.exe")]
    // 绝对路径形态。
    [InlineData("C:\\temp\\v1.2.0_x_setup.exe")]
    [InlineData("/tmp/v1.2.0_x_win-x64.zip")]
    public async Task CheckForUpdateAsync_WhenPackageNameIsNotASingleFileName_ReturnsFailure(
        string packageName)
    {
        var transport = CreateReleasesTransport(ReleasesJsonWithPackageName("1.2.0", packageName));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal("files[0].name must be a single file name", result.FailureMessage);
    }

    [Theory]
    [InlineData("Cafe.Launcher_v1.4.0_win-x64.zip")]
    [InlineData("Cafe.Launcher_v1.4.0_setup.exe")]
    public async Task CheckForUpdateAsync_WhenPackageNameIsASingleFileName_AcceptsTheRelease(
        string packageName)
    {
        var transport = CreateReleasesTransport(
            $$"""
            [
              {
                "version": "1.4.0",
                "files": [
                  {
                    "name": "{{packageName}}",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.4.0/{{packageName}}",
                    "size": 100
                  },
                  {
                    "name": "SHA256SUMS",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.4.0/SHA256SUMS",
                    "size": 100
                  }
                ],
                "releaseDate": "2026-06-15T00:00:00Z"
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.4.0", result.LatestVersion);
        Assert.Equal(packageName, result.Files[0].Name);
    }

    // ── 版本校验、排序、诊断日志与异常分支覆盖 ────────────────────────────

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task CheckForUpdateAsync_WhenReleaseListIsNullOrEmpty_ReturnsFailure(string payload)
    {
        var transport = CreateReleasesTransport(payload);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("No release metadata was returned.", result.FailureMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenCurrentVersionIsInvalidOrMissingBuildIdentity_ReturnsFailure()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.2.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0_win-x64.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip",
                    "size": 100
                  }
                ]
              }
            ]
            """);
        var diagnostics = new RecordingDiagnostics();
        // Production constructor with null buildIdentity produces an empty currentVersion.
        var service = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            transport,
            diagnostics,
            buildIdentity: null);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("The current launcher version is invalid.", result.FailureMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleasesAreUnsortedAndContainDuplicates_PicksHighestVersion()
    {
        var transport = CreateReleasesTransport(
            """
            [
              {
                "version": "1.0.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.0.0_win-x64.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher_v1.0.0_win-x64.zip",
                    "size": 100
                  }
                ]
              },
              {
                "version": "1.2.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0_win-x64.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip",
                    "size": 100
                  }
                ]
              },
              {
                "version": "1.2.0",
                "files": [
                  {
                    "name": "Cafe.Launcher_v1.2.0_win-x64.zip",
                    "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip",
                    "size": 100
                  }
                ]
              }
            ]
            """);
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenCallerCancels_PropagatesCancellationWithoutFallback()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var transport = new StubRemoteHttpTransport(_ => new OperationCanceledException(cancellation.Token));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.CheckForUpdateAsync(UpdateChannels.Beta, cancellation.Token));
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseFilesFailTrustValidation_LogsToDiagnostics()
    {
        var transport = CreateReleasesTransport("""[{"version":"1.2.0","files":[]}]""");
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            transport,
            currentVersionOverride: "1.0.0",
            diagnosticsOverride: diagnostics);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Contains(
            diagnostics.Messages,
            message => message.Contains("LauncherUpdate", StringComparison.Ordinal)
                && message.Contains("invalid release file data", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("http", "Launcher update check failed — HTTP request error")]
    [InlineData("json", "Launcher update check failed — JSON deserialization error")]
    [InlineData("timeout", "Launcher update check failed — request timeout")]
    [InlineData("rejected", "Launcher update check failed — request URL was rejected")]
    public async Task CheckForUpdateAsync_WhenBothEndpointsFailWithDiagnostics_LogsErrorAndReturnsFailure(
        string failureKind,
        string expectedDiagnosticsMessage)
    {
        Exception CreateException() => failureKind switch
        {
            "http" => new HttpRequestException("endpoint down"),
            "json" => new JsonException("invalid json"),
            "timeout" => new TaskCanceledException("request timed out"),
            "rejected" => new InvalidOperationException("blocked private address"),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind))
        };

        var transport = new StubRemoteHttpTransport(_ => CreateException());
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            transport,
            diagnostics,
            buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.NotNull(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Contains(
            diagnostics.Errors,
            entry => entry.Title == "LauncherUpdate" && entry.Message == expectedDiagnosticsMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenBothEndpointsTimeOutWithoutDiagnostics_ReturnsFailure()
    {
        var transport = new StubRemoteHttpTransport(_ => new TaskCanceledException("request timed out"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.IsType<TaskCanceledException>(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenGitHubFallbackHasPlainTagDraftAndPendingAsset_FiltersAndNormalizes()
    {
        const string gitHubPayload = """
            [
              {
                "tag_name": "v2.0.0",
                "draft": true,
                "published_at": "2026-07-20T00:00:00Z",
                "body": "draft notes",
                "assets": []
              },
              {
                "tag_name": "1.2.0",
                "draft": false,
                "published_at": "2026-07-19T00:00:00Z",
                "body": "plain tag notes",
                "assets": [
                  {
                    "name": "Cafe.Launcher_v1.2.0_win-x64.zip",
                    "browser_download_url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip",
                    "size": 100,
                    "state": "uploaded"
                  },
                  {
                    "name": "partial.zip",
                    "browser_download_url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/partial.zip",
                    "size": 50,
                    "state": "starter"
                  }
                ]
              }
            ]
            """;
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: gitHubPayload,
            proxyFailure: new HttpRequestException("proxy down"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("plain tag notes", result.ReleaseNotes);
        var asset = Assert.Single(result.Files);
        Assert.Equal("Cafe.Launcher_v1.2.0_win-x64.zip", asset.Name);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenProxyOrGitHubReturnsNull_ReturnsEmptyString()
    {
        var proxyNullTransport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? "null"
                : throw new InvalidOperationException($"Unexpected URI: {uri}"));
        var proxyNullService = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            proxyNullTransport,
            currentVersionOverride: "1.0.0");

        Assert.Empty(await proxyNullService.LoadReleaseNotesAsync("1.2.0"));
        Assert.Single(proxyNullTransport.RequestedUris);

        var gitHubNullTransport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? new HttpRequestException("proxy down")
                : uri == GitHubReleaseNotesUri("1.2.0")
                    ? "null"
                    : throw new InvalidOperationException($"Unexpected URI: {uri}"));
        var gitHubNullService = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            gitHubNullTransport,
            currentVersionOverride: "1.0.0");

        Assert.Empty(await gitHubNullService.LoadReleaseNotesAsync("1.2.0"));
        Assert.Equal(2, gitHubNullTransport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenCancelledDuringGitHubFallback_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var transport = new StubRemoteHttpTransport(uri =>
        {
            if (uri == ProxyReleaseNotesUri("1.2.0"))
            {
                return new HttpRequestException("proxy down");
            }

            cancellation.Cancel();
            return new OperationCanceledException(cancellation.Token);
        });
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.LoadReleaseNotesAsync("1.2.0", cancellation.Token));
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenBothEndpointsFailWithDiagnostics_LogsMessageAndReturnsEmpty()
    {
        var transport = new StubRemoteHttpTransport(_ => new HttpRequestException("both down"));
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherUpdateService(
            LauncherProfiles.Cafe,
            transport,
            currentVersionOverride: "1.0.0",
            diagnosticsOverride: diagnostics);

        var notes = await service.LoadReleaseNotesAsync("1.2.0");

        Assert.Empty(notes);
        Assert.Contains(
            diagnostics.Messages,
            message => message.Contains("Release notes could not be loaded:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not-a-version", "1.0.0")]
    [InlineData("1.0.0", "not-a-version")]
    public void IsNewerVersion_WhenEitherVersionIsInvalid_ReturnsFalse(string latest, string current)
    {
        Assert.False(LauncherUpdateService.IsNewerVersion(latest, current));
    }

    /// <summary>
    /// 一版发布，其 Windows 包携带 <paramref name="packageName"/>。URL 保持良性，这样拒绝
    /// 只可能来自包名校验，而不是 URI 规范化（"./.." 段会被 <see cref="Uri"/> 预先折叠）。
    /// </summary>
    private static string ReleasesJsonWithPackageName(string version, string packageName) => $$"""
        [
          {
            "version": "{{version}}",
            "files": [
              {
                "name": {{JsonSerializer.Serialize(packageName)}},
                "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{version}}/Cafe.Launcher_v{{version}}_setup.exe",
                "size": 100
              },
              {
                "name": "SHA256SUMS",
                "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{version}}/SHA256SUMS",
                "size": 100
              }
            ],
            "releaseDate": "2026-06-15T00:00:00Z"
          }
        ]
        """;

    /// <summary>
    /// Builds a transport that answers the server proxy releases endpoint with
    /// <paramref name="proxyReleasesJson"/> (or fails it with
    /// <paramref name="proxyFailure"/>) and the GitHub releases endpoint with
    /// <paramref name="gitHubReleasesJson"/>, mirroring the server-to-GitHub
    /// fallback discipline under test.
    /// </summary>
    private static StubRemoteHttpTransport CreateReleasesTransport(
        string proxyReleasesJson = "",
        string? gitHubReleasesJson = null,
        Exception? proxyFailure = null) =>
        new(uri =>
        {
            if (uri == ProxyReleasesUri)
            {
                return (object?)proxyFailure ?? proxyReleasesJson;
            }

            if (uri == GitHubReleasesUri)
            {
                return gitHubReleasesJson
                    ?? throw new InvalidOperationException($"Unexpected request to {uri} without GitHub release data.");
            }

            throw new InvalidOperationException($"Unexpected request URI: {uri}");
        });

    /// <summary>只应答 GitHub 端点；DNS 失败的请求不得抵达发送阶段。</summary>
    private sealed class GitHubReleasesHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Assert.Equal(GitHubReleasesUri, request.RequestUri);
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(GitHubReleasesJson)
            });
        }
    }
}
