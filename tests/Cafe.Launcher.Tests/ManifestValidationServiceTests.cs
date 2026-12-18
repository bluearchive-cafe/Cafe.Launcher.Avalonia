using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class ManifestValidationServiceTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task ValidateAsync_WhenCheckModeIsNone_SucceedsWithoutInstallationState()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            new LocalInstallationState(),
            LaunchCheckModes.None,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.Skipped, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenLocalFilesMatch_Succeeds()
    {
        var filePath = Path.Combine(tempDir, "data.bin");
        await File.WriteAllTextAsync(filePath, "1234");
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateLocalState(new ManifestFile { Path = "data.bin", Size = "4" }),
            LaunchCheckModes.LocalManifest,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(0, result.DamagedFileCount);
        Assert.False(result.HasDamagedFiles);
    }

    [Fact]
    public async Task ValidateAsync_WhenLocalFilesAreMissingOrWrongSize_ReturnsExactCounts()
    {
        await File.WriteAllTextAsync(Path.Combine(tempDir, "wrong.bin"), "1");
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateLocalState(
                new ManifestFile { Path = "missing.bin", Size = "4" },
                new ManifestFile { Path = "wrong.bin", Size = "4" }),
            LaunchCheckModes.LocalManifest,
            PatchUrlGroups.Official);

        Assert.False(result.Success);
        Assert.Equal(ManifestValidationStatus.FilesDamaged, result.Status);
        Assert.Equal(2, result.DamagedFileCount);
        Assert.Equal(1, result.MissingFileCount);
        Assert.Equal(1, result.SizeMismatchFileCount);
        Assert.True(result.HasDamagedFiles);
    }

    [Fact]
    public async Task ValidateAsync_WhenLocalInstallationIsNotInstalled_ReturnsFailure()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            new LocalInstallationState
            {
                Kind = LocalInstallationStateKind.NotInstalled,
                ManifestPath = Path.Combine(tempDir, "manifest.json")
            },
            LaunchCheckModes.LocalManifest,
            PatchUrlGroups.Official);

        Assert.False(result.Success);
        Assert.Equal(ManifestValidationStatus.LocalManifestMissing, result.Status);
        Assert.Equal(Path.Combine(tempDir, "manifest.json"), result.ManifestPath);
    }

    [Fact]
    public async Task ValidateAsync_WhenLocalManifestIsUnreadable_ReturnsFailure()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            new LocalInstallationState
            {
                Kind = LocalInstallationStateKind.Corrupted,
                ManifestPath = Path.Combine(tempDir, "manifest.json")
            },
            LaunchCheckModes.LocalManifest,
            PatchUrlGroups.Official);

        Assert.False(result.Success);
        Assert.Equal(ManifestValidationStatus.LocalManifestUnreadable, result.Status);
        Assert.Equal(Path.Combine(tempDir, "manifest.json"), result.ManifestPath);
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteMetadataIsMissing_ReturnsFailure()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport());
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official);

        Assert.False(result.Success);
        Assert.Equal(ManifestValidationStatus.LocalMetadataMissing, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteManifestMatches_Succeeds()
    {
        await File.WriteAllTextAsync(Path.Combine(tempDir, "remote.bin"), "1234");
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? """{"code":200,"data":{"url":"https://manifest.example.invalid/manifest.json"}}"""
                : "{\"source\":\"\",\"file\":[{\"path\":\"remote.bin\",\"size\":\"4\",\"hash\":\"0\"}]}"));
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteManifestUrlIsEmpty_AllowsLaunch()
    {
        // Fail open like the official launcher: an unobtainable remote manifest must not
        // block launch, otherwise it deadlocks against a repair that targets the latest.
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? """{"code":200,"data":{"url":""}}"""
                : "{}"));
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.RemoteUnavailable, result.Status);
        Assert.False(result.HasDamagedFiles);
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteRequestFails_AllowsLaunch()
    {
        // Network failure (or a de-listed local-basis build) must fail open, not block launch.
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(
            _ => new HttpRequestException("network failure")));
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.RemoteUnavailable, result.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenCallerCancelsRemoteFetch_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(
            _ => new TaskCanceledException("cancelled", null, cts.Token)));
        var service = CreateService(apiClient);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official,
            cts.Token));
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteSizeIsMissing_AllowsLaunchWithoutClaimingDamage()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? """{"code":200,"data":{"url":"https://manifest.example.invalid/manifest.json"}}"""
                : """{"file":[{"path":"remote.bin","hash":"0"}]}"""));

        var result = await CreateService(apiClient).ValidateAsync(
            tempDir, CreateRemoteLocalState(), LaunchCheckModes.RemoteManifest, PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.RemoteUnavailable, result.Status);
        Assert.False(result.HasDamagedFiles);
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteManifestContainsEscapingPath_ThrowsInvalidOperationException()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? """{"code":200,"data":{"url":"https://manifest.example.invalid/manifest.json"}}"""
                : "{\"source\":\"\",\"file\":[{\"path\":\"../escape.bin\",\"size\":\"4\",\"hash\":\"0\"}]}"));
        var service = CreateService(apiClient);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official));
    }

    [Fact]
    public async Task ValidateAsync_WhenRemoteReturnsInvalidJson_AllowsLaunch()
    {
        var apiClient = CreateApiClient(new StubRemoteHttpTransport(
            _ => new System.Text.Json.JsonException("unexpected html error page")));
        var service = CreateService(apiClient);

        var result = await service.ValidateAsync(
            tempDir,
            CreateRemoteLocalState(),
            LaunchCheckModes.RemoteManifest,
            PatchUrlGroups.Official);

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.RemoteUnavailable, result.Status);
    }

    private static LocalInstallationState CreateLocalState(params ManifestFile[] files) =>
        new()
        {
            Kind = LocalInstallationStateKind.Valid,
            Manifest = new LocalManifest { Files = files.ToList() }
        };

    private static LocalInstallationState CreateRemoteLocalState() =>
        new()
        {
            Kind = LocalInstallationStateKind.Valid,
            Manifest = new LocalManifest
            {
                Version = "1.0.0",
                Basis = "manifest.json"
            }
        };

    private static LauncherApiClient CreateApiClient(IRemoteHttpTransport transport) =>
        new(LauncherProfiles.BlueArchiveJapan, transport, new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan), new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

    private static ManifestValidationService CreateService(LauncherApiClient apiClient) =>
        new(new RemoteManifestService(apiClient));

    public void Dispose()
    {
        tempDir.Dispose();
    }
}
