using System.Net.Sockets;
using System.Text.Json;
using Cafe.Launcher.Constants;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class LauncherUpdateServiceTests
{
    private const string ReleaseDownloadBase = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/";

    private static readonly Uri ProxyReleasesUri =
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.LauncherReleasesPath);

    private static readonly Uri GitHubReleasesUri = new(LauncherProfiles.Cafe.GitHubReleasesApiUrl);

    private static Uri ProxyReleaseNotesUri(string version) =>
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.GetLauncherReleaseNotesPath(version));

    private static Uri GitHubReleaseNotesUri(string version) =>
        new(LauncherProfiles.Cafe.GitHubReleaseByTagApiUrl + "v" + version);

    private const string GitHubReleasesJson =
        """
        [{"tag_name":"v1.0.0-beta.8","draft":false,"published_at":"2026-07-19T14:28:42Z","body":"## Beta notes","assets":[
          {"name":"Cafe.Launcher_v1.0.0-beta.8_setup.exe","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0-beta.8/Cafe.Launcher_v1.0.0-beta.8_setup.exe","size":54170696,"state":"uploaded"}
        ]}]
        """;

    [Fact]
    public async Task CheckForUpdateAsync_WhenNewerReleaseExists_ReturnsAllReleaseFilesInApiOrder()
    {
        var transport = CreateReleasesTransport(ReleasesJson(Release(
            "1.2.0",
            notes: "## Highlights\n\n- Faster updates",
            files:
            [
                ReleaseFileJson("Cafe.Launcher_v1.2.0.zip", "v1.2.0", 5000000),
                ReleaseFileJson("Cafe.Launcher_Setup_v1.2.0.exe", "v1.2.0", 6000000)
            ])));
        var result = await CreateService(transport, "1.1.1").CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("## Highlights\n\n- Faster updates", result.ReleaseNotes);
        Assert.Collection(
            result.Files,
            file =>
            {
                Assert.Equal("Cafe.Launcher_v1.2.0.zip", file.Name);
                Assert.Equal(ReleaseDownloadBase + "v1.2.0/Cafe.Launcher_v1.2.0.zip", file.Url);
                Assert.Equal(5000000, file.Size);
            },
            file =>
            {
                Assert.Equal("Cafe.Launcher_Setup_v1.2.0.exe", file.Name);
                Assert.Equal(ReleaseDownloadBase + "v1.2.0/Cafe.Launcher_Setup_v1.2.0.exe", file.Url);
                Assert.Equal(6000000, file.Size);
            });
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task CheckForUpdateAsync_KeepsOnlyMirrorUrlsUnderTheConfiguredBaseAndVersion()
    {
        const string package = "Cafe.Launcher_v1.2.0_setup.exe";
        var transport = CreateReleasesTransport(ReleasesJson(Release(
            "1.2.0",
            files:
            [
                ReleaseFileJson(package, "v1.2.0", mirrorUrl: $"https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/{package}"),
                ReleaseFileJson(package, "v1.2.0", mirrorUrl: $"https://evil.example/v1/downloads/v1.2.0/{package}"),
                ReleaseFileJson(package, "v1.2.0", mirrorUrl: $"https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.1.9/{package}")
            ])));

        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.Equal("https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/" + package, result.Files[0].MirrorUrl);
        Assert.Null(result.Files[1].MirrorUrl);
        Assert.Null(result.Files[2].MirrorUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseMatchesCurrentVersion_ReturnsNoUpdate()
    {
        var currentVersion = BuildInfo.LauncherVersion;
        var transport = CreateReleasesTransport(ReleasesJson(Release(
            currentVersion,
            files: [ReleaseFileJson("Cafe.Launcher.zip", $"v{currentVersion}")])));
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
        var transport = new StubRemoteHttpTransport(_ => new HttpRequestException("Not Found", null, HttpStatusCode.NotFound));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Theory]
    [InlineData("http")]
    [InlineData("json")]
    [InlineData("timeout")]
    [InlineData("rejected")]
    public async Task CheckForUpdateAsync_WhenProxyFailsRecoverably_FallsBackToGitHubReleases(string failureKind)
    {
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: GitHubReleasesJson,
            proxyFailure: CreateFailure(failureKind));

        var result = await CreateService(transport, "1.0.0-beta.7").CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Equal("## Beta notes", result.ReleaseNotes);
        Assert.Single(result.Files);
        Assert.Equal(GitHubReleasesUri, transport.RequestedUris[1]);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyOmitsNotes_DefersNotesUntilRequested()
    {
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleasesUri
                ? ReleasesJson(Release("1.0.0-beta.8"))
                : uri == ProxyReleaseNotesUri("1.0.0-beta.8")
                    ? """{"releaseNotes":"## Highlights\n\n- Faster updates"}"""
                    : throw new InvalidOperationException($"Unexpected request URI: {uri}"));
        var service = CreateService(transport, "1.0.0-beta.7");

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
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? """{"releaseNotes":"## Highlights"}"""
                : throw new InvalidOperationException($"Unexpected request URI: {uri}"));

        var notes = await CreateService(transport).LoadReleaseNotesAsync("1.2.0");

        Assert.Equal("## Highlights", notes);
        Assert.Equal(ProxyReleaseNotesUri("1.2.0"), Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenProxyFails_FallsBackToGitHub()
    {
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? new HttpRequestException("Not Found", null, HttpStatusCode.NotFound)
                : uri == GitHubReleaseNotesUri("1.2.0")
                    ? """{"body":"## GitHub notes"}"""
                    : throw new InvalidOperationException($"Unexpected request URI: {uri}"));

        var notes = await CreateService(transport).LoadReleaseNotesAsync("1.2.0");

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

        Assert.Empty(await CreateService(transport).LoadReleaseNotesAsync("1.2.0"));
        Assert.Equal(fail ? 2 : 1, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenCallerCancels_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var transport = new StubRemoteHttpTransport(_ => new OperationCanceledException(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(transport).LoadReleaseNotesAsync("1.2.0", cancellation.Token));
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenStableChannel_TreatsHyphenatedBuildMetadataAsStable()
    {
        var transport = CreateReleasesTransport(ReleasesJson(Release("1.2.0+build-1")));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0+build-1", result.LatestVersion);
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

        var result = await CreateService(transport, "1.0.0-beta.7").CheckForUpdateAsync(UpdateChannels.Beta);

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
    public async Task CheckForUpdateAsync_WhenUrlIsRejectedOnBothEndpoints_ReturnsFailure()
    {
        var transport = new StubRemoteHttpTransport(_ => CreateFailure("rejected"));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.IsType<InvalidOperationException>(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Theory]
    [InlineData("""[{"files":[]}]""")]
    [InlineData("""[{"version":"latest","files":[{"name":"Cafe.Launcher.zip","url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher.zip","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"","url":"https://example.com/update.zip","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"file:///tmp/update.zip","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"mailto:updates@example.com","size":100}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":0}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":-1}]}]""")]
    [InlineData("""[{"version":"1.2.0","files":[{"name":"valid.zip","url":"https://example.com/valid.zip","size":100},{"name":"","url":"https://example.com/invalid.zip","size":100}]}]""")]
    public async Task CheckForUpdateAsync_WhenMetadataOrDownloadFileIsInvalid_ReturnsFailure(string response)
    {
        var result = await CreateService(CreateReleasesTransport(response)).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenInvalidVersionPrecedesValidVersion_UsesValidVersion()
    {
        var transport = CreateReleasesTransport(ReleasesJson(
            """{"version":"latest","files":[{"name":"latest.zip","url":"https://example.com/latest.zip","size":100}]}""",
            Release("1.2.0")));

        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseFilesAreMissing_ReturnsValidationFailureMessageAndLogs()
    {
        var diagnostics = new RecordingDiagnostics();
        var transport = CreateReleasesTransport("""[{"version":"1.2.0","files":[]}]""");
        var service = CreateService(transport, diagnostics: diagnostics);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("files must contain at least one entry", result.FailureMessage);
        Assert.Contains(
            diagnostics.Messages,
            message => message.Contains("LauncherUpdate", StringComparison.Ordinal)
                && message.Contains("invalid release file data", StringComparison.Ordinal));
    }

    // ── Channel filtering ──────────────────────────────────────────────────

    [Theory]
    [InlineData(UpdateChannels.Beta, "1.0.0-beta.1", "1.1.0-beta.2", "1.0.0", true, "1.1.0-beta.2")]
    [InlineData(UpdateChannels.Stable, "1.0.0", "2.0.0-beta.1", "1.5.0", true, "1.5.0")]
    [InlineData(UpdateChannels.Stable, "1.0.0", "1.5.0-beta.1", null, false, null)]
    [InlineData(UpdateChannels.Stable, "1.0.0-beta.10", "1.0.0", null, true, "1.0.0")]
    public async Task CheckForUpdateAsync_FiltersReleasesByChannel(
        string channel,
        string currentVersion,
        string firstVersion,
        string? secondVersion,
        bool expectedAvailable,
        string? expectedLatest)
    {
        var entries = secondVersion is null
            ? new[] { Release(firstVersion) }
            : [Release(firstVersion), Release(secondVersion)];
        var result = await CreateService(CreateReleasesTransport(ReleasesJson(entries)), currentVersion)
            .CheckForUpdateAsync(channel);

        Assert.True(result.IsSuccessful);
        Assert.Equal(expectedAvailable, result.IsUpdateAvailable);
        if (expectedLatest is not null)
        {
            Assert.Equal(expectedLatest, result.LatestVersion);
            Assert.Single(result.Files);
        }
    }

    // ── Version & prerelease comparison ────────────────────────────────────

    [Theory]
    [InlineData("1.2.0", "1.2.0-beta.1", true)]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("1.1.9", "1.2.0-beta.1", false)]
    [InlineData("1.2.0-beta.2", "1.2.0-beta.1", true)]
    [InlineData("1.2.0-beta.1", "1.2.0-beta.1", false)]
    [InlineData("1.2.0-beta.1", "1.2.0", false)]
    [InlineData("1.2.0-beta.1", "1.2.0-alpha.1", true)]
    [InlineData("1.2.0-1", "1.2.0-alpha", false)]
    [InlineData("1.2.0-beta.1.fix", "1.2.0-beta.1", true)]
    [InlineData("1.0.0-beta.11", "1.0.0-beta.2", true)]
    [InlineData("not-a-version", "1.0.0", false)]
    [InlineData("1.0.0", "not-a-version", false)]
    public void IsNewerVersion_FollowsSemverPrecedence(string latest, string current, bool expected) =>
        Assert.Equal(expected, LauncherUpdateService.IsNewerVersion(latest, current));

    // ── Trust chain & package filename validation ──────────────────────────

    [Theory]
    [InlineData("1.2.0", "v1.1.0", "Cafe.Launcher_v1.1.0_win-x64.zip")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_win-x64.zip")]
    [InlineData("1.2.0-beta.1", "v1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.11_win-x64.zip")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.AppImage")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.deb")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.rpm")]
    [InlineData("1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.pkg.tar.zst")]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsMismatched_ReturnsFailure(
        string declaredVersion,
        string downloadTag,
        string packageName)
    {
        var transport = CreateReleasesTransport(ReleaseWithChecksums(declaredVersion, packageName, downloadTag));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    [Theory]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_setup.exe")]
    [InlineData("1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.AppImage")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.deb")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.rpm")]
    [InlineData("1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.pkg.tar.zst")]
    [InlineData("1.4.0", "Cafe.Launcher_v1.4.0_win-x64.zip")]
    [InlineData("1.4.0", "Cafe.Launcher_v1.4.0_setup.exe")]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsBound_Succeeds(string version, string packageName)
    {
        var transport = CreateReleasesTransport(ReleaseWithChecksums(version, packageName, $"v{version}"));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(version, result.LatestVersion);
        Assert.Equal(packageName, result.Files[0].Name);
    }

    [Theory]
    [InlineData("v1.2.0_..\\..\\x_setup.exe")]
    [InlineData("v1.2.0_..\\x_win-x64.zip")]
    [InlineData("v1.2.0_/tmp/x_setup.exe")]
    [InlineData("v1.2.0_a\\b/c_setup.exe")]
    [InlineData("C:\\temp\\v1.2.0_x_setup.exe")]
    [InlineData("/tmp/v1.2.0_x_win-x64.zip")]
    public async Task CheckForUpdateAsync_WhenPackageNameIsNotASingleFileName_ReturnsFailure(string packageName)
    {
        var transport = CreateReleasesTransport(ReleaseWithChecksums(
            "1.2.0",
            packageName,
            "v1.2.0",
            urlFileName: "Cafe.Launcher_v1.2.0_setup.exe"));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal("files[0].name must be a single file name", result.FailureMessage);
    }

    // ── Edge cases, sorting, cancellation, diagnostics ─────────────────────

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task CheckForUpdateAsync_WhenReleaseListIsNullOrEmpty_ReturnsFailure(string payload)
    {
        var result = await CreateService(CreateReleasesTransport(payload)).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("No release metadata was returned.", result.FailureMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenCurrentVersionIsInvalidOrMissingBuildIdentity_ReturnsFailure()
    {
        var transport = CreateReleasesTransport(ReleasesJson(Release("1.2.0")));
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, new RecordingDiagnostics(), buildIdentity: null);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("The current launcher version is invalid.", result.FailureMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleasesAreUnsortedAndContainDuplicates_PicksHighestVersion()
    {
        var transport = CreateReleasesTransport(ReleasesJson(Release("1.0.0"), Release("1.2.0"), Release("1.2.0")));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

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

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta, cancellation.Token));
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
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
        var transport = new StubRemoteHttpTransport(_ => CreateFailure(failureKind));
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherUpdateService(LauncherProfiles.Cafe, transport, diagnostics, buildIdentity: BuildInfo.Identity);

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.NotNull(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Contains(diagnostics.Errors, entry => entry.Title == "LauncherUpdate" && entry.Message == expectedDiagnosticsMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenBothEndpointsTimeOutWithoutDiagnostics_ReturnsFailure()
    {
        var transport = new StubRemoteHttpTransport(_ => CreateFailure("timeout"));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.IsType<TaskCanceledException>(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenGitHubFallbackHasPlainTagDraftAndPendingAsset_FiltersAndNormalizes()
    {
        const string gitHubPayload = """
            [
              {"tag_name":"v2.0.0","draft":true,"published_at":"2026-07-20T00:00:00Z","body":"draft notes","assets":[]},
              {"tag_name":"1.2.0","draft":false,"published_at":"2026-07-19T00:00:00Z","body":"plain tag notes","assets":[
                {"name":"Cafe.Launcher_v1.2.0_win-x64.zip","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip","size":100,"state":"uploaded"},
                {"name":"partial.zip","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/partial.zip","size":50,"state":"starter"}
              ]}
            ]
            """;
        var transport = CreateReleasesTransport(
            gitHubReleasesJson: gitHubPayload,
            proxyFailure: new HttpRequestException("proxy down"));

        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("plain tag notes", result.ReleaseNotes);
        Assert.Equal("Cafe.Launcher_v1.2.0_win-x64.zip", Assert.Single(result.Files).Name);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenProxyOrGitHubReturnsNull_ReturnsEmptyString()
    {
        var proxyNullTransport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0") ? "null" : throw new InvalidOperationException($"Unexpected URI: {uri}"));
        Assert.Empty(await CreateService(proxyNullTransport).LoadReleaseNotesAsync("1.2.0"));
        Assert.Single(proxyNullTransport.RequestedUris);

        var gitHubNullTransport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0")
                ? new HttpRequestException("proxy down")
                : uri == GitHubReleaseNotesUri("1.2.0")
                    ? "null"
                    : throw new InvalidOperationException($"Unexpected URI: {uri}"));
        Assert.Empty(await CreateService(gitHubNullTransport).LoadReleaseNotesAsync("1.2.0"));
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

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(transport).LoadReleaseNotesAsync("1.2.0", cancellation.Token));
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenBothEndpointsFailWithDiagnostics_LogsMessageAndReturnsEmpty()
    {
        var transport = new StubRemoteHttpTransport(_ => new HttpRequestException("both down"));
        var diagnostics = new RecordingDiagnostics();

        Assert.Empty(await CreateService(transport, diagnostics: diagnostics).LoadReleaseNotesAsync("1.2.0"));
        Assert.Contains(
            diagnostics.Messages,
            message => message.Contains("Release notes could not be loaded:", StringComparison.Ordinal));
    }

    private static LauncherUpdateService CreateService(
        IRemoteHttpTransport transport,
        string currentVersion = "1.0.0",
        ILauncherDiagnostics? diagnostics = null) =>
        new(LauncherProfiles.Cafe, transport, currentVersionOverride: currentVersion, diagnosticsOverride: diagnostics);

    private static Exception CreateFailure(string kind) => kind switch
    {
        "http" => new HttpRequestException("endpoint down"),
        "json" => new JsonException("invalid json"),
        "timeout" => new TaskCanceledException("request timed out"),
        "rejected" => new InvalidOperationException("Remote URL resolves to a blocked network address. Blocked: fdfe:dcba:9876::14a"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static string ReleasesJson(params string[] releases) => $"[{string.Join(",", releases)}]";

    private static string Release(string version, string? notes = null, string[]? files = null)
    {
        var fileItems = files ?? [ReleaseFileJson($"Cafe.Launcher_v{version}_win-x64.zip", $"v{version}")];
        var notesField = notes is null ? "" : $"\"releaseNotes\":{JsonSerializer.Serialize(notes)},";
        return $$"""{"version":{{JsonSerializer.Serialize(version)}},{{notesField}}"files":[{{string.Join(",", fileItems)}}],"releaseDate":"2026-06-15T00:00:00Z"}""";
    }

    private static string ReleaseFileJson(
        string name,
        string downloadTag,
        long size = 100,
        string? mirrorUrl = null,
        string? urlFileName = null)
    {
        var url = $"{ReleaseDownloadBase}{downloadTag}/{urlFileName ?? name}";
        var mirrorField = mirrorUrl is null ? "" : $",\"mirrorUrl\":{JsonSerializer.Serialize(mirrorUrl)}";
        return $$"""{"name":{{JsonSerializer.Serialize(name)}},"url":{{JsonSerializer.Serialize(url)}}{{mirrorField}},"size":{{size}}}""";
    }

    private static string ReleaseWithChecksums(string version, string packageName, string downloadTag, string? urlFileName = null) =>
        ReleasesJson(Release(
            version,
            files:
            [
                ReleaseFileJson(packageName, downloadTag, urlFileName: urlFileName),
                ReleaseFileJson("SHA256SUMS", downloadTag)
            ]));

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

    private sealed class GitHubReleasesHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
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
