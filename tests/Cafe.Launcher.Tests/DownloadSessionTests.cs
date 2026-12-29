using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Services.GameRuntime;
using Cafe.Launcher.Testing;
using Xunit;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class DownloadSessionTests
{
    [Fact]
    public void EnsureGamePath_WhenFolderNameMatches_Passes()
    {
        var path = Path.Combine(Path.GetTempPath(), LauncherProfiles.BlueArchiveJapan.GameFolderName);

        GamePathValidator.EnsureGameDirectoryName(path, LauncherProfiles.BlueArchiveJapan.GameFolderName);
    }

    [Fact]
    public void EnsureGamePath_WhenFolderNameDiffers_Throws()
    {
        var path = Path.Combine(Path.GetTempPath(), "NotTheGameFolder");

        Assert.Throws<InvalidOperationException>(() => GamePathValidator.EnsureGameDirectoryName(path, LauncherProfiles.BlueArchiveJapan.GameFolderName));
    }

    [Fact]
    public void Failed_MapsMessageErrorCodeAndCounts()
    {
        var result = GameOperationOutcomes.Failed("failed", GameOperationErrorCode.Network, affectedFileCount: 3, failedFileCount: 2);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Message);
        Assert.Equal(GameOperationErrorCode.Network, result.ErrorCode);
        Assert.Equal(3, result.AffectedFileCount);
        Assert.Equal(2, result.FailedFileCount);
    }

    [Fact]
    public void CreateProgress_ForDownload_EnablesStopAndDisablesPause()
    {
        var progress = GameOperationProgressFactory.CreateProgress(GameOperationKind.Download, GameOperationStage.UpdateCheck, 25);

        Assert.Equal(GameOperationKind.Download, progress.OperationKind);
        Assert.Equal(GameOperationStage.UpdateCheck, progress.Stage);
        Assert.Equal(25, progress.Progress);
        Assert.True(progress.IsRunning);
        Assert.True(progress.CanStop);
        Assert.False(progress.CanPause);
    }

    [Fact]
    public void Pause_ThenResume_TogglesPausedState()
    {
        using var dir = TestDirectory.Create();
        using var session = CreateSession(dir.DataRoot);

        Assert.False(session.IsPaused);
        session.Pause();
        Assert.True(session.IsPaused);
        session.Resume();
        Assert.False(session.IsPaused);
    }

    [Fact]
    public void Stop_CancelsSessionToken()
    {
        using var dir = TestDirectory.Create();
        using var session = CreateSession(dir.DataRoot);

        Assert.False(session.CancellationTokenSource.IsCancellationRequested);
        session.Stop(DownloadStopReason.ApplicationExit);
        Assert.True(session.CancellationTokenSource.IsCancellationRequested);
    }

    [Fact]
    public void Stop_AfterDispose_DoesNotThrowObjectDisposedException()
    {
        using var dir = TestDirectory.Create();
        var session = CreateSession(dir.DataRoot);
        session.Dispose();

        session.Stop(DownloadStopReason.ApplicationExit);
    }

    [Fact]
    public void Dispose_IsIdempotentAndReleasesPauseGate()
    {
        using var dir = TestDirectory.Create();
        var session = CreateSession(dir.DataRoot);

        session.Pause();
        Assert.True(session.IsPaused);

        session.Dispose();
        session.Dispose();

        Assert.False(session.IsPaused);
    }

    /// <summary>
    /// Builds a session over real lightweight services. Lifecycle tests never call
    /// RunAsync, so the network-backed collaborators are only constructed, not used.
    /// </summary>

    [Fact]
    public void LocalInstallationStateMatchesCommit_FullyMatchingState_ReturnsTrue()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();

        Assert.True(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_NotValidState_ReturnsFalse()
    {
        var (state, gameConfig, files) =
            CreateMatchingStateFixture(LocalInstallationStateKind.Corrupted);

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_VersionDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        gameConfig.GameLatestVersion = "1.73.0";

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_BasisDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        gameConfig.GameLatestFilePath = "basis-2";

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_ExeNameDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        gameConfig.GameStartExeName = "Other.exe";

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_LaunchParamsDiffer_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        gameConfig.GameStartParams = ["-op", "lite"];

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_FileCountDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        files.RemoveAt(files.Count - 1);

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_FileHashDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        state.Manifest!.Files[0].Hash = "999";

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    [Fact]
    public void LocalInstallationStateMatchesCommit_FileSizeDiffers_ReturnsFalse()
    {
        var (state, gameConfig, files) = CreateMatchingStateFixture();
        state.Manifest!.Files[0].Size = "11";

        Assert.False(DownloadSession.LocalInstallationStateMatchesCommit(LauncherProfiles.BlueArchiveJapan.Tag, state, gameConfig, files));
    }

    private static (LocalInstallationState State, GameConfigResponse GameConfig, List<ManifestFile> Files)
        CreateMatchingStateFixture(
            LocalInstallationStateKind kind = LocalInstallationStateKind.Valid)
    {
        // 提交侧与本地状态侧使用独立的列表实例，避免用例原地修改时互相污染。
        var files = new List<ManifestFile>
        {
            new() { Path = "bin/game.exe", Hash = "123", Size = "10" },
            new() { Path = "data/pak.zip", Hash = "456", Size = "20" },
        };
        var state = new LocalInstallationState
        {
            Kind = kind,
            GameConfig = new GameLauncherConfig
            {
                Tag = LauncherProfiles.BlueArchiveJapan.Tag,
                Name = "BlueArchiveOnline_JP",
                Params = ["-op", "full"],
                Version = "1.72.0",
            },
            Manifest = new LocalManifest
            {
                Name = LauncherProfiles.BlueArchiveJapan.Tag,
                Version = "1.72.0",
                Basis = "basis-1",
                Files =
                [
                    new() { Path = "bin/game.exe", Hash = "123", Size = "10" },
                    new() { Path = "data/pak.zip", Hash = "456", Size = "20" },
                ],
            },
        };
        var gameConfig = new GameConfigResponse
        {
            GameLatestVersion = "1.72.0",
            GameLatestFilePath = "basis-1",
            GameStartExeName = "BlueArchiveOnline_JP",
            GameStartParams = ["-op", "full"],
        };
        return (state, gameConfig, files);
    }

    [Fact]
    public async Task RunAsync_WhenSnapshotHasNoRemoteGameConfig_ResolvesAndCommitsSuccessfully()
    {
        using var root = TestDirectory.Create();
        var dataRoot = new LauncherDataRoot(root.Sub("data"));
        var gamePath = root.Sub("game");
        Directory.CreateDirectory(gamePath);

        var fileBytes = "payload-bytes"u8.ToArray();
        var crc = new Crc64Service();
        var hashProbePath = root.Sub("probe.bin");
        await File.WriteAllBytesAsync(hashProbePath, fileBytes);
        var hash = await crc.ComputeFileAsync(hashProbePath);

        var settingsService = new LauncherSettingsService(dataRoot);
        var settings = LauncherSettings.CreateDefaults();
        settings.GamePath = gamePath;
        await settingsService.SaveAsync(settings);

        var apiTransport = new StubRemoteHttpTransport(uri =>
        {
            if (uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal))
            {
                return """{"code":200,"data":{"url":"https://manifest.example.invalid/manifest.json"}}""";
            }
            if (uri.AbsolutePath.Contains("/api/launcher/game/config", StringComparison.Ordinal))
            {
                return """{"code":200,"data":{"game_latest_version":"1.72.0","game_latest_file_path":"basis-1","game_start_exe_name":"BlueArchiveOnline_JP","game_start_params":[]}}""";
            }
            if (uri.AbsolutePath.Contains("/api/launcher/advanced/game/download/cdn", StringComparison.Ordinal))
            {
                return """{"code":200,"data":{"primary_cdn":"https://cdn.example.invalid","back_up_cdn":"https://backup.example.invalid"}}""";
            }
            if (uri.Host.Equals("manifest.example.invalid", StringComparison.OrdinalIgnoreCase))
            {
                return $"{{\"source\":\"files\",\"file\":[{{\"path\":\"bin/game.exe\",\"size\":\"{fileBytes.Length}\",\"hash\":\"{hash}\"}}]}}";
            }
            throw new InvalidOperationException($"Unexpected URI: {uri}");
        });

        var diagnostics = new RecordingDiagnostics();
        var apiClient = new LauncherApiClient(
            LauncherProfiles.BlueArchiveJapan,
            apiTransport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));
        var fileDownloadService = new StubFileDownloadService(async (request, _, ct) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.TargetTempPath)!);
            await File.WriteAllBytesAsync(request.TargetTempPath, fileBytes, ct);
        });
        var installStore = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan);
        var context = new DownloadSessionContext(
            new DownloadRemoteDependencies(
                LauncherProfiles.BlueArchiveJapan,
                apiClient,
                new RemoteManifestService(apiClient),
                fileDownloadService,
                new StubDownloadTransportSource()),
            new DownloadStorageDependencies(
                crc,
                installStore,
                settingsService,
                new DiskSpaceService(),
                new DownloadCheckpointStore(dataRoot)),
            new DownloadRuntimeDependencies(
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                TestGameProcessTracker.None(),
                diagnostics));

        // 模拟启动时远端拉取失败：snapshot.Remote.GameConfig 为 null。
        var coldSnapshot = new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.NotInstalled,
            Remote = new LauncherRemoteState { GameConfig = null }
        };
        var session = new DownloadSession(
            context,
            coldSnapshot,
            DownloadOperationProfile.ForDownload(),
            _ => { },
            CancellationToken.None);

        var result = await session.RunAsync();

        var completed = Assert.IsType<GameDownloadResult.Completed>(result);
        Assert.Equal(1, completed.AffectedFileCount);
        var resolvedPath = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(settings.GamePath);
        var committed = await installStore.ReadAsync(resolvedPath);
        Assert.Equal(LocalInstallationStateKind.Valid, committed.Kind);
        Assert.Equal("1.72.0", committed.GameConfig?.Version);
    }

    private static DownloadSession CreateSession(LauncherDataRoot dataRoot)
    {
        var diagnostics = new LocalDiagnostics();
        var apiClient = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan, 
            new StubRemoteHttpTransport(),
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));
        var context = new DownloadSessionContext(
            new DownloadRemoteDependencies(
                LauncherProfiles.BlueArchiveJapan,
                apiClient,
                new RemoteManifestService(apiClient),
                new FileDownloadService(new Crc64Service(), diagnostics),
                new StubDownloadTransportSource()),
            new DownloadStorageDependencies(
                new Crc64Service(),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
                new LauncherSettingsService(dataRoot),
                new DiskSpaceService(),
                new DownloadCheckpointStore(dataRoot)),
            new DownloadRuntimeDependencies(
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                TestGameProcessTracker.None(),
                diagnostics));
        return new DownloadSession(
            context,
            new LauncherStatusSnapshot { Remote = new LauncherRemoteState() },
            DownloadOperationProfile.ForDownload(),
            _ => { },
            CancellationToken.None);
    }
}
