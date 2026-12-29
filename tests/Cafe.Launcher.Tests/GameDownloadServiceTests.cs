using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameDownloadServiceTests : IDisposable
{
    private static readonly CdnConfigResponse DefaultCdnConfig = new()
    {
        PrimaryCdn = "https://primary.example.invalid",
        BackUpCdn = "https://backup.example.invalid"
    };

    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose()
    {
        try { tempDir.Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string DefaultGamePath => Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
    private string DefaultStatePath => Path.Combine(tempDir, "download_state.json");

    private async Task<(string GamePath, LauncherSettingsService Settings)> SetupGameWorkspaceAsync(
        bool createDir = false,
        bool writeLocalFiles = false,
        string? speedLimit = null)
    {
        var gamePath = DefaultGamePath;
        if (createDir || writeLocalFiles) Directory.CreateDirectory(gamePath);
        if (writeLocalFiles) await WriteLocalGameFilesAsync(gamePath);
        var settingsService = new LauncherSettingsService(tempDir.DataRoot);
        var settings = new LauncherSettings { GamePath = gamePath };
        if (speedLimit is not null) settings.DownloadSpeedLimit = speedLimit;
        await settingsService.SaveAsync(settings);
        return (gamePath, settingsService);
    }

    private UnifiedLogger CreateVerboseLogger()
    {
        var logger = new UnifiedLogger(Path.Combine(tempDir, "logs"));
        logger.SetMinimumLevel(Serilog.Events.LogEventLevel.Verbose);
        return logger;
    }

    private async Task<string> ComputeHashAsync(byte[] bytes)
    {
        var hashPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}.bin");
        await File.WriteAllBytesAsync(hashPath, bytes);
        return await new Crc64Service().ComputeFileAsync(hashPath);
    }

    private async Task<DownloadOutcome> DownloadTempFileAsync(string targetPath, byte[] expectedBytes, StubDownloadTransport transport)
    {
        var expectedHash = await ComputeHashAsync(expectedBytes);
        var downloader = new FileDownloadService(new Crc64Service(), new LocalDiagnostics());
        return await downloader.DownloadAsync(
            new FileDownloadRequest(targetPath, DefaultCdnConfig, "source", expectedBytes.Length, expectedHash, "file.bin"),
            new FileDownloadOperationControl(transport, () => Task.CompletedTask, (_, _) => Task.CompletedTask, _ => Task.CompletedTask),
            CancellationToken.None);
    }

    private static LauncherApiClient CreateApiClient(IRemoteHttpTransport? transport = null) =>
        new(LauncherProfiles.BlueArchiveJapan,
            transport ?? new StubRemoteHttpTransport(),
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

    private static Task<LocalInstallationState> CommitVersionAsync(string gamePath, string version) =>
        new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).CommitAsync(
            gamePath,
            new LocalInstallationStateCommit(version, "manifest.json", "BlueArchive", [], []));

    private static HttpResponseMessage PartialResponse(byte[] slice, long from, long to, long total)
    {
        var content = new ByteArrayContent(slice);
        content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, total);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }

    [Fact]
    public async Task GetInstallDownloadSize_ReadsManifestWithoutStartingDownload()
    {
        using var service = CreateService(CreateManifestApiClient(
            new ManifestFile { Path = "a.bin", Size = "1024" },
            new ManifestFile { Path = "b.bin", Size = "2048" }));
        var size = await service.GetInstallDownloadSizeAsync(new LauncherStatusSnapshot
        {
            Remote = new LauncherRemoteState
            {
                GameConfig = new GameConfigResponse { GameLatestVersion = "1.0.0", GameLatestFilePath = "manifest.json" }
            }
        }, CancellationToken.None);
        Assert.Equal(3072, size);
        Assert.False(service.IsRunning);
    }

    [Fact]
    public void GetSafePath_WhenPathIsRelative_ReturnsPathInsideGameDirectory()
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "YostarGames", "BlueArchive_JP");
        Assert.Equal(Path.Combine(Path.GetFullPath(gamePath), "data", "file.bin"), GamePathValidator.GetSafePath(gamePath, "data/file.bin"));
    }

    [Theory]
    [InlineData("../outside.bin")]
    [InlineData("..\\outside.bin")]
    [InlineData("data/../../outside.bin")]
    public void GetSafePath_WhenPathEscapesGameDirectory_Throws(string relativePath) =>
        Assert.Throws<InvalidOperationException>(() =>
            GamePathValidator.GetSafePath(Path.Combine(Path.GetTempPath(), "YostarGames", "BlueArchive_JP"), relativePath));

    [Fact]
    public void Dispose_WhenCalledTwice_DoesNotThrow()
    {
        var service = CreateService(CreateApiClient());
        service.Dispose();
        service.Dispose();
    }

    [Fact]
    public void Dispose_AfterStop_DoesNotThrow()
    {
        var service = CreateService(CreateApiClient());
        service.Stop(DownloadStopReason.ApplicationExit);
        service.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_WhenSessionIsRunning_StopsWithoutDisposingBeforeRunFinally(bool stopBeforeDispose)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloader = new StubFileDownloadService(async (_, _, ct) =>
        {
            started.TrySetResult();
            await release.Task;
            ct.ThrowIfCancellationRequested();
        });
        var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", Encoding.UTF8.GetBytes("data"))), settings, DefaultStatePath, downloader);
        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var activeField = typeof(GameDownloadService).GetField("activeSession", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var session = Assert.IsType<DownloadSession>(activeField!.GetValue(service));
        var tokenSource = session.CancellationTokenSource;
        if (stopBeforeDispose)
        {
            service.Stop(DownloadStopReason.ApplicationExit);
        }

        service.Dispose();
        Assert.True(tokenSource.IsCancellationRequested);
        _ = tokenSource.Token;

        release.TrySetResult();
        await operation.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<ObjectDisposedException>(() => { _ = tokenSource.Token; });
    }

    [Fact]
    public async Task Stop_WhenNoOperationIsRunning_DoesNotLogDownloadStopped()
    {
        using var logger = CreateVerboseLogger();
        var diagnostics = new LocalDiagnostics(logger);
        using var service = CreateService(CreateApiClient(), new LauncherSettingsService(tempDir.DataRoot), DefaultStatePath, diagnostics: diagnostics);

        service.Stop(DownloadStopReason.ApplicationExit);
        service.Stop(DownloadStopReason.ApplicationExit);
        await diagnostics.DebugAsync("StopLogSentinel", "sentinel");
        logger.Dispose();
        var logText = await File.ReadAllTextAsync(logger.LogFilePath);

        Assert.Contains("sentinel", logText, StringComparison.Ordinal);
        Assert.DoesNotContain("Download stopped by user", logText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_WhenOperationIsRunning_LogsDownloadStopped()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("stopped-content");
        var apiClient = CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes));
        var (downloader, started, _, _) = CreateControlledDownloader(fileBytes);
        using var logger = CreateVerboseLogger();
        using var service = CreateService(apiClient, settings, DefaultStatePath, downloader, diagnostics: new LocalDiagnostics(logger));

        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        service.Stop(DownloadStopReason.UserRequested);
        await operation.WaitAsync(TimeSpan.FromSeconds(2));
        logger.Dispose();

        Assert.Contains("Download stopped by user", await File.ReadAllTextAsync(logger.LogFilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void RetryDomainOrder_ReturnsExpectedSequence() =>
        Assert.Equal([1, 1, 1, 1, 0, 0, 0, 1, 1, 1], FileDownloadService.RetryDomainOrder);

    [Fact]
    public void ResolveRetryDomain_WhenRetryTypeIsOne_UsesPrimaryCdn() =>
        Assert.Equal("https://primary.example.invalid", FileDownloadService.ResolveRetryDomain(DefaultCdnConfig, FileDownloadService.RetryDomainOrder[0]));

    [Fact]
    public void ResolveRetryDomain_WhenRetryTypeIsZero_UsesBackupCdn() =>
        Assert.Equal("https://backup.example.invalid", FileDownloadService.ResolveRetryDomain(DefaultCdnConfig, 0));

    [Fact]
    public void BuildDownloadUrl_WhenCafeGroupCdnConfigIsUsed_UsesCafePackageHost()
    {
        var cdn = new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe).RewriteCdnConfig(
            new CdnConfigResponse { PrimaryCdn = "https://launcher-pkg-ba-jp.yo-star.com", BackUpCdn = "https://launcher-pkg-ba-jp.yo-star.com" },
            PatchUrlGroups.Cafe);
        Assert.Equal(
            "https://launcher-pkg-ba-jp.bluearchive.cafe/source/root/data/file%20name.bin",
            FileDownloadService.BuildDownloadUrl(cdn.PrimaryCdn, "/source/root", "/data/file name.bin"));
    }

    [Fact]
    public void BuildDownloadUrl_WhenDomainIsBlank_Throws() =>
        Assert.Throws<InvalidOperationException>(() => FileDownloadService.BuildDownloadUrl(" ", "/source/root", "/data/file.bin"));

    [Fact]
    public void BuildDownloadUrl_WhenDomainContainsPathPrefix_PreservesPrefix() =>
        Assert.Equal(
            "https://cdn.example.invalid/v2/assets/source/root/data/file.bin",
            FileDownloadService.BuildDownloadUrl("https://cdn.example.invalid/v2/assets/", "/source/root", "/data/file.bin"));

    [Fact]
    public void BuildDownloadUrl_WhenDomainContainsExplicitPort_PreservesPort() =>
        Assert.Equal(
            "https://cdn.example.invalid:8443/source/file.bin",
            FileDownloadService.BuildDownloadUrl("https://cdn.example.invalid:8443", "/source", "/file.bin"));

    [Fact]
    public async Task DownloadFileAsync_WhenTemporaryFileAlreadyMatchesExpectedSize_SkipsHttpRequest()
    {
        var targetPath = Path.Combine(tempDir, "file.bin.tmp");
        var expectedBytes = Encoding.UTF8.GetBytes("complete-content");
        await File.WriteAllBytesAsync(targetPath, expectedBytes);
        var transport = new StubDownloadTransport();

        var outcome = await DownloadTempFileAsync(targetPath, expectedBytes, transport);

        Assert.Equal(DownloadOutcomeKind.AlreadyComplete, outcome.Kind);
        Assert.Empty(transport.RequestedUris);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadFileAsync_WhenTemporaryFileIsLargerThanExpected_DownloadsFreshCopyWithoutRangeHeader()
    {
        var targetPath = Path.Combine(tempDir, "file.bin.tmp");
        var expectedBytes = Encoding.UTF8.GetBytes("fresh-content");
        await File.WriteAllBytesAsync(targetPath, Encoding.UTF8.GetBytes("this-content-is-longer-than-expected"));
        var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expectedBytes) });

        await DownloadTempFileAsync(targetPath, expectedBytes, transport);

        Assert.All(transport.RangeStarts, Assert.Null);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadFileAsync_WhenDownloadedHashMismatches_TriesNextRetryDomain()
    {
        var gamePath = DefaultGamePath;
        Directory.CreateDirectory(gamePath);
        var expectedBytes = Encoding.UTF8.GetBytes("correct-content");
        var file = await CreateManifestFileAsync("data/file.bin", expectedBytes);
        var transport = new StubDownloadTransport((uri, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(uri.Host == "primary.example.invalid" ? Encoding.UTF8.GetBytes("wrong-content") : expectedBytes)
        });
        var reportedBytes = new CallbackRecorder<long>();

        await InvokeDownloadFileAsync(gamePath, DefaultCdnConfig, "/source", file, transport, reportedBytes.Add);

        Assert.Equal(
            ["primary.example.invalid", "primary.example.invalid", "primary.example.invalid", "primary.example.invalid", "backup.example.invalid"],
            transport.RequestedUris.Select(u => u.Host).ToArray());
        Assert.Contains(0, reportedBytes);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(Path.Combine(gamePath, "data", "file.bin.tmp")));
    }

    [Fact]
    public async Task DownloadFileAsync_WhenEveryHashMismatches_ThrowsAndRemovesTemporaryFile()
    {
        var gamePath = DefaultGamePath;
        Directory.CreateDirectory(gamePath);
        var file = await CreateManifestFileAsync("data/file.bin", Encoding.UTF8.GetBytes("correct-content"));
        var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("wrong-content"))
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => InvokeDownloadFileAsync(gamePath, DefaultCdnConfig, "/source", file, transport));

        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, transport.RequestedUris.Count);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin.tmp")));
    }

    [Fact]
    public async Task DownloadFileAsync_WhenRangeIsIgnored_ReplacesTemporaryFile()
    {
        var targetPath = Path.Combine(tempDir, "file.bin.tmp");
        var expectedBytes = Encoding.UTF8.GetBytes("complete-content");
        await File.WriteAllBytesAsync(targetPath, expectedBytes[..4]);
        var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expectedBytes) });

        await DownloadTempFileAsync(targetPath, expectedBytes, transport);

        Assert.Equal(4, transport.RangeStarts.Single());
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 1)]
    public async Task DownloadFileAsync_WhenContentRangeIsInvalid_RetriesWithoutCorruptingFile(long fromOffset, long extraTotalLength)
    {
        var targetPath = Path.Combine(tempDir, "file.bin.tmp");
        var expectedBytes = Encoding.UTF8.GetBytes("complete-content");
        await File.WriteAllBytesAsync(targetPath, expectedBytes[..4]);
        var requestCount = 0;
        var transport = new StubDownloadTransport((_, _) => ++requestCount == 1
            ? PartialResponse(expectedBytes[4..], fromOffset, expectedBytes.Length - 1, expectedBytes.Length + extraTotalLength)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expectedBytes) });

        await DownloadTempFileAsync(targetPath, expectedBytes, transport);

        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadFileAsync_WhenTransferFails_ResumesFromWrittenBytes()
    {
        var targetPath = Path.Combine(tempDir, "file.bin.tmp");
        var expectedBytes = Encoding.UTF8.GetBytes("complete-content");
        var requestCount = 0;
        var transport = new StubDownloadTransport((_, _) => ++requestCount == 1
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(ScriptedReadStream.ThrowingAfter(expectedBytes, deliveredBytes: 4, new IOException("Simulated interrupted transfer.")))
            }
            : PartialResponse(expectedBytes[4..], 4, expectedBytes.Length - 1, expectedBytes.Length));

        await DownloadTempFileAsync(targetPath, expectedBytes, transport);

        Assert.Null(transport.RangeStarts[0]);
        Assert.Equal(4, transport.RangeStarts[1]);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenNoFilesNeedChanges_ClearsDownloadState()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(writeLocalFiles: true);
        using var service = CreateService(CreateManifestApiClient(), settings, DefaultStatePath);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath), _ => { });

        Assert.True(result.Success);
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenTheGameStartsBeforeTheZeroDiffCommit_RefusesAndWritesNothing()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(createDir: true);
        Assert.Equal(LocalInstallationStateKind.Valid, (await CommitVersionAsync(gamePath, "0.9.0")).Kind);
        var manifestPath = Path.Combine(gamePath, "manifest.json");
        var manifestBefore = await File.ReadAllTextAsync(manifestPath);
        var probes = 0;
        using var service = CreateService(CreateManifestApiClient(), settings, DefaultStatePath,
            processTracker: new GameProcessTracker((_, _) => Task.FromResult<IReadOnlyList<string>>(++probes > 1 ? ["BlueArchive"] : [])));

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath), _ => { });

        Assert.False(result.Success);
        var blocked = Assert.IsType<GameDownloadResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
        Assert.Equal(2, probes);
        Assert.Equal(manifestBefore, await File.ReadAllTextAsync(manifestPath));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenAlreadyCurrentAndStateMatchesCommit_SucceedsWithoutRewritingState()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(createDir: true);
        Assert.Equal(LocalInstallationStateKind.Valid, (await CommitVersionAsync(gamePath, "1.0.0")).Kind);
        var manifestPath = Path.Combine(gamePath, "manifest.json");
        await File.WriteAllTextAsync(manifestPath, (await File.ReadAllTextAsync(manifestPath)).Insert(1, "\"sentinel\":\"keep\","));
        using var service = CreateService(CreateManifestApiClient(), settings, DefaultStatePath);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath), _ => { });

        Assert.True(result.Success);
        Assert.Contains("keep", await File.ReadAllTextAsync(manifestPath));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task InstallOrUpdateAsync_WhenCommitNeededButDirectoryNotWritable_FailsWithLocalizedAccessDenied()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "目录 ACL 写探测（DenyCreateFiles/RevokeDenyCreateFiles）只能在 Windows 上复现。");
        var (gamePath, settings) = await SetupGameWorkspaceAsync(createDir: true);
        File.WriteAllText(DefaultStatePath, "stale-checkpoint");
        Assert.Equal(LocalInstallationStateKind.Valid, (await CommitVersionAsync(gamePath, "0.9.0")).Kind);
        using var service = CreateService(CreateManifestApiClient(), settings, DefaultStatePath);

        SetDenyCreateFiles(gamePath, deny: true);
        try
        {
            var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath), _ => { });
            Assert.False(result.Success);
            Assert.Equal(gamePath, Assert.IsType<GameDownloadResult.AccessDenied>(result).GamePath);
            Assert.False(File.Exists(DefaultStatePath));
        }
        finally { SetDenyCreateFiles(gamePath, deny: false); }
    }

    [SupportedOSPlatform("windows")]
    private static void SetDenyCreateFiles(string directory, bool deny)
    {
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        if (deny) security.AddAccessRule(rule);
        else security.RemoveAccessRule(rule);
        info.SetAccessControl(security);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenFileIsRequired_InstallsFileAndCommitsInstallationState()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("installed-content");
        var manifestFile = await CreateManifestFileAsync("data/file.bin", fileBytes);
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath, CreateWritingFileDownloadService(fileBytes));
        var progress = new CallbackRecorder<GameOperationProgress>();
        var runningStates = new List<bool>();
        service.IsRunningChanged += () => runningStates.Add(service.IsRunning);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);
        var installationState = await new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).ReadAsync(gamePath);

        Assert.True(result.Success);
        Assert.Equal(1, Assert.IsType<GameDownloadResult.Completed>(result).AffectedFileCount);
        Assert.Equal(fileBytes, await File.ReadAllBytesAsync(Path.Combine(gamePath, "data", "file.bin")));
        Assert.Equal(LocalInstallationStateKind.Valid, installationState.Kind);
        Assert.Equal("1.0.0", installationState.Manifest?.Version);
        Assert.Contains(installationState.Manifest?.Files ?? [], f => f.Path == "data/file.bin" && f.Hash == manifestFile.Hash);
        Assert.Contains(progress, p => p.Stage == GameOperationStage.DownloadCompleted && p.Progress == 100);
        Assert.Equal([true, false], runningStates);
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenPaused_WaitsUntilResumeBeforeCompleting()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("pause-resume-content");
        var (downloader, started, allowPause, pauseStarted) = CreateControlledDownloader(fileBytes);
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath, downloader);

        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        service.Pause();
        allowPause.TrySetResult();
        await pauseStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(service.IsPaused);
        Assert.False(operation.IsCompleted);

        service.Resume();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(result.Success);
        Assert.False(service.IsPaused);
        Assert.Equal(fileBytes, await File.ReadAllBytesAsync(Path.Combine(gamePath, "data", "file.bin")));
    }

    [Theory]
    [InlineData(DownloadStopReason.UserRequested, false)]
    [InlineData(DownloadStopReason.ApplicationExit, true)]
    public async Task Stop_WhenOperationIsPaused_AppliesCheckpointChoiceMatchingStopReason(DownloadStopReason reason, bool expectedStateFileExists)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("stopped-content");
        var (downloader, started, allowPause, pauseStarted) = CreateControlledDownloader(fileBytes);
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath, downloader);
        var progress = new CallbackRecorder<GameOperationProgress>();
        var runningStates = new List<bool>();
        service.IsRunningChanged += () => runningStates.Add(service.IsRunning);

        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        service.Pause();
        allowPause.TrySetResult();
        await pauseStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        service.Stop(reason);
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(result.Success);
        Assert.Equal(new GameDownloadResult.Stopped(GameOperation.InstallOrUpdate), result);
        Assert.False(service.IsRunning);
        Assert.False(service.IsPaused);
        Assert.Equal([true, false], runningStates);
        Assert.Contains(progress, p => p.Stage == GameOperationStage.Stopped);
        Assert.Equal(expectedStateFileExists, File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task Stop_WhenCheckpointIsLocked_ReportsFailureAndDoesNotResumeAfterRestart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows sharing rules.");
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled);
        var fileBytes = Encoding.UTF8.GetBytes("stopped-content");
        var api = CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes));
        var (downloader, started, _, _) = CreateControlledDownloader(fileBytes);
        var diagnostics = new RecordingDiagnostics();
        using var service = CreateService(api, settings, DefaultStatePath, downloader, diagnostics: diagnostics);
        var operation = service.InstallOrUpdateAsync(snapshot, _ => { });
        await started.Task;

        using (File.Open(DefaultStatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            service.Stop(DownloadStopReason.UserRequested);
            service.Stop(DownloadStopReason.ApplicationExit);
            var result = await operation;
            Assert.IsType<GameDownloadResult.FileOperationFailed>(result);
            Assert.Contains(diagnostics.Warnings, message => message.Contains("resume marker", StringComparison.Ordinal));
        }

        using var next = CreateService(api, settings, DefaultStatePath, new StubFileDownloadService());
        Assert.Null(await next.ResumePersistedAsync(snapshot, _ => { }));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task Stop_WhenApplicationExitStopSurfacesAsNetworkException_KeepsCheckpoint()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("exit-content");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloader = new StubFileDownloadService(async (_, _, _) =>
        {
            started.TrySetResult();
            await release.Task;
            throw new HttpRequestException("connection dropped after exit");
        });
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath, downloader);

        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(File.Exists(DefaultStatePath));
        service.Stop(DownloadStopReason.ApplicationExit);
        release.TrySetResult();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(result.Success);
        Assert.True(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenManifestSizeIsMissing_RejectsBeforeTransfer()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var api = CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? """{"code":200,"data":{"url":"https://manifest.example.invalid/manifest.json"}}"""
                : """{"source":"s","file":[{"path":"missing-size.bin","hash":"0"}]}"""));
        var downloader = new StubFileDownloadService();
        using var service = CreateService(api, settings, DefaultStatePath, downloader);
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled);

        Assert.Null(await service.GetInstallDownloadSizeAsync(snapshot, CancellationToken.None));
        Assert.IsType<GameDownloadResult.NetworkFailed>(await service.InstallOrUpdateAsync(snapshot, _ => { }));
        Assert.Equal(0, downloader.InvocationCount);
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenDiskSpaceIsInsufficient_DoesNotStartDownloads()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var manifestFile = new ManifestFile { Path = "data/huge.bin", Size = long.MaxValue.ToString(CultureInfo.InvariantCulture), Hash = "0" };
        var downloader = new StubFileDownloadService();
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath, downloader);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });

        Assert.False(result.Success);
        Assert.Equal(1, Assert.IsType<GameDownloadResult.InsufficientDiskSpace>(result).AffectedFileCount);
        Assert.Equal(0, downloader.InvocationCount);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, 6, 4, 4, true)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, 6, 4, 4, true)]
    [InlineData(LauncherRuntimeState.Ready, 6, 4, 4, true)]
    [InlineData(LauncherRuntimeState.NotInstalled, 10, 0, 0, true)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, 10, 0, 0, true)]
    [InlineData(LauncherRuntimeState.Ready, 10, 0, 0, true)]
    [InlineData(LauncherRuntimeState.NotInstalled, 6, 3, 4, false)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, 6, 3, 4, false)]
    [InlineData(LauncherRuntimeState.Ready, 6, 3, 4, false)]
    [InlineData(LauncherRuntimeState.NotInstalled, 11, 9, 10, false)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, 11, 9, 10, false)]
    [InlineData(LauncherRuntimeState.Ready, 11, 9, 10, false)]
    public async Task Resume_WhenTempFilesExist_ChecksOnlyRemainingDiskSpace(
        LauncherRuntimeState runtimeState, int existingBytes, long availableBytes, long requiredBytes, bool expectedSuccess)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var dataPath = Path.Combine(gamePath, "data");
        Directory.CreateDirectory(dataPath);
        var content = new byte[10];
        var pendingFile = await CreateManifestFileAsync("data/pending.bin", content);
        var completeFile = await CreateManifestFileAsync("data/complete.bin", content);
        await File.WriteAllBytesAsync(Path.Combine(dataPath, "pending.bin.tmp"), new byte[existingBytes]);
        await File.WriteAllBytesAsync(Path.Combine(dataPath, "complete.bin.tmp"), content);
        await File.WriteAllBytesAsync(Path.Combine(dataPath, "unrelated.bin.tmp"), new byte[100]);

        var downloader = CreateWritingFileDownloadService(content, useRealExistingSize: true);
        using var service = CreateService(CreateManifestApiClient(pendingFile, completeFile), settings, DefaultStatePath, downloader,
            new DiskSpaceService { GetAvailableBytesOverride = _ => availableBytes });
        var snapshot = CreateSnapshot(gamePath, runtimeState);
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = runtimeState == LauncherRuntimeState.Ready
            ? await service.RepairAsync(snapshot, progress.Add)
            : await service.InstallOrUpdateAsync(snapshot, progress.Add);

        var diskCheck = Assert.Single(progress, p => p.Stage == GameOperationStage.DiskCheck);
        Assert.Equal(requiredBytes, diskCheck.RequiredDiskBytes);
        Assert.Equal(availableBytes, diskCheck.AvailableDiskBytes);
        Assert.Equal(expectedSuccess, result.Success);
        if (expectedSuccess)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(dataPath, "pending.bin")));
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(dataPath, "complete.bin")));
        }
        else
        {
            Assert.IsType<GameDownloadResult.InsufficientDiskSpace>(result);
            Assert.Equal(0, downloader.InvocationCount);
            Assert.Equal(existingBytes, new FileInfo(Path.Combine(dataPath, "pending.bin.tmp")).Length);
        }
    }

    [Theory]
    [InlineData(13L, false)]
    [InlineData(14L, true)]
    public async Task Resume_WhenFreshInstallHasDecompressionReserve_DeductsExistingBytesFromPeak(long availableBytes, bool expectedSuccess)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var dataPath = Path.Combine(gamePath, "data");
        Directory.CreateDirectory(dataPath);
        var content = new byte[10];
        var manifestFile = await CreateManifestFileAsync("data/file.bin", content);
        await File.WriteAllBytesAsync(Path.Combine(dataPath, "file.bin.tmp"), content[..6]);
        var downloader = CreateWritingFileDownloadService(content, useRealExistingSize: true);
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath, downloader,
            new DiskSpaceService { GetAvailableBytesOverride = _ => availableBytes });
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled, decompressionSize: "20B");
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(snapshot, progress.Add);

        Assert.Equal(14L, Assert.Single(progress, p => p.Stage == GameOperationStage.DiskCheck).RequiredDiskBytes);
        Assert.Equal(expectedSuccess, result.Success);
        Assert.Equal(expectedSuccess ? 1 : 0, downloader.InvocationCount);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenFreshInstallNeedsDecompressionSpace_BlocksBeforeDownload()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        Assert.True(FileSizeFormatter.TryParseHumanReadable("1.09GB", out var plannedDownloadBytes));
        Assert.True(FileSizeFormatter.TryParseHumanReadable("18.5GB", out var decompressionBytes));
        Assert.True(FileSizeFormatter.TryParseHumanReadable("7.15GB", out var availableBytes));
        var manifestFile = new ManifestFile { Path = "data/game.bin", Size = plannedDownloadBytes.ToString(CultureInfo.InvariantCulture), Hash = "0" };
        var downloader = new StubFileDownloadService();
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath, downloader,
            new DiskSpaceService { GetAvailableBytesOverride = _ => availableBytes });
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled, decompressionSize: "18.5GB"), progress.Add);

        Assert.False(result.Success);
        Assert.IsType<GameDownloadResult.InsufficientDiskSpace>(result);
        Assert.Equal(0, downloader.InvocationCount);
        Assert.Contains(progress, p => p.Stage == GameOperationStage.DiskCheck && p.RequiredDiskBytes == decompressionBytes && p.AvailableDiskBytes == availableBytes);
    }

    [Theory]
    [InlineData(null, "--")]
    [InlineData(9L, "9B")]
    public async Task InstallOrUpdateAsync_WhenDiskSpaceBlocks_LogsRequiredAndAvailable(long? availableBytes, string expectedAvailable)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var manifestFile = await CreateManifestFileAsync("data/file.bin", new byte[10]);
        using var logger = new UnifiedLogger(Path.Combine(tempDir, "logs"));
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath,
            new StubFileDownloadService(), new DiskSpaceService { GetAvailableBytesOverride = _ => availableBytes }, new LocalDiagnostics(logger));

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        logger.Dispose();
        var logText = await File.ReadAllTextAsync(logger.LogFilePath);

        Assert.False(result.Success);
        Assert.Contains($"required: {FileSizeFormatter.Format(10)}", logText, StringComparison.Ordinal);
        Assert.Contains($"available: {expectedAvailable}", logText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenUpdating_UsesPendingDownloadBytesOnly()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(writeLocalFiles: true);
        var fileBytes = new byte[10];
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/update.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes), new DiskSpaceService { GetAvailableBytesOverride = _ => 15 });
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.UpdateAvailable, decompressionSize: "20B"), progress.Add);

        Assert.True(result.Success);
        Assert.Contains(progress, p => p.Stage == GameOperationStage.DiskCheck && p.RequiredDiskBytes == 10 && p.AvailableDiskBytes == 15);
    }

    [Fact]
    public async Task RepairAsync_WhenPendingDownloadFitsButDecompressionDoesNot_UsesPendingDownloadBytesOnly()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(writeLocalFiles: true);
        var fileBytes = new byte[10];
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/repair.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes), new DiskSpaceService { GetAvailableBytesOverride = _ => 15 });
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.RepairAsync(CreateSnapshot(gamePath, LauncherRuntimeState.Ready, decompressionSize: "20B"), progress.Add);

        Assert.Equal(new GameDownloadResult.Completed(GameOperation.Repair, 1), result);
        Assert.Equal(fileBytes, await File.ReadAllBytesAsync(Path.Combine(gamePath, "data", "repair.bin")));
        Assert.Contains(progress, p => p.Stage == GameOperationStage.DiskCheck && p.RequiredDiskBytes == 10 && p.AvailableDiskBytes == 15);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenDiskSpaceIsInsufficient_ClearsDownloadState()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var manifestFile = new ManifestFile { Path = "data/huge.bin", Size = long.MaxValue.ToString(CultureInfo.InvariantCulture), Hash = "0" };
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });

        Assert.False(result.Success);
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(9L, false)]
    [InlineData(10L, true)]
    public async Task InstallOrUpdateAsync_ReadsAvailableDiskSpaceOnceAndReportsDiskCheck(long? availableBytes, bool expectedSuccess)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = new byte[10];
        var readCount = 0;
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes), new DiskSpaceService { GetAvailableBytesOverride = _ => { readCount++; return availableBytes; } });
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);

        Assert.Equal(expectedSuccess, result.Success);
        Assert.Equal(1, readCount);
        Assert.Contains(progress, p => p.Stage == GameOperationStage.DiskCheck && p.RequiredDiskBytes == 10 && p.AvailableDiskBytes == availableBytes);
        if (!expectedSuccess)
        {
            var disk = Assert.IsType<GameDownloadResult.InsufficientDiskSpace>(result);
            Assert.Equal(new DiskSpaceCheckResult(10, availableBytes), disk.Check);
        }
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenMoreThanTenFilesAreRequired_LimitsParallelDownloadsToTen()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("parallel-content");
        var hash = await ComputeHashAsync(fileBytes);
        var manifestFiles = Enumerable.Range(0, 12)
            .Select(i => new ManifestFile { Path = $"data/file-{i}.bin", Size = fileBytes.Length.ToString(CultureInfo.InvariantCulture), Hash = hash })
            .ToArray();

        int startedCount = 0, currentConcurrency = 0, maximumConcurrency = 0;
        var blockedReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloader = new StubFileDownloadService(async (request, control, ct) =>
        {
            var started = Interlocked.Increment(ref startedCount);
            var current = Interlocked.Increment(ref currentConcurrency);
            while (true)
            {
                var prev = Volatile.Read(ref maximumConcurrency);
                if (prev >= current || Interlocked.CompareExchange(ref maximumConcurrency, current, prev) == prev) break;
            }
            if (started == 10) blockedReached.TrySetResult();
            try
            {
                await release.Task.WaitAsync(ct);
                await control.WaitWhilePausedAsync();
                Directory.CreateDirectory(Path.GetDirectoryName(request.TargetTempPath)!);
                await File.WriteAllBytesAsync(request.TargetTempPath, fileBytes, ct);
                await control.ReportProgressAsync(fileBytes.Length, ct);
            }
            finally { Interlocked.Decrement(ref currentConcurrency); }
        });
        using var service = CreateService(CreateManifestApiClient(manifestFiles), settings, DefaultStatePath, downloader);

        var operation = service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        await blockedReached.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(10, Volatile.Read(ref startedCount));
        Assert.Equal(10, Volatile.Read(ref maximumConcurrency));

        release.TrySetResult();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(result.Success);
        Assert.Equal(12, Volatile.Read(ref startedCount));
        Assert.Equal(10, Volatile.Read(ref maximumConcurrency));
        Assert.All(manifestFiles, f => Assert.True(File.Exists(Path.Combine(gamePath, f.Path.Replace('/', Path.DirectorySeparatorChar)))));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenInstallVerificationFails_RedownloadsFailedFile()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var expectedBytes = Encoding.UTF8.GetBytes("verified-content");
        var attempt = 0;
        var downloader = new StubFileDownloadService(async (req, ctrl, ct) =>
        {
            var data = ++attempt == 1 ? Encoding.UTF8.GetBytes("invalid-content") : expectedBytes;
            Directory.CreateDirectory(Path.GetDirectoryName(req.TargetTempPath)!);
            await File.WriteAllBytesAsync(req.TargetTempPath, data, ct);
            await ctrl.ReportProgressAsync(data.Length, ct);
        });
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", expectedBytes)), settings, DefaultStatePath, downloader);

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });

        Assert.True(result.Success);
        Assert.Equal(2, downloader.InvocationCount);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(Path.Combine(gamePath, "data", "file.bin")));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenSpeedLimitIsOneMegabytePerSecond_ThrottlesReportedBytes()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(speedLimit: DownloadSpeedLimits.Speed1MBs);
        var fileBytes = new byte[1024 * 1024];
        Random.Shared.NextBytes(fileBytes);
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });
        watch.Stop();

        Assert.True(result.Success);
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(800), $"Expected throttled install to take at least 800 ms, actual: {watch.Elapsed}.");
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenChunksArriveInsideProgressInterval_ReportsEveryTransferredByte()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = new byte[1024];
        Random.Shared.NextBytes(fileBytes);
        var downloader = new StubFileDownloadService(async (req, ctrl, ct) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(req.TargetTempPath)!);
            await using var output = new FileStream(req.TargetTempPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            for (var offset = 0; offset < fileBytes.Length; offset += 128)
            {
                var bytes = Math.Min(128, fileBytes.Length - offset);
                await output.WriteAsync(fileBytes.AsMemory(offset, bytes), ct);
                await output.FlushAsync(ct);
                await ctrl.ReportProgressAsync(bytes, ct);
            }
        });
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath, downloader);
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);

        Assert.True(result.Success);
        var finalDownload = progress.Where(p => p.Stage == GameOperationStage.Downloading && p.Progress == 100).ToArray();
        Assert.NotEmpty(finalDownload);
        Assert.All(finalDownload, p => { Assert.Equal(fileBytes.Length, p.DownloadedSize); Assert.Equal(fileBytes.Length, p.TotalSize); });
        Assert.Contains(finalDownload, p => p.BytesPerSecond > 0);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenTemporaryFileExists_StartsProgressFromExistingBytes()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = new byte[1000];
        Random.Shared.NextBytes(fileBytes);
        var temporaryPath = Path.Combine(gamePath, "data", "file.bin.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(temporaryPath)!);
        await File.WriteAllBytesAsync(temporaryPath, fileBytes[..400]);

        var downloader = new StubFileDownloadService(async (req, ctrl, ct) =>
        {
            await ctrl.WaitWhilePausedAsync();
            var existingLength = new FileInfo(req.TargetTempPath).Length;
            await using var output = new FileStream(req.TargetTempPath, FileMode.Append, FileAccess.Write, FileShare.Read);
            var remaining = fileBytes.AsMemory((int)existingLength);
            await output.WriteAsync(remaining, ct);
            await output.FlushAsync(ct);
            await ctrl.ReportProgressAsync(remaining.Length, ct);
        })
        {
            ExistingSize = (path, expected) => expected > 0 && File.Exists(path) && new FileInfo(path).Length is var len && len <= expected ? len : 0
        };
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath, downloader);
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);

        Assert.True(result.Success);
        var downloadProgress = progress.Where(p => p.Stage == GameOperationStage.Downloading).ToArray();
        Assert.Equal(400, downloadProgress[0].DownloadedSize);
        Assert.Equal(1000, downloadProgress[^1].DownloadedSize);
        Assert.Equal(100, downloadProgress[^1].Progress);
    }

    [Fact]
    public void TryRecord_WhenTransferRateChanges_ReportsMostRecentSampleSpeed()
    {
        var clock = new MutableTimestampClock();
        var accumulator = new DownloadProgressAccumulator(3000, 0, clock.GetTimestamp, 1000, 100);

        clock.Now = 100;
        Assert.True(accumulator.TryRecord(1000, 1000, false, out var first));
        Assert.Equal(10_000, first.BytesPerSecond);

        clock.Now = 600;
        Assert.True(accumulator.TryRecord(1000, 1000, false, out var second));
        Assert.Equal(2_000, second.BytesPerSecond);
        Assert.Equal(2000, second.DownloadedSize);
    }

    [Fact]
    public void TryRecord_WhenExistingBytesAreDiscarded_RollsBackProgressWithoutNegativeSpeed()
    {
        var clock = new MutableTimestampClock();
        var accumulator = new DownloadProgressAccumulator(1000, 400, clock.GetTimestamp, 1000, 100);

        clock.Now = 100;
        Assert.True(accumulator.TryRecord(600, 600, false, out var completed));
        Assert.Equal(1000, completed.DownloadedSize);

        clock.Now = 101;
        Assert.True(accumulator.TryRecord(0, -1000, false, out var rolledBack));
        Assert.Equal(0, rolledBack.DownloadedSize);
        Assert.Equal(0, rolledBack.BytesPerSecond);
    }

    [Fact]
    public void TryRecord_WhenSamplingResumes_DoesNotIncludePausedTime()
    {
        var clock = new MutableTimestampClock();
        var accumulator = new DownloadProgressAccumulator(2000, 0, clock.GetTimestamp, 1000, 100);
        clock.Now = 100;
        Assert.True(accumulator.TryRecord(1000, 1000, false, out _));

        accumulator.Pause();
        clock.Now = 1100;
        accumulator.Resume();

        clock.Now = 1200;
        Assert.True(accumulator.TryRecord(1000, 1000, false, out var resumed));
        Assert.Equal(10_000, resumed.BytesPerSecond);
    }

    [Fact]
    public void RecordBytes_WhenThrottleResumes_ExcludesPausedTime()
    {
        var clock = new MutableTimestampClock();
        var throttle = new DownloadTransferThrottle(1000, clock.GetTimestamp, 1000);

        Assert.Equal(TimeSpan.FromSeconds(1), throttle.RecordBytes(1000));
        clock.Now = 1000;
        throttle.Pause();
        clock.Now = 6000;
        throttle.Resume();
        Assert.Equal(TimeSpan.FromSeconds(1), throttle.RecordBytes(1000));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenInstallVerificationAlwaysFails_StopsAfterThreeRetries()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var manifestFile = await CreateManifestFileAsync("data/file.bin", Encoding.UTF8.GetBytes("expected-content"));
        var downloader = CreateWritingFileDownloadService(Encoding.UTF8.GetBytes("invalid-content"));
        using var service = CreateService(CreateManifestApiClient(manifestFile), settings, DefaultStatePath, downloader);
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), progress.Add);

        Assert.False(result.Success);
        var failure = Assert.IsType<GameDownloadResult.VerificationFailed>(result);
        Assert.Equal(1, failure.FailedFileCount);
        Assert.Equal(1, failure.AffectedFileCount);
        Assert.Equal(4, downloader.InvocationCount);
        Assert.Equal(
            [(1, 3, 1), (2, 3, 1), (3, 3, 1)],
            progress.Where(p => p.Stage == GameOperationStage.VerificationRetry).Select(p => (p.RetryAttempt, p.RetryLimit, p.FailedFileCount)).ToArray());
        Assert.Contains(progress, p => p.Stage == GameOperationStage.VerificationFailed && p.FailedFileCount == 1);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin.tmp")));
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin")));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenTheRemoteDeclaredExecutableIsRunning_RefusesBeforeWritingAnything()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("fresh-install");
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes),
            processTracker: new GameProcessTracker((names, _) => Task.FromResult<IReadOnlyList<string>>(names.KnownExeNames.Contains("BlueArchive") ? ["BlueArchive"] : [])));

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });

        Assert.False(result.Success);
        var blocked = Assert.IsType<GameDownloadResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin")));
        Assert.False(File.Exists(Path.Combine(gamePath, "manifest.json")));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_OnAFreshInstall_DerivesTheGateFromTheRemoteHostAndItsStartParams()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("fresh-install");
        var asked = new List<IReadOnlyList<string>>();
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes),
            processTracker: new GameProcessTracker((names, _) =>
            {
                asked.Add(names.KnownExeNames);
                return Task.FromResult<IReadOnlyList<string>>(
                    names.KnownExeNames.Contains("BlueArchive", StringComparer.OrdinalIgnoreCase) ? ["BlueArchive"] : []);
            }));
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled);
        snapshot.Remote.GameConfig!.GameStartExeName = "xldr_BlueArchiveOnline_JP_loader_x64";
        snapshot.Remote.GameConfig!.GameStartParams = ["BlueArchive.exe"];

        var result = await service.InstallOrUpdateAsync(snapshot, _ => { });

        Assert.False(result.Success);
        var blocked = Assert.IsType<GameDownloadResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
        var requested = Assert.Single(asked);
        Assert.Contains("xldr_BlueArchiveOnline_JP_loader_x64", requested, StringComparer.Ordinal);
        Assert.Contains("BlueArchive", requested, StringComparer.Ordinal);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin")));
        Assert.False(File.Exists(Path.Combine(gamePath, "manifest.json")));
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenTheGameStartsDuringTheDownload_RefusesBeforeTouchingTheGameDirectory()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync();
        var fileBytes = Encoding.UTF8.GetBytes("boundary-check");
        var probeCalls = 0;
        using var service = CreateService(CreateManifestApiClient(await CreateManifestFileAsync("data/file.bin", fileBytes)), settings, DefaultStatePath,
            CreateWritingFileDownloadService(fileBytes),
            processTracker: new GameProcessTracker((_, _) => Task.FromResult<IReadOnlyList<string>>(++probeCalls > 1 ? ["BlueArchive"] : [])));

        var result = await service.InstallOrUpdateAsync(CreateSnapshot(gamePath, LauncherRuntimeState.NotInstalled), _ => { });

        Assert.False(result.Success);
        var blocked = Assert.IsType<GameDownloadResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "file.bin")));
        Assert.True(File.Exists(Path.Combine(gamePath, "data", "file.bin.tmp")), $"probeCalls={probeCalls}");
    }

    [Theory]
    [InlineData(false, GameOperation.InstallOrUpdate)]
    [InlineData(true, GameOperation.Repair)]
    public async Task ResumePersistedAsync_WhenAlreadyCurrent_ReturnsCheckpointOperationAndClearsState(
        bool repair, GameOperation expected)
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(writeLocalFiles: true);
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.Ready);
        await new DownloadCheckpointStore(tempDir.DataRoot).SaveAsync(new DownloadTaskState
        {
            GamePath = gamePath,
            Version = "1.0.0",
            Basis = "manifest.json",
            IsRepair = repair,
            PatchUrlGroup = snapshot.Settings.PatchUrlGroup
        });
        var downloader = new StubFileDownloadService();
        using var service = CreateService(CreateManifestApiClient(), settings, DefaultStatePath, downloader);

        var result = await service.ResumePersistedAsync(snapshot, _ => { });

        Assert.Equal(new GameDownloadResult.NoChanges(expected), result);
        Assert.Equal(0, downloader.InvocationCount);
        Assert.False(File.Exists(DefaultStatePath));
        Assert.False(service.IsRunning);
    }

    [Theory]
    [InlineData(false, GameOperationKind.Download)]
    [InlineData(true, GameOperationKind.Repair)]
    public async Task ResumePersistedAsync_WhenDirectoryPreparationFails_ReportsPersistedOperationKind(bool isRepair, GameOperationKind expectedKind)
    {
        var gamePath = Path.Combine(tempDir, "BlueArchive_JP");
        await File.WriteAllTextAsync(gamePath, "directory collision");
        var snapshot = CreateSnapshot(gamePath);
        var settingsService = new LauncherSettingsService(tempDir.DataRoot);
        await settingsService.SaveAsync(snapshot.Settings);
        await new DownloadCheckpointStore(tempDir.DataRoot).SaveAsync(new DownloadTaskState
        {
            Version = "1.0.0",
            Basis = "manifest.json",
            GamePath = gamePath,
            PatchUrlGroup = snapshot.Settings.PatchUrlGroup,
            IsRepair = isRepair
        });
        using var service = CreateService(CreateManifestApiClient(), settingsService, tempDir.DataRoot.DownloadStatePath);
        var progress = new CallbackRecorder<GameOperationProgress>();

        var result = await service.ResumePersistedAsync(snapshot, progress.Add);

        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.IsType<GameDownloadResult.FileOperationFailed>(result);
        Assert.Equal(isRepair ? GameOperation.Repair : GameOperation.InstallOrUpdate, result.Operation);
        Assert.NotEmpty(progress);
        Assert.All(progress, u => Assert.Equal(expectedKind, u.OperationKind));
        Assert.DoesNotContain(progress, u => u.Stage is GameOperationStage.UpdateCheck or GameOperationStage.RepairCheck);
        Assert.False(service.IsRunning);
        Assert.False(File.Exists(tempDir.DataRoot.DownloadStatePath));
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenStaleCheckpointLocked_WarnsAndSkipsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows sharing rules.");
        await new DownloadCheckpointStore(tempDir.DataRoot).SaveAsync(
            new DownloadTaskState { GamePath = DefaultGamePath, Version = "0.9.0", Basis = "manifest.json" });
        var diagnostics = new RecordingDiagnostics();
        using var service = CreateService(CreateManifestApiClient(), new LauncherSettingsService(tempDir.DataRoot),
            DefaultStatePath, diagnostics: diagnostics);
        using (File.Open(DefaultStatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Null(await service.ResumePersistedAsync(CreateSnapshot(DefaultGamePath), _ => { }));
            Assert.Contains(diagnostics.Warnings, message => message.Contains("resume marker", StringComparison.Ordinal));
        }

        Assert.Null(await new DownloadCheckpointStore(tempDir.DataRoot).LoadAsync());
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenStateDoesNotMatchCurrentVersion_ClearsDownloadState()
    {
        await File.WriteAllTextAsync(DefaultStatePath, JsonSerializer.Serialize(new DownloadTaskState
        {
            Version = "0.9.0",
            Basis = "manifest.json",
            GamePath = DefaultGamePath
        }));
        using var service = CreateService(CreateManifestApiClient(), new LauncherSettingsService(tempDir.DataRoot), DefaultStatePath);

        Assert.Null(await service.ResumePersistedAsync(CreateSnapshot(DefaultGamePath), _ => { }));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenStateUsesDifferentPatchUrlGroup_ClearsDownloadState()
    {
        await File.WriteAllTextAsync(DefaultStatePath, JsonSerializer.Serialize(new DownloadTaskState
        {
            Version = "1.0.0",
            Basis = "manifest.json",
            GamePath = DefaultGamePath,
            PatchUrlGroup = PatchUrlGroups.Official
        }));
        using var service = CreateService(CreateManifestApiClient(), new LauncherSettingsService(tempDir.DataRoot), DefaultStatePath);
        var snapshot = CreateSnapshot(DefaultGamePath);
        snapshot.Settings.PatchUrlGroup = PatchUrlGroups.Cafe;

        Assert.Null(await service.ResumePersistedAsync(snapshot, _ => { }));
        Assert.False(File.Exists(DefaultStatePath));
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenOperationIsRunning_DoesNotReplaceActiveOperation()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(writeLocalFiles: true);
        var transport = new GatedRemoteHttpTransport(CreateEmptyManifestTransport());
        using var service = CreateService(CreateApiClient(transport), settings, DefaultStatePath);
        var snapshot = CreateSnapshot(gamePath, LauncherRuntimeState.Corrupted);
        var repairTask = service.RepairAsync(snapshot, _ => { });

        await transport.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var resumeTask = service.ResumePersistedAsync(snapshot, _ => { });
        try
        {
            await resumeTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(await resumeTask);
            Assert.False(repairTask.IsCompleted);
        }
        finally
        {
            transport.Release.TrySetResult();
            service.Stop(DownloadStopReason.ApplicationExit);
            await repairTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task RepairAsync_WhenInstallationStateIsCorrupted_UsesOnlyLatestManifestAndKeepsUnknownFiles()
    {
        var (gamePath, settings) = await SetupGameWorkspaceAsync(createDir: true);
        await File.WriteAllTextAsync(Path.Combine(gamePath, "manifest.json"), "{}");
        await File.WriteAllTextAsync(Path.Combine(gamePath, "unknown.bin"), "keep");
        var transport = CreateEmptyManifestTransport();
        using var service = CreateService(CreateApiClient(transport), settings, DefaultStatePath);

        var result = await service.RepairAsync(CreateSnapshot(gamePath, LauncherRuntimeState.Corrupted), _ => { });
        var state = await new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).ReadAsync(gamePath);

        Assert.True(result.Success);
        Assert.Equal(1, transport.RequestedUris.Count(u => u.PathAndQuery.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)));
        Assert.Equal(LocalInstallationStateKind.Valid, state.Kind);
        Assert.Equal("1.0.0", state.Manifest?.Version);
        Assert.True(File.Exists(Path.Combine(gamePath, "unknown.bin")));
    }

    private static StubRemoteHttpTransport CreateEmptyManifestTransport() => new(uri =>
        uri.PathAndQuery.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
            ? "{\"code\":200,\"data\":{\"url\":\"https://manifest.example.invalid/manifest.json\"}}"
            : "{\"source\":\"\",\"file\":[]}");

    private GameDownloadService CreateService(LauncherApiClient apiClient) =>
        CreateService(apiClient, new LauncherSettingsService(tempDir.DataRoot), tempDir.DataRoot.DownloadStatePath);

    private static GameDownloadService CreateService(
        LauncherApiClient apiClient,
        LauncherSettingsService settingsService,
        string downloadStateFilePath,
        IFileDownloadService? fileDownloadService = null,
        DiskSpaceService? diskSpaceService = null,
        ILauncherDiagnostics? diagnostics = null,
        GameProcessTracker? processTracker = null)
    {
        diagnostics ??= new LocalDiagnostics();
        return new GameDownloadService(new DownloadSessionContext(
            new DownloadRemoteDependencies(
                LauncherProfiles.BlueArchiveJapan,
                apiClient,
                new RemoteManifestService(apiClient),
                fileDownloadService ?? new FileDownloadService(new Crc64Service(), diagnostics),
                new LeaseBackedDownloadTransportSource(
                    new HttpClientFactory(new ProxySettingsService()),
                    RemoteHttpUrlValidator.CreateForTesting(),
                    LeaseBackedDownloadTransportSource.DefaultHeaderTimeout)),
            new DownloadStorageDependencies(
                new Crc64Service(),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
                settingsService,
                diskSpaceService ?? new DiskSpaceService(),
                new DownloadCheckpointStore(TestDataRoot.ForFile(downloadStateFilePath))),
            new DownloadRuntimeDependencies(
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                processTracker ?? TestGameProcessTracker.None(),
                diagnostics)));
    }

    private static StubFileDownloadService CreateWritingFileDownloadService(byte[] content, bool useRealExistingSize = false)
    {
        var stub = new StubFileDownloadService(async (request, control, ct) =>
        {
            await control.WaitWhilePausedAsync();
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(request.TargetTempPath)!);
            await File.WriteAllBytesAsync(request.TargetTempPath, content, ct);
            await control.ReportProgressAsync(content.Length, ct);
        });
        if (useRealExistingSize)
            stub.ExistingSize = new FileDownloadService(new Crc64Service(), new LocalDiagnostics()).GetExistingDownloadedSize;
        return stub;
    }

    private static (StubFileDownloadService Stub, TaskCompletionSource Started, TaskCompletionSource AllowPause, TaskCompletionSource PauseStarted)
        CreateControlledDownloader(byte[] content)
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously),
            allowPause = new(TaskCreationOptions.RunContinuationsAsynchronously),
            pauseStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new StubFileDownloadService(async (req, ctrl, ct) =>
        {
            started.TrySetResult();
            await allowPause.Task.WaitAsync(ct);
            pauseStarted.TrySetResult();
            await ctrl.WaitWhilePausedAsync();
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(req.TargetTempPath)!);
            await File.WriteAllBytesAsync(req.TargetTempPath, content, ct);
            await ctrl.ReportProgressAsync(content.Length, ct);
        });
        return (stub, started, allowPause, pauseStarted);
    }

    private static LauncherStatusSnapshot CreateSnapshot(
        string gamePath,
        LauncherRuntimeState? runtimeState = null,
        string? decompressionSize = null)
    {
        var snapshot = new LauncherStatusSnapshot
        {
            Settings = new LauncherSettings { GamePath = gamePath },
            LocalGame = new LocalInstallationState { GamePath = gamePath },
            Remote = new LauncherRemoteState
            {
                GameConfig = new GameConfigResponse
                {
                    GameLatestVersion = "1.0.0",
                    GameLatestFilePath = "manifest.json",
                    GameStartExeName = "BlueArchive",
                    DecompressionSize = decompressionSize ?? ""
                },
                CdnConfig = new CdnConfigResponse
                {
                    PrimaryCdn = "https://cdn.example.invalid",
                    BackUpCdn = "https://backup.example.invalid"
                }
            }
        };
        if (runtimeState.HasValue) snapshot.RuntimeState = runtimeState.Value;
        return snapshot;
    }

    private static async Task WriteLocalGameFilesAsync(string gamePath)
    {
        await File.WriteAllTextAsync(Path.Combine(gamePath, "game-launcher-config.json"),
            JsonSerializer.Serialize(new GameLauncherConfig { Tag = "BlueArchive_JP", Name = "CafeLauncherAvaloniaTestGame", Version = "1.0.0" }));
        await File.WriteAllTextAsync(Path.Combine(gamePath, "manifest.json"),
            JsonSerializer.Serialize(new LocalManifest { Name = "BlueArchive_JP", Version = "1.0.0", Basis = "manifest.json", Files = [] }));
    }

    private async Task<ManifestFile> CreateManifestFileAsync(string path, byte[] content) => new()
    {
        Path = path,
        Size = content.Length.ToString(CultureInfo.InvariantCulture),
        Hash = await ComputeHashAsync(content)
    };

    private static LauncherApiClient CreateManifestApiClient(params ManifestFile[] files) =>
        CreateApiClient(new StubRemoteHttpTransport(uri =>
            uri.PathAndQuery.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? "{\"code\":200,\"data\":{\"url\":\"https://manifest.example.invalid/manifest.json\"}}"
                : JsonSerializer.Serialize(new RemoteManifest { Source = "source", File = files.ToList() })));

    private static async Task InvokeDownloadFileAsync(
        string gamePath, CdnConfigResponse cdnConfig, string source, ManifestFile file,
        StubDownloadTransport transport, Action<long>? reportProgress = null)
    {
        var targetPath = Path.Combine(gamePath, DownloadExecutor.GetTempName(file.Path));
        await new FileDownloadService(new Crc64Service(), new LocalDiagnostics()).DownloadAsync(
            new FileDownloadRequest(targetPath, cdnConfig, source, long.Parse(file.Size, CultureInfo.InvariantCulture), file.Hash, file.Path),
            new FileDownloadOperationControl(
                transport,
                () => Task.CompletedTask,
                (bytes, _) => { reportProgress?.Invoke(bytes); return Task.CompletedTask; },
                _ => { reportProgress?.Invoke(0); return Task.CompletedTask; }),
            CancellationToken.None);
    }

    private sealed class GatedRemoteHttpTransport(StubRemoteHttpTransport inner) : IRemoteHttpTransport
    {
        public TaskCompletionSource RequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<T?> GetJsonAsync<T>(Uri uri, JsonTypeInfo<T> jsonTypeInfo, RemoteRequestOptions? options = null, CancellationToken cancellationToken = default)
        {
            RequestStarted.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await inner.GetJsonAsync(uri, jsonTypeInfo, options, cancellationToken).ConfigureAwait(false);
        }

        public Task<RemoteBody> GetStreamAsync(Uri uri, RemoteRequestOptions? options = null, CancellationToken cancellationToken = default) =>
            inner.GetStreamAsync(uri, options, cancellationToken);
    }
}
