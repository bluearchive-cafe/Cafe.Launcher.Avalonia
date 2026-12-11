using System.Diagnostics;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class InstallationOperationStateTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    private static LauncherApiClient CreateApiClient() =>
        new(LauncherProfiles.BlueArchiveJapan, new StubRemoteHttpTransport(),
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

    private static GameLaunchService CreateLaunchService(LocalizationService localizer, IGameRuntime? runtime = null)
    {
        var apiClient = CreateApiClient();
        return new GameLaunchService(LauncherProfiles.BlueArchiveJapan,
            new ManifestValidationService(apiClient, new RemoteManifestService(apiClient), localizer),
            runtime ?? new GameRuntime([GameRunnerDefinition.Native], new DefaultProcessLauncher(),
                TestGameProcessTracker.None(), new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess())),
            localizer);
    }

    private static GameRunnerDefinition UmuDef() =>
        new("umu", IsSupportedPlatform: true, RequiredPlatformName: "Linux", DisplayName: "UMU",
            ExecutableName: "umu-run", VersionArgument: "--version", EnvironmentStyle: GameRuntimeEnvironmentStyle.Umu);

    private static IGameRuntime CreateRuntime(
        GameRunnerDefinition[] defs,
        IProcessLauncher? launcher = null,
        Func<string, string?, string?>? locate = null,
        string version = "9.0") =>
        new GameRuntime(defs, launcher ?? new DefaultProcessLauncher(), TestGameProcessTracker.None(),
            new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()),
            locateExecutable: locate ?? ((_, _) => null),
            probeVersion: (_, _, _, _) => Task.FromResult(RuntimeProbeResult.Success(version, 0, "", "")));

    private GameUninstallService CreateUninstallService(
        LocalizationService? localizer = null,
        LocalInstallationStateStore? store = null,
        IGameProcessTracker? tracker = null,
        LauncherDataRoot? dataRoot = null) =>
        new(LauncherProfiles.BlueArchiveJapan,
            store ?? new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
            new LocalDiagnostics(),
            localizer ?? new LocalizationService(),
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
            new DownloadCheckpointStore(dataRoot ?? tempDir.DataRoot),
            tracker ?? TestGameProcessTracker.None(),
            new TestGameShortcutService(),
            new GameCompatibilityPaths(dataRoot ?? tempDir.DataRoot));

    private string CreateGameDir(string folder = "BlueArchive_JP", bool createExe = false)
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", folder);
        Directory.CreateDirectory(gamePath);
        if (createExe) File.WriteAllText(Path.Combine(gamePath, "BlueArchive.exe"), "");
        return gamePath;
    }

    private static LauncherStatusSnapshot ReadySnapshot(string gamePath, string exeName = "BlueArchive", GameRuntimeSettings? runtimeSettings = null) => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = new LocalInstallationState
        {
            Kind = LocalInstallationStateKind.Valid,
            GamePath = gamePath,
            GameConfig = new GameLauncherConfig { Name = exeName, Version = "1.0.0" }
        },
        Settings = new LauncherSettings
        {
            LaunchCheckMode = LaunchCheckModes.None,
            GameRuntime = runtimeSettings ?? new GameRuntimeSettings()
        }
    };

    [Theory]
    [InlineData(nameof(LauncherRuntimeState.Corrupted), LocalizationKeys.GameCorruptedInstallationState)]
    [InlineData(nameof(LauncherRuntimeState.BelowLowestVersion), LocalizationKeys.GameBelowLowestVersion)]
    [InlineData(nameof(LauncherRuntimeState.IoFailure), LocalizationKeys.GameInstallationStateReadFailed)]
    [InlineData(nameof(LauncherRuntimeState.RemoteUnavailable), LocalizationKeys.GameRemoteStateUnavailable)]
    [InlineData(nameof(LauncherRuntimeState.UpdateAvailable), LocalizationKeys.UpdateAvailable)]
    public async Task StartAsync_WhenRuntimeStateBlocksLaunch_ReturnsLocalizedFailure(string stateName, LocalizationKeys expectedKey)
    {
        var state = Enum.Parse<LauncherRuntimeState>(stateName);
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer).StartAsync(new LauncherStatusSnapshot { RuntimeState = state });

        Assert.False(result.Success);
        Assert.Equal(localizer.T(expectedKey), result.Message);
        if (state == LauncherRuntimeState.Corrupted) Assert.False(result.Validation.HasDamagedFiles);
    }

    [Fact]
    public async Task StartAsync_WhenExecutableNameContainsPathSeparator_BlocksLaunch()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer).StartAsync(ReadySnapshot(CreateGameDir(), "folder\\BlueArchive"));
        Assert.False(result.Success);
        Assert.Equal(localizer.T(LocalizationKeys.GameExecutableNameInvalid), result.Message);
    }

    [Fact]
    public async Task StartAsync_WhenExecutableIsMissing_BlocksLaunch()
    {
        var gamePath = CreateGameDir();
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer).StartAsync(ReadySnapshot(gamePath));
        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameExecutableMissing, Path.Combine(gamePath, "BlueArchive.exe")), result.Message);
    }

    [Fact]
    public async Task StartAsync_WhenNoRunnerIsAvailable_IncludesAvailabilityReasonsInFailure()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer, CreateRuntime([UmuDef()])).StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));

        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable,
            localizer.T(LocalizationKeys.GameRuntimeRunnerUmu), localizer.T(LocalizationKeys.GameRuntimeStatusNotFound)), result.Message);
        Assert.Contains("umu-run was not found on PATH.", result.DiagnosticMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenNoRunnerSupportsPlatform_NamesTheUnsupportedRunnerInMessage()
    {
        var unsupportedNative = new GameRunnerDefinition("native", false, "Windows", "Native execution", null, "", GameRuntimeEnvironmentStyle.Native);
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer, CreateRuntime([unsupportedNative])).StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));

        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable,
            localizer.T(LocalizationKeys.GameRuntimeRunnerNative), localizer.T(LocalizationKeys.GameRuntimeStatusUnsupported)), result.Message);
        Assert.Contains("Native execution requires Windows.", result.DiagnosticMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenPreferredRunnerIsUnknown_NamesTheConfiguredRunnerAsUnknown()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(localizer, CreateRuntime([UmuDef()])).StartAsync(
            ReadySnapshot(CreateGameDir(createExe: true), runtimeSettings: new GameRuntimeSettings { Runner = "mystery-runner" }));

        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable, "mystery-runner", localizer.T(LocalizationKeys.Unknown)), result.Message);
    }

    [Fact]
    public async Task StartAsync_WhenRunnerStartFails_ThrowsWithLaunchContextAndDiagnosticSnapshot()
    {
        var gamePath = CreateGameDir(createExe: true);
        var executablePath = Path.Combine(gamePath, "BlueArchive.exe");
        var localizer = new LocalizationService();
        var runtime = CreateRuntime([UmuDef()], new FailingProcessLauncher(), (_, _) => "/usr/bin/umu-run", version: "1.4.4");

        var result = await CreateLaunchService(localizer, runtime).StartAsync(ReadySnapshot(gamePath));

        Assert.False(result.Success);
        Assert.Contains($"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: umu", result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains(executablePath, result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains(gamePath, result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(result.DiagnosticException);
        Assert.Contains("[GameRuntime]", result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains("Runner: umu", result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains($"GameId: {LauncherProfiles.BlueArchiveJapan.RuntimeId}", result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains("Proton: auto", result.DiagnosticMessage, StringComparison.Ordinal);
        Assert.Contains(
            new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(LauncherProfiles.BlueArchiveJapan.RuntimeId, "umu"),
            result.DiagnosticMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenTheEnvironmentPrecheckBlocks_ReturnsTheLocalizedFinding()
    {
        var localizer = new LocalizationService();
        const string prefix = "/home/user/pfx";
        var service = CreateLaunchService(localizer, new EnvironmentFailureRuntime(new GameEnvironmentFailure(CompatibilityFindingCode.PrefixNotWritable, prefix)));

        var result = await service.StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));
        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeEnvironmentPrefixNotWritable, prefix), result.Message);
    }

    [Fact]
    public async Task StartAsync_WhenInstallationIsReady_StartsConfiguredExecutable()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "ComSpec (cmd.exe) is only available on Windows.");

        var gamePath = CreateGameDir();
        const string executableName = "CafeLauncherProcessTest";
        File.Copy(Environment.GetEnvironmentVariable("ComSpec") ?? throw new InvalidOperationException("ComSpec is not configured."),
            Path.Combine(gamePath, $"{executableName}.exe"));
        var localGame = await new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).CommitAsync(
            gamePath, new LocalInstallationStateCommit("1.0.0", "manifest.json", executableName, ["/c", "exit", "0"], []));
        Assert.Equal(LocalInstallationStateKind.Valid, localGame.Kind);

        var result = await CreateLaunchService(new LocalizationService()).StartAsync(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready,
            LocalGame = localGame,
            Settings = new LauncherSettings { LaunchCheckMode = LaunchCheckModes.None }
        });
        foreach (var process in Process.GetProcessesByName(executableName))
            using (process) await process.WaitForExitAsync();

        Assert.True(result.Success);
        Assert.True(result.Validation.Success);
    }

    [Fact]
    public async Task ValidateAsync_WhenInstallationStateIsCorrupted_AllowsDirectoryUninstall()
    {
        var gamePath = CreateGameDir();
        await File.WriteAllTextAsync(Path.Combine(gamePath, "manifest.json"), "{}");
        var result = await CreateUninstallService().ValidateAsync(gamePath);
        Assert.True(result.Success);
        Assert.Equal(GameOperationErrorCode.None, result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenGamePathIsProtectedOrDriveRoot_BlocksUninstall()
    {
        var localizer = new LocalizationService();
        var service = CreateUninstallService(localizer);

        foreach (var path in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.GetPathRoot(Path.GetTempPath()) })
        {
            Assert.False(string.IsNullOrWhiteSpace(path));
            var result = await service.ValidateAsync(path!);
            Assert.False(result.Success);
            Assert.Equal(localizer.F(LocalizationKeys.GamePathProtected, path!), result.Message);
            Assert.Equal(GameOperationErrorCode.Uninstall, result.ErrorCode);
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenGameIsRunning_BlocksUninstall()
    {
        var gamePath = CreateGameDir();
        var localGame = await new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).CommitAsync(
            gamePath, new LocalInstallationStateCommit("1.0.0", "manifest.json", "BlueArchive", [], []));
        Assert.Equal(LocalInstallationStateKind.Valid, localGame.Kind);
        var localizer = new LocalizationService();
        var result = await CreateUninstallService(localizer, tracker: TestGameProcessTracker.Running("BlueArchive")).ValidateAsync(gamePath);

        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameIsRunning, "BlueArchive.exe"), result.Message);
        Assert.Equal(GameOperationErrorCode.GameRunning, result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenGamePathDoesNotExist_BlocksUninstall()
    {
        var localizer = new LocalizationService();
        var missingPath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        var result = await CreateUninstallService(localizer).ValidateAsync(missingPath);
        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GamePathMissing, missingPath), result.Message);
        Assert.Equal(GameOperationErrorCode.Uninstall, result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenGameDirectoryNameIsInvalid_BlocksUninstall()
    {
        var localizer = new LocalizationService();
        var result = await CreateUninstallService(localizer).ValidateAsync(CreateGameDir("WrongFolder"));
        Assert.False(result.Success);
        Assert.Equal(localizer.F(LocalizationKeys.GameDirectoryNameInvalid, "BlueArchive_JP"), result.Message);
        Assert.Equal(GameOperationErrorCode.Uninstall, result.ErrorCode);
    }

    [Fact]
    public async Task ValidateAsync_WhenGameConfigMetadataIsIncomplete_AllowsDirectoryUninstall()
    {
        var gamePath = CreateGameDir();
        await File.WriteAllTextAsync(Path.Combine(gamePath, "game-launcher-config.json"),
            """{"tag":"bluearchivejp","name":"BlueArchive","version":"","vc":"0"}""");
        await File.WriteAllTextAsync(Path.Combine(gamePath, "manifest.json"),
            """{"name":"bluearchivejp","version":"1.0.0","basis":"manifest.json","files":[],"vc":"0"}""");

        var result = await CreateUninstallService().ValidateAsync(gamePath);
        Assert.True(result.Success);
        Assert.Equal(GameOperationErrorCode.None, result.ErrorCode);
    }

    [Fact]
    public async Task UninstallAsync_WhenInstallationStateIsValid_DeletesStateThroughStore()
    {
        var gamePath = CreateGameDir();
        var managedPath = Path.Combine(gamePath, "data", "managed.bin");
        var unknownPath = Path.Combine(gamePath, "unknown.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(managedPath)!);
        await File.WriteAllTextAsync(managedPath, "managed");
        await File.WriteAllTextAsync(unknownPath, "unknown");
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan);
        var committed = await store.CommitAsync(gamePath, new LocalInstallationStateCommit(
            "1.0.0", "manifest.json", $"CafeLauncherTest{Guid.NewGuid():N}", [],
            [new LocalInstallationFile("data/managed.bin", new FileInfo(managedPath).Length, "0")]));
        Assert.Equal(LocalInstallationStateKind.Valid, committed.Kind);

        var result = await CreateUninstallService(store: store).UninstallAsync(
            new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.Ready, LocalGame = committed },
            UninstallScope.GameDirectory, _ => { });
        var state = await store.ReadAsync(gamePath);

        Assert.True(result.Success);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, state.Kind);
        Assert.False(File.Exists(managedPath));
        Assert.False(File.Exists(unknownPath));
    }

    [Fact]
    public async Task RepairAsync_WhenRuntimeStateDoesNotAllowRepair_ReturnsInvalidState()
    {
        var apiClient = CreateApiClient();
        using var service = new GameDownloadService(LauncherProfiles.BlueArchiveJapan,
            apiClient, new RemoteManifestService(apiClient),
            new FileDownloadService(new Crc64Service(), new LocalDiagnostics()),
            new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
            new LauncherSettingsService(tempDir.DataRoot),
            new LeaseBackedDownloadTransportSource(new HttpClientFactory(new ProxySettingsService()),
                RemoteHttpUrlValidator.CreateForTesting(), LeaseBackedDownloadTransportSource.DefaultHeaderTimeout),
            new Crc64Service(), new DiskSpaceService(), new LocalDiagnostics(), new LocalizationService(),
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan), TestGameProcessTracker.None(),
            new DownloadCheckpointStore(tempDir.DataRoot));

        var result = await service.RepairAsync(new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.NotInstalled }, _ => { });
        Assert.False(result.Success);
        Assert.Equal(GameOperationErrorCode.InvalidState, result.ErrorCode);
    }

    [Fact]
    public async Task UninstallAsync_WhenNotInstalled_ReturnsInvalidState()
    {
        var result = await CreateUninstallService().UninstallAsync(
            new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.NotInstalled },
            UninstallScope.GameDirectory, _ => { });
        Assert.False(result.Success);
        Assert.Equal(GameOperationErrorCode.InvalidState, result.ErrorCode);
    }

    public void Dispose() => tempDir.Dispose();

    private sealed class EnvironmentFailureRuntime(GameEnvironmentFailure failure) : IGameRuntime
    {
        public Task<GameRuntimeLaunchResult> LaunchAsync(GameLaunchRequest request, GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameRuntimeLaunchResult(
                false, "umu", null,
                new GameRuntimeDiagnosticSnapshot("umu", "1.0.0", "/usr/bin/umu-run", failure.Path, "auto", request.GameId, request.ExecutablePath, request.WorkingDirectory),
                [], Failure: GameRuntimeLaunchFailure.EnvironmentPrecheckFailed, EnvironmentFailures: [failure]));

        public Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameRuntimeStatusEntry>>([]);
    }

    private sealed class FailingProcessLauncher : IProcessLauncher
    {
        public Process? Start(ProcessStartInfo startInfo) => throw new InvalidOperationException("umu failed to create a process.");
    }
}
