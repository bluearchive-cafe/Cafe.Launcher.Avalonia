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
    private static readonly Uri ProxyReleasesUri = new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.LauncherReleasesPath);
    private static readonly Uri GitHubReleasesUri = new(LauncherProfiles.Cafe.GitHubReleasesApiUrl);

    private static Uri ProxyReleaseNotesUri(string version) =>
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.GetLauncherReleaseNotesPath(version));

    private static Uri GitHubReleaseNotesUri(string version) =>
        new(LauncherProfiles.Cafe.GitHubReleaseByTagApiUrl + "v" + version);

    private const string GitHubReleasesJson =
        """[{"tag_name":"v1.0.0-beta.8","draft":false,"published_at":"2026-07-19T14:28:42Z","body":"## Beta notes","assets":[{"name":"Cafe.Launcher_v1.0.0-beta.8_setup.exe","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0-beta.8/Cafe.Launcher_v1.0.0-beta.8_setup.exe","size":54170696,"state":"uploaded"}]}]""";

    [Fact]
    public async Task CheckForUpdateAsync_WhenNewerReleaseExists_ReturnsAllReleaseFilesInApiOrder()
    {
        var transport = CreateReleasesTransport(ReleasesJson(Release("1.2.0", notes: "## Highlights\n\n- Faster updates", files:
        [
            ReleaseFileJson("Cafe.Launcher_v1.2.0.zip", "v1.2.0", 5000000),
            ReleaseFileJson("Cafe.Launcher_Setup_v1.2.0.exe", "v1.2.0", 6000000)
        ])));
        var result = await CreateService(transport, "1.1.1").CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("## Highlights\n\n- Faster updates", result.ReleaseNotes);
        Assert.Collection(result.Files,
            f => AssertFile(f, "Cafe.Launcher_v1.2.0.zip", ReleaseDownloadBase + "v1.2.0/Cafe.Launcher_v1.2.0.zip", 5000000),
            f => AssertFile(f, "Cafe.Launcher_Setup_v1.2.0.exe", ReleaseDownloadBase + "v1.2.0/Cafe.Launcher_Setup_v1.2.0.exe", 6000000));
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
    }

    [Fact]
    public async Task CheckForUpdateAsync_KeepsOnlyMirrorUrlsUnderTheConfiguredBaseAndVersion()
    {
        const string pkg = "Cafe.Launcher_v1.2.0_setup.exe";
        var transport = CreateReleasesTransport(ReleasesJson(Release("1.2.0", files:
        [
            ReleaseFileJson(pkg, "v1.2.0", mirrorUrl: $"https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/{pkg}"),
            ReleaseFileJson(pkg, "v1.2.0", mirrorUrl: $"https://evil.example/v1/downloads/v1.2.0/{pkg}"),
            ReleaseFileJson(pkg, "v1.2.0", mirrorUrl: $"https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.1.9/{pkg}")
        ])));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.Equal("https://download.cafe-launcher.saibamidori.com/v1/downloads/v1.2.0/" + pkg, result.Files[0].MirrorUrl);
        Assert.Null(result.Files[1].MirrorUrl);
        Assert.Null(result.Files[2].MirrorUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReleaseMatchesCurrentVersion_ReturnsNoUpdate()
    {
        var v = BuildInfo.LauncherVersion;
        var transport = CreateReleasesTransport(ReleasesJson(Release(v, files: [ReleaseFileJson("Cafe.Launcher.zip", $"v{v}")])));
        var result = await new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity)
            .CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(v, result.LatestVersion);
        Assert.Single(result.Files);
    }

    [Theory]
    [InlineData("notfound", UpdateChannels.Stable, true, nameof(HttpRequestException))]
    [InlineData("rejected", UpdateChannels.Beta, true, nameof(InvalidOperationException))]
    [InlineData("timeout", UpdateChannels.Beta, false, nameof(TaskCanceledException))]
    public async Task CheckForUpdateAsync_WhenBothEndpointsFailWithoutDiagnostics_ReturnsFailure(
        string failureKind, string channel, bool useBuildIdentity, string expectedExceptionName)
    {
        var transport = new StubRemoteHttpTransport(_ => CreateFailure(failureKind));
        var service = useBuildIdentity
            ? new LauncherUpdateService(LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity)
            : CreateService(transport);

        var result = await service.CheckForUpdateAsync(channel);
        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal(expectedExceptionName, result.FailureException?.GetType().Name);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Theory]
    [InlineData("http"), InlineData("json"), InlineData("timeout"), InlineData("rejected")]
    public async Task CheckForUpdateAsync_WhenProxyFailsRecoverably_FallsBackToGitHubReleases(string failureKind)
    {
        var transport = CreateReleasesTransport(gitHubReleasesJson: GitHubReleasesJson, proxyFailure: CreateFailure(failureKind));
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
            uri == ProxyReleasesUri ? ReleasesJson(Release("1.0.0-beta.8"))
            : uri == ProxyReleaseNotesUri("1.0.0-beta.8") ? """{"releaseNotes":"## Highlights\n\n- Faster updates"}"""
            : throw new InvalidOperationException($"Unexpected URI: {uri}"));
        var service = CreateService(transport, "1.0.0-beta.7");

        var result = await service.CheckForUpdateAsync(UpdateChannels.Beta);
        Assert.True(result.IsUpdateAvailable);
        Assert.Empty(result.ReleaseNotes);
        Assert.Single(transport.RequestedUris);

        var notes = await service.LoadReleaseNotesAsync(result.LatestVersion);
        Assert.Equal("## Highlights\n\n- Faster updates", notes);
        Assert.Equal([ProxyReleasesUri, ProxyReleaseNotesUri("1.0.0-beta.8")], transport.RequestedUris);
    }

    [Theory]
    [InlineData("""{"releaseNotes":"## Highlights"}""", null, "## Highlights", 1)]
    [InlineData("notfound", """{"body":"## GitHub notes"}""", "## GitHub notes", 2)]
    [InlineData("""{"releaseNotes":""}""", null, "", 1)]
    [InlineData("http", "http", "", 2)]
    [InlineData("null", null, "", 1)]
    [InlineData("http", "null", "", 2)]
    public async Task LoadReleaseNotesAsync_ResolvesFromProxyOrFallsBackToGitHub(
        string proxyOutcome, string? gitHubOutcome, string expectedNotes, int expectedRequests)
    {
        var transport = new StubRemoteHttpTransport(uri =>
            uri == ProxyReleaseNotesUri("1.2.0") ? ResolveNotesOutcome(proxyOutcome)
            : uri == GitHubReleaseNotesUri("1.2.0") && gitHubOutcome is not null ? ResolveNotesOutcome(gitHubOutcome)
            : throw new InvalidOperationException($"Unexpected URI: {uri}"));

        Assert.Equal(expectedNotes, await CreateService(transport).LoadReleaseNotesAsync("1.2.0"));
        Assert.Equal(expectedRequests, transport.RequestedUris.Count);
        Assert.Equal(ProxyReleaseNotesUri("1.2.0"), transport.RequestedUris[0]);
        if (expectedRequests == 2)
        {
            Assert.Equal(GitHubReleaseNotesUri("1.2.0"), transport.RequestedUris[1]);
        }
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task LoadReleaseNotesAsync_WhenCallerCancels_PropagatesCancellation(bool cancelOnFallback)
    {
        using var cts = new CancellationTokenSource();
        if (!cancelOnFallback)
        {
            cts.Cancel();
        }
        var transport = new StubRemoteHttpTransport(uri =>
        {
            if (cancelOnFallback && uri == ProxyReleaseNotesUri("1.2.0"))
            {
                return new HttpRequestException("proxy down");
            }
            cts.Cancel();
            return new OperationCanceledException(cts.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(transport).LoadReleaseNotesAsync("1.2.0", cts.Token));
        Assert.Equal(cancelOnFallback ? 2 : 1, transport.RequestedUris.Count);
    }

    [Fact]
    public async Task LoadReleaseNotesAsync_WhenBothEndpointsFailWithDiagnostics_LogsMessageAndReturnsEmpty()
    {
        var diagnostics = new RecordingDiagnostics();
        var transport = new StubRemoteHttpTransport(_ => new HttpRequestException("both down"));

        Assert.Empty(await CreateService(transport, diagnostics: diagnostics).LoadReleaseNotesAsync("1.2.0"));
        Assert.Contains(diagnostics.Messages, m => m.Contains("Release notes could not be loaded:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(SocketError.NoData, false), InlineData(SocketError.HostNotFound, false)]
    [InlineData(SocketError.NoData, true), InlineData(SocketError.HostNotFound, true)]
    public async Task CheckForUpdateAsync_WhenDnsFails_FallsBackOrReturnsFailure(SocketError socketError, bool failBothEndpoints)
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
        var transport = new RemoteHttpTransport((_, _, _) => Task.FromResult(new HttpClientLease(client)), validator, ProxyModes.Direct);

        var result = await CreateService(transport, "1.0.0-beta.7").CheckForUpdateAsync(UpdateChannels.Beta);
        Assert.Equal([ProxyReleasesUri.IdnHost, GitHubReleasesUri.IdnHost], resolvedHosts);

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

    public static TheoryData<string> InvalidMetadataPayloads => new()
    {
        """[{"files":[]}]""",
        """[{"version":"latest","files":[{"name":"Cafe.Launcher.zip","url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/Cafe.Launcher.zip","size":100}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":100}]}]""",
        """[{"version":"1.2.0","files":[]}]""",
        """[{"version":"1.2.0","files":[{"name":"","url":"https://example.com/update.zip","size":100}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"","size":100}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"file:///tmp/update.zip","size":100}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"mailto:updates@example.com","size":100}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":0}]}]""",
        """[{"version":"1.2.0","files":[{"name":"update.zip","url":"https://example.com/update.zip","size":-1}]}]""",
        """[{"version":"1.2.0","files":[{"name":"valid.zip","url":"https://example.com/valid.zip","size":100},{"name":"","url":"https://example.com/invalid.zip","size":100}]}]"""
    };

    [Theory]
    [MemberData(nameof(InvalidMetadataPayloads))]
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
        var result = await CreateService(CreateReleasesTransport("""[{"version":"1.2.0","files":[]}]"""), diagnostics: diagnostics)
            .CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.Equal("files must contain at least one entry", result.FailureMessage);
        Assert.Contains(diagnostics.Messages, m =>
            m.Contains("LauncherUpdate", StringComparison.Ordinal) && m.Contains("invalid release file data", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(UpdateChannels.Beta, "1.0.0-beta.1", "1.1.0-beta.2", "1.0.0", true, "1.1.0-beta.2")]
    [InlineData(UpdateChannels.Stable, "1.0.0", "2.0.0-beta.1", "1.5.0", true, "1.5.0")]
    [InlineData(UpdateChannels.Stable, "1.0.0", "1.5.0-beta.1", null, false, null)]
    [InlineData(UpdateChannels.Stable, "1.0.0-beta.10", "1.0.0", null, true, "1.0.0")]
    [InlineData(UpdateChannels.Stable, "1.0.0", "1.2.0+build-1", null, true, "1.2.0+build-1")]
    [InlineData(UpdateChannels.Stable, "1.9.0", "2.0.0-beta.1", "2.0.0-nexon", true, "2.0.0-nexon")]
    [InlineData(UpdateChannels.Stable, "2.0.0-beta.1", "2.0.0-rc.1", "2.0.0-nexon", true, "2.0.0-nexon")]
    [InlineData(UpdateChannels.Beta, "2.0.0-nexon", "2.1.0-rc.1", "2.1.0-beta.1", true, "2.1.0-rc.1")]
    [InlineData(UpdateChannels.Stable, "2.0.0-nexon", "2.0.0-beta.1", "2.0.0-rc.1", false, null)]
    public async Task CheckForUpdateAsync_FiltersReleasesByChannel(
        string channel, string currentVersion, string firstVersion, string? secondVersion, bool expectedAvailable, string? expectedLatest)
    {
        string[] entries = secondVersion is null ? [Release(firstVersion)] : [Release(firstVersion), Release(secondVersion)];
        var result = await CreateService(CreateReleasesTransport(ReleasesJson(entries)), currentVersion).CheckForUpdateAsync(channel);

        Assert.True(result.IsSuccessful);
        Assert.Equal(expectedAvailable, result.IsUpdateAvailable);
        if (expectedLatest is not null)
        {
            Assert.Equal(expectedLatest, result.LatestVersion);
            Assert.Single(result.Files);
        }
    }

    public static TheoryData<string, string, bool> SemverCases => new()
    {
        { "1.2.0", "1.2.0-beta.1", true }, { "1.2.0", "1.2.0", false }, { "1.1.9", "1.2.0-beta.1", false },
        { "1.2.0-beta.2", "1.2.0-beta.1", true }, { "1.2.0-beta.1", "1.2.0-beta.1", false }, { "1.2.0-beta.1", "1.2.0", false },
        { "1.2.0-beta.1", "1.2.0-alpha.1", true }, { "1.2.0-1", "1.2.0-alpha", false }, { "1.2.0-beta.1.fix", "1.2.0-beta.1", true },
        { "1.0.0-beta.11", "1.0.0-beta.2", true }, { "not-a-version", "1.0.0", false }, { "1.0.0", "not-a-version", false },
        { "2.0.0-nexon", "2.0.0-beta.1", true }, { "2.0.0", "2.0.0-nexon", true }, { "2.0.0-nexon", "2.0.0", false }
    };

    [Theory]
    [MemberData(nameof(SemverCases))]
    public void IsNewerVersion_FollowsSemverPrecedence(string latest, string current, bool expected) =>
        Assert.Equal(expected, LauncherUpdateService.IsNewerVersion(latest, current));

    public static TheoryData<string, string, string> MismatchedTrustChainCases => new()
    {
        { "1.2.0", "v1.1.0", "Cafe.Launcher_v1.1.0_win-x64.zip" }, { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_win-x64.zip" },
        { "1.2.0-beta.1", "v1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.11_win-x64.zip" }, { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip" },
        { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.AppImage" }, { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.deb" },
        { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.rpm" }, { "1.2.0", "v1.2.0", "Cafe.Launcher_v1.1.0_linux-x64.pkg.tar.zst" }
    };

    [Theory]
    [MemberData(nameof(MismatchedTrustChainCases))]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsMismatched_ReturnsFailure(
        string declaredVersion, string downloadTag, string packageName)
    {
        var result = await CreateService(CreateReleasesTransport(ReleaseWithChecksums(declaredVersion, packageName, downloadTag)))
            .CheckForUpdateAsync(UpdateChannels.Beta);
        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
    }

    public static TheoryData<string, string> BoundTrustChainCases => new()
    {
        { "1.2.0", "Cafe.Launcher_v1.2.0_setup.exe" }, { "1.2.0-beta.1", "Cafe.Launcher_v1.2.0-beta.1_win-x64.zip" },
        { "1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.AppImage" }, { "1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.deb" },
        { "1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.rpm" }, { "1.2.0", "Cafe.Launcher_v1.2.0_linux-x64.pkg.tar.zst" },
        { "1.4.0", "Cafe.Launcher_v1.4.0_win-x64.zip" }, { "1.4.0", "Cafe.Launcher_v1.4.0_setup.exe" }
    };

    [Theory]
    [MemberData(nameof(BoundTrustChainCases))]
    public async Task CheckForUpdateAsync_WhenPackageTrustChainIsBound_Succeeds(string version, string packageName)
    {
        var result = await CreateService(CreateReleasesTransport(ReleaseWithChecksums(version, packageName, $"v{version}")))
            .CheckForUpdateAsync(UpdateChannels.Beta);
        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(version, result.LatestVersion);
        Assert.Equal(packageName, result.Files[0].Name);
    }

    [Theory]
    [InlineData("v1.2.0_..\\..\\x_setup.exe"), InlineData("v1.2.0_..\\x_win-x64.zip"), InlineData("v1.2.0_/tmp/x_setup.exe")]
    [InlineData("v1.2.0_a\\b/c_setup.exe"), InlineData("C:\\temp\\v1.2.0_x_setup.exe"), InlineData("/tmp/v1.2.0_x_win-x64.zip")]
    public async Task CheckForUpdateAsync_WhenPackageNameIsNotASingleFileName_ReturnsFailure(string packageName)
    {
        var payload = ReleaseWithChecksums("1.2.0", packageName, "v1.2.0", urlFileName: "Cafe.Launcher_v1.2.0_setup.exe");
        var result = await CreateService(CreateReleasesTransport(payload)).CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.False(result.IsUpdateAvailable);
        Assert.Equal("files[0].name must be a single file name", result.FailureMessage);
    }

    [Theory]
    [InlineData("null"), InlineData("[]")]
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
        var result = await new LauncherUpdateService(LauncherProfiles.Cafe, transport, new RecordingDiagnostics(), buildIdentity: null)
            .CheckForUpdateAsync(UpdateChannels.Beta);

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
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var transport = new StubRemoteHttpTransport(_ => new OperationCanceledException(cts.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(transport).CheckForUpdateAsync(UpdateChannels.Beta, cts.Token));
        Assert.Equal(ProxyReleasesUri, Assert.Single(transport.RequestedUris));
    }

    [Theory]
    [InlineData("http", "Launcher update check failed — HTTP request error")]
    [InlineData("json", "Launcher update check failed — JSON deserialization error")]
    [InlineData("timeout", "Launcher update check failed — request timeout")]
    [InlineData("rejected", "Launcher update check failed — request URL was rejected")]
    public async Task CheckForUpdateAsync_WhenBothEndpointsFailWithDiagnostics_LogsErrorAndReturnsFailure(
        string failureKind, string expectedDiagnosticsMessage)
    {
        var transport = new StubRemoteHttpTransport(_ => CreateFailure(failureKind));
        var diagnostics = new RecordingDiagnostics();
        var result = await new LauncherUpdateService(LauncherProfiles.Cafe, transport, diagnostics, buildIdentity: BuildInfo.Identity)
            .CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        Assert.NotNull(result.FailureException);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Contains(diagnostics.Errors, e => e.Title == "LauncherUpdate" && e.Message == expectedDiagnosticsMessage);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenGitHubFallbackHasPlainTagDraftAndPendingAsset_FiltersAndNormalizes()
    {
        const string payload = """
            [{"tag_name":"v2.0.0","draft":true,"published_at":"2026-07-20T00:00:00Z","body":"draft notes","assets":[]},
             {"tag_name":"1.2.0","draft":false,"published_at":"2026-07-19T00:00:00Z","body":"plain tag notes","assets":[
               {"name":"Cafe.Launcher_v1.2.0_win-x64.zip","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/Cafe.Launcher_v1.2.0_win-x64.zip","size":100,"state":"uploaded"},
               {"name":"partial.zip","browser_download_url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.0/partial.zip","size":50,"state":"starter"}]}]
            """;
        var transport = CreateReleasesTransport(gitHubReleasesJson: payload, proxyFailure: new HttpRequestException("proxy down"));
        var result = await CreateService(transport).CheckForUpdateAsync(UpdateChannels.Stable);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("plain tag notes", result.ReleaseNotes);
        Assert.Equal("Cafe.Launcher_v1.2.0_win-x64.zip", Assert.Single(result.Files).Name);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenProxyBodyThrowsHttpProtocolException_FallsBackToGitHubInsteadOfCrashing()
    {
        var requestedUris = new List<Uri>();
        using var handler = new DelegateHandler(request =>
        {
            requestedUris.Add(request.RequestUri!);
            if (request.RequestUri == ProxyReleasesUri)
            {
                var protocolError = new HttpProtocolException(
                    1,
                    "net_ping_request_timed_out, PROTOCOL_ERROR, 1 (HttpProtocolError)",
                    innerException: null);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(ScriptedReadStream.ThrowingAfter("[{"u8.ToArray(), deliveredBytes: 1, protocolError))
                };
            }

            Assert.Equal(GitHubReleasesUri, request.RequestUri);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(GitHubReleasesJson)
            };
        });
        using var client = new HttpClient(handler, disposeHandler: false);
        var transport = new RemoteHttpTransport(
            (_, _, _) => Task.FromResult(new HttpClientLease(client)),
            RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Direct);

        var result = await CreateService(transport, "1.0.0-beta.7").CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.True(result.IsSuccessful);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("1.0.0-beta.8", result.LatestVersion);
        Assert.Equal([ProxyReleasesUri, GitHubReleasesUri], requestedUris);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenBothEndpointsBodyThrowHttpProtocolException_ReturnsFailureInsteadOfCrashing()
    {
        var protocolError = new HttpProtocolException(
            1,
            "net_ping_request_timed_out, PROTOCOL_ERROR, 1 (HttpProtocolError)",
            innerException: null);
        using var handler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(ScriptedReadStream.ThrowingAfter("[{"u8.ToArray(), deliveredBytes: 1, protocolError))
        });
        using var client = new HttpClient(handler, disposeHandler: false);
        var transport = new RemoteHttpTransport(
            (_, _, _) => Task.FromResult(new HttpClientLease(client)),
            RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Direct);

        var result = await CreateService(transport, "1.0.0-beta.7").CheckForUpdateAsync(UpdateChannels.Beta);

        Assert.False(result.IsSuccessful);
        var httpError = Assert.IsType<HttpRequestException>(result.FailureException);
        Assert.Same(protocolError, httpError.InnerException);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private static void AssertFile(ReleaseFile file, string name, string url, long size)
    {
        Assert.Equal(name, file.Name);
        Assert.Equal(url, file.Url);
        Assert.Equal(size, file.Size);
    }

    private static LauncherUpdateService CreateService(
        IRemoteHttpTransport transport, string currentVersion = "1.0.0", ILauncherDiagnostics? diagnostics = null) =>
        new(LauncherProfiles.Cafe, transport, currentVersionOverride: currentVersion, diagnosticsOverride: diagnostics);

    private static Exception CreateFailure(string kind) => kind switch
    {
        "notfound" => new HttpRequestException("Not Found", null, HttpStatusCode.NotFound),
        "http" => new HttpRequestException("endpoint down"),
        "json" => new JsonException("invalid json"),
        "timeout" => new TaskCanceledException("request timed out"),
        "rejected" => new InvalidOperationException("Remote URL resolves to a blocked network address. Blocked: fdfe:dcba:9876::14a"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static object ResolveNotesOutcome(string spec) => spec is "notfound" or "http" ? CreateFailure(spec) : spec;

    private static string ReleasesJson(params string[] releases) => $"[{string.Join(",", releases)}]";

    private static string Release(string version, string? notes = null, string[]? files = null)
    {
        var fileItems = files ?? [ReleaseFileJson($"Cafe.Launcher_v{version}_win-x64.zip", $"v{version}")];
        var notesField = notes is null ? "" : $"\"releaseNotes\":{JsonSerializer.Serialize(notes)},";
        return $$"""{"version":{{JsonSerializer.Serialize(version)}},{{notesField}}"files":[{{string.Join(",", fileItems)}}],"releaseDate":"2026-06-15T00:00:00Z"}""";
    }

    private static string ReleaseFileJson(string name, string downloadTag, long size = 100, string? mirrorUrl = null, string? urlFileName = null)
    {
        var url = $"{ReleaseDownloadBase}{downloadTag}/{urlFileName ?? name}";
        var mirrorField = mirrorUrl is null ? "" : $",\"mirrorUrl\":{JsonSerializer.Serialize(mirrorUrl)}";
        return $$"""{"name":{{JsonSerializer.Serialize(name)}},"url":{{JsonSerializer.Serialize(url)}}{{mirrorField}},"size":{{size}}}""";
    }

    private static string ReleaseWithChecksums(string version, string packageName, string downloadTag, string? urlFileName = null) =>
        ReleasesJson(Release(version, files: [ReleaseFileJson(packageName, downloadTag, urlFileName: urlFileName), ReleaseFileJson("SHA256SUMS", downloadTag)]));

    private static StubRemoteHttpTransport CreateReleasesTransport(
        string proxyReleasesJson = "", string? gitHubReleasesJson = null, Exception? proxyFailure = null) =>
        new(uri => uri == ProxyReleasesUri ? (object?)proxyFailure ?? proxyReleasesJson
            : uri == GitHubReleasesUri ? gitHubReleasesJson ?? throw new InvalidOperationException($"Unexpected GitHub request: {uri}")
            : throw new InvalidOperationException($"Unexpected URI: {uri}"));

    private sealed class GitHubReleasesHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(GitHubReleasesUri, request.RequestUri);
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(GitHubReleasesJson) });
        }
    }
}
