using Cafe.Launcher.Core.Services.GameDownload;
using System.Diagnostics;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Composition;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Microsoft.Extensions.DependencyInjection;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class InstallationOperationStateTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    private static LauncherApiClient CreateApiClient() =>
        new(LauncherProfiles.BlueArchiveJapan, new StubRemoteHttpTransport(),
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

    private static GameLaunchService CreateLaunchService(IGameRuntime? runtime = null)
    {
        var apiClient = CreateApiClient();
        return new GameLaunchService(LauncherProfiles.BlueArchiveJapan,
            new ManifestValidationService(new RemoteManifestService(apiClient)),
            runtime ?? new GameRuntime([GameRunnerDefinition.Native], new DefaultProcessLauncher(),
                TestGameProcessTracker.None(), new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess())));
    }

    private static async Task<(GameLaunchResult Result, GameLaunchRequest? Request)> LaunchWithCaptureAsync(LauncherStatusSnapshot snapshot)
    {
        GameLaunchRequest? launchedRequest = null;
        var runtime = new StubLaunchRuntime(request =>
        {
            launchedRequest = request;
            return new GameRuntimeLaunchResult(true, "native", null,
                new GameRuntimeDiagnosticSnapshot("native", null, null, null, null,
                    request.GameId, request.ExecutablePath, request.WorkingDirectory), []);
        });
        var result = await CreateLaunchService(runtime).StartAsync(snapshot);
        return (result, launchedRequest);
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
        LocalInstallationStateStore? store = null,
        IGameProcessTracker? tracker = null,
        LauncherDataRoot? dataRoot = null) =>
        new(LauncherProfiles.BlueArchiveJapan,
            store ?? new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
            new LocalDiagnostics(),
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
            new DownloadCheckpointStore(dataRoot ?? tempDir.DataRoot),
            tracker ?? TestGameProcessTracker.None(),
            new GameCompatibilityPaths(dataRoot ?? tempDir.DataRoot),
            new TestGameShortcutService());

    private string CreateGameDir(string folder = "BlueArchive_JP", bool createExe = false)
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", folder);
        Directory.CreateDirectory(gamePath);
        if (createExe) File.WriteAllText(Path.Combine(gamePath, "BlueArchive.exe"), "");
        return gamePath;
    }

    private static LauncherStatusSnapshot ReadySnapshot(
        string gamePath, string exeName = "BlueArchive", GameRuntimeSettings? runtimeSettings = null, LocalManifest? manifest = null) => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = new LocalInstallationState
        {
            Kind = LocalInstallationStateKind.Valid,
            GamePath = gamePath,
            GameConfig = new GameLauncherConfig { Name = exeName, Version = "1.0.0" },
            Manifest = manifest
        },
        Settings = new LauncherSettings
        {
            LaunchCheckMode = LaunchCheckModes.None,
            GameRuntime = runtimeSettings ?? new GameRuntimeSettings()
        }
    };

    [Theory]
    [InlineData(LaunchCheckModes.LocalManifest, false, ManifestValidationStatus.Passed)]
    [InlineData(LaunchCheckModes.LocalManifest, true, ManifestValidationStatus.FilesDamaged)]
    [InlineData(LaunchCheckModes.RemoteManifest, true, ManifestValidationStatus.RemoteUnavailable)]
    public async Task StartAsync_WithOnlyCoreRegistrations_VerifiesBeforeInvokingTheRuntime(
        string launchCheckMode, bool fileMissing, ManifestValidationStatus expectedCheck)
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath, manifest: new LocalManifest
        {
            Version = "1.0.0",
            Basis = "manifest.json",
            Files = [new ManifestFile { Path = "data.bin", Size = "4" }]
        });
        snapshot.Settings.LaunchCheckMode = launchCheckMode;
        snapshot.LocalGame.GameConfig!.Params = [@"""C:\Game\BlueArchiveClient.exe"""];
        if (!fileMissing)
        {
            await File.WriteAllTextAsync(Path.Combine(gamePath, "data.bin"), "1234");
        }

        GameLaunchRequest? launchedRequest = null;
        var services = new ServiceCollection();
        services.AddSingleton<IGameRuntime>(new StubLaunchRuntime(request =>
        {
            launchedRequest = request;
            return new GameRuntimeLaunchResult(true, "native", null,
                new GameRuntimeDiagnosticSnapshot("native", null, null, null, null,
                    request.GameId, request.ExecutablePath, request.WorkingDirectory), []);
        }));
        services.AddSingleton<IRemoteHttpTransport>(new StubRemoteHttpTransport(_ => new HttpRequestException("offline")));
        services.AddLauncherCore(new LauncherBuildIdentity("1.0.0", "test", "", "Debug"), tempDir.DataRoot,
            LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe);
        using var provider = services.BuildServiceProvider();

        var admission = GameOperationAttempt.Evaluate(GameOperation.Launch, snapshot);
        var result = await provider.GetRequiredService<IGameLaunchService>().StartAsync(admission.Attempt!);

        if (expectedCheck == ManifestValidationStatus.FilesDamaged)
        {
            var failure = Assert.IsType<GameLaunchResult.ValidationFailed>(result);
            Assert.Equal(expectedCheck, failure.Validation.Status);
            Assert.Equal(1, failure.Validation.MissingFileCount);
            Assert.Null(launchedRequest);
            return;
        }

        var launch = Assert.IsType<GameLaunchResult.RuntimeCompleted>(result);
        Assert.Equal(expectedCheck, launch.Validation.Status);
        Assert.True(launch.Success);
        Assert.Equal(Path.Combine(gamePath, "BlueArchive.exe"), launchedRequest?.ExecutablePath);
        Assert.Equal(gamePath, launchedRequest?.WorkingDirectory);
        Assert.Equal(["BlueArchive", "BlueArchiveClient"], launch.KnownExeNames);
    }

    [Fact]
    public async Task StartAsync_WhenFollowGameMode_DoesNotAppendWindowArguments()
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath);
        snapshot.LocalGame.GameConfig!.Params = ["BlueArchive.exe"];
        snapshot.Settings.GameWindowMode = GameWindowModes.Default;
        var (result, launchedRequest) = await LaunchWithCaptureAsync(snapshot);

        Assert.True(Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Success);
        Assert.Equal(["BlueArchive.exe"], launchedRequest!.Arguments);
    }

    [Fact]
    public async Task StartAsync_WhenFullscreenMode_AppendsBorderlessFullscreenSwitchWithoutMutatingConfiguredArguments()
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath);
        snapshot.LocalGame.GameConfig!.Params = ["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0"];
        snapshot.Settings.GameWindowMode = GameWindowModes.Fullscreen;
        snapshot.Settings.GameWindowWidth = "1600";
        snapshot.Settings.GameWindowHeight = "900";
        var (result, launchedRequest) = await LaunchWithCaptureAsync(snapshot);

        Assert.True(Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Success);
        Assert.Equal(
            ["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0", "-screen-fullscreen", "1", "-window-mode", "borderless"],
            launchedRequest!.Arguments);
        Assert.Equal(
            ["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0"],
            snapshot.LocalGame.GameConfig.Params);
    }

    [Fact]
    public async Task StartAsync_WhenWindowedWithCustomSize_AppendsWindowArgumentsOnlyToInMemoryRequest()
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath);
        snapshot.LocalGame.GameConfig!.Params = ["BlueArchive.exe"];
        snapshot.Settings.GameWindowMode = GameWindowModes.Windowed;
        snapshot.Settings.GameWindowSizeMode = GameWindowSizeModes.Custom;
        snapshot.Settings.GameWindowWidth = "1600";
        snapshot.Settings.GameWindowHeight = "900";
        snapshot.LauncherClientWidth = 1920;
        snapshot.LauncherClientHeight = 1080;
        var (result, launchedRequest) = await LaunchWithCaptureAsync(snapshot);

        Assert.True(Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Success);
        Assert.Equal(
            ["BlueArchive.exe", "-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900"],
            launchedRequest!.Arguments);
        Assert.Equal(["BlueArchive.exe"], snapshot.LocalGame.GameConfig.Params);
    }

    [Fact]
    public async Task StartAsync_WhenWindowedFollowsLauncher_UsesCapturedLauncherClientSize()
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath);
        snapshot.LocalGame.GameConfig!.Params = ["BlueArchive.exe"];
        snapshot.Settings.GameWindowMode = GameWindowModes.Windowed;
        snapshot.Settings.GameWindowSizeMode = GameWindowSizeModes.FollowLauncher;
        snapshot.LauncherClientWidth = 1366;
        snapshot.LauncherClientHeight = 768;
        var (result, launchedRequest) = await LaunchWithCaptureAsync(snapshot);

        Assert.True(Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Success);
        Assert.Equal(
            ["BlueArchive.exe", "-screen-fullscreen", "0", "-screen-width", "1366", "-screen-height", "768"],
            launchedRequest!.Arguments);
    }

    [Theory]
    [InlineData(GameWindowModes.Maximized)]
    [InlineData(GameWindowModes.Minimized)]
    public async Task StartAsync_WhenModeNeedsPostLaunchWindowAction_AppendsOnlyWindowedSwitch(string mode)
    {
        var gamePath = CreateGameDir(createExe: true);
        var snapshot = ReadySnapshot(gamePath);
        snapshot.LocalGame.GameConfig!.Params = ["BlueArchive.exe"];
        snapshot.Settings.GameWindowMode = mode;
        snapshot.Settings.GameWindowWidth = "1600";
        snapshot.Settings.GameWindowHeight = "900";
        snapshot.LauncherClientWidth = 1920;
        snapshot.LauncherClientHeight = 1080;
        var (result, launchedRequest) = await LaunchWithCaptureAsync(snapshot);

        Assert.True(Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Success);
        Assert.Equal(
            OperatingSystem.IsWindows()
                ? ["BlueArchive.exe", "-screen-fullscreen", "0"]
                : ["BlueArchive.exe"],
            launchedRequest!.Arguments);
    }

    [Theory]
    [InlineData(nameof(LauncherRuntimeState.Corrupted), LocalizationKeys.GameCorruptedInstallationState)]
    [InlineData(nameof(LauncherRuntimeState.BelowLowestVersion), LocalizationKeys.GameBelowLowestVersion)]
    [InlineData(nameof(LauncherRuntimeState.IoFailure), LocalizationKeys.GameInstallationStateReadFailed)]
    [InlineData(nameof(LauncherRuntimeState.RemoteUnavailable), LocalizationKeys.GameRemoteStateUnavailable)]
    [InlineData(nameof(LauncherRuntimeState.UpdateAvailable), LocalizationKeys.UpdateAvailable)]
    public async Task StartAsync_WhenRuntimeStateBlocksLaunch_ReturnsRejectedStateForPresentation(string stateName, LocalizationKeys expectedKey)
    {
        var state = Enum.Parse<LauncherRuntimeState>(stateName);
        var localizer = new LocalizationService();
        var result = await CreateLaunchService().StartAsync(new LauncherStatusSnapshot { RuntimeState = state });

        Assert.False(result.Success);
        Assert.Equal(state, Assert.IsType<GameLaunchResult.Rejected>(result).State);
        Assert.Equal(localizer.T(expectedKey), new GameLaunchResultFormatter(localizer).Format(result).Message);
    }

    [Fact]
    public async Task StartAsync_WhenExecutableNameContainsPathSeparator_BlocksLaunch()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService().StartAsync(ReadySnapshot(CreateGameDir(), "folder\\BlueArchive"));
        Assert.False(result.Success);
        Assert.Equal(GameLaunchTargetStatus.ExecutableNameInvalid, Assert.IsType<GameLaunchResult.TargetUnavailable>(result).Status);
        Assert.Equal(localizer.T(LocalizationKeys.GameExecutableNameInvalid), new GameLaunchResultFormatter(localizer).Format(result).Message);
    }

    [Fact]
    public async Task StartAsync_WhenExecutableIsMissing_BlocksLaunch()
    {
        var gamePath = CreateGameDir();
        var localizer = new LocalizationService();
        var result = await CreateLaunchService().StartAsync(ReadySnapshot(gamePath));
        Assert.False(result.Success);
        var target = Assert.IsType<GameLaunchResult.TargetUnavailable>(result);
        Assert.Equal(GameLaunchTargetStatus.ExecutableMissing, target.Status);
        Assert.Equal(Path.Combine(gamePath, "BlueArchive.exe"), target.ExpectedExecutablePath);
        Assert.Equal(localizer.F(LocalizationKeys.GameExecutableMissing, target.ExpectedExecutablePath),
            new GameLaunchResultFormatter(localizer).Format(result).Message);
    }

    [Fact]
    public async Task StartAsync_WhenNoRunnerIsAvailable_IncludesAvailabilityReasonsInFailure()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(CreateRuntime([UmuDef()])).StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));

        Assert.False(result.Success);
        var feedback = new GameLaunchResultFormatter(localizer).Format(result);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable,
            localizer.T(LocalizationKeys.GameRuntimeRunnerUmu), localizer.T(LocalizationKeys.GameRuntimeStatusNotFound)), feedback.Message);
        Assert.Contains("umu-run was not found on PATH.", feedback.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenNoRunnerSupportsPlatform_NamesTheUnsupportedRunnerInMessage()
    {
        var unsupportedNative = new GameRunnerDefinition("native", false, "Windows", "Native execution", null, "", GameRuntimeEnvironmentStyle.Native);
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(CreateRuntime([unsupportedNative])).StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));

        Assert.False(result.Success);
        var feedback = new GameLaunchResultFormatter(localizer).Format(result);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable,
            localizer.T(LocalizationKeys.GameRuntimeRunnerNative), localizer.T(LocalizationKeys.GameRuntimeStatusUnsupported)), feedback.Message);
        Assert.Contains("Native execution requires Windows.", feedback.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenPreferredRunnerIsUnknown_NamesTheConfiguredRunnerAsUnknown()
    {
        var localizer = new LocalizationService();
        var result = await CreateLaunchService(CreateRuntime([UmuDef()])).StartAsync(
            ReadySnapshot(CreateGameDir(createExe: true), runtimeSettings: new GameRuntimeSettings { Runner = "mystery-runner" }));

        Assert.False(result.Success);
        var feedback = new GameLaunchResultFormatter(localizer).Format(result);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable, "mystery-runner", localizer.T(LocalizationKeys.Unknown)), feedback.Message);
    }

    [Fact]
    public async Task StartAsync_WhenRunnerStartFails_ReturnsLaunchContextAndDiagnosticSnapshot()
    {
        var gamePath = CreateGameDir(createExe: true);
        var executablePath = Path.Combine(gamePath, "BlueArchive.exe");
        var localizer = new LocalizationService();
        var runtime = CreateRuntime([UmuDef()], new FailingProcessLauncher(), (_, _) => "/usr/bin/umu-run", version: "1.4.4");

        var result = await CreateLaunchService(runtime).StartAsync(ReadySnapshot(gamePath));

        Assert.False(result.Success);
        var completed = Assert.IsType<GameLaunchResult.RuntimeCompleted>(result);
        Assert.Equal(GameRuntimeLaunchFailure.StartFailed, completed.Outcome.Failure);
        var feedback = new GameLaunchResultFormatter(localizer).Format(result);
        Assert.Contains($"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: umu", feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains(executablePath, feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains(gamePath, feedback.Diagnostic, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(feedback.DiagnosticException);
        Assert.Contains("[GameRuntime]", feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains("Runner: umu", feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains($"GameId: {LauncherProfiles.BlueArchiveJapan.RuntimeId}", feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains("Proton: auto", feedback.Diagnostic, StringComparison.Ordinal);
        Assert.Contains(
            new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(LauncherProfiles.BlueArchiveJapan.RuntimeId, "umu"),
            feedback.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_WhenRuntimeThrows_ReturnsOriginalExceptionAndLaunchEvidence()
    {
        var gamePath = CreateGameDir(createExe: true);
        var exception = new InvalidOperationException("runtime unavailable");
        var service = CreateLaunchService(new StubLaunchRuntime(_ => throw exception));

        var result = await service.StartAsync(ReadySnapshot(gamePath,
            runtimeSettings: new GameRuntimeSettings { Runner = "umu" }));

        var failure = Assert.IsType<GameLaunchResult.RuntimeThrew>(result);
        Assert.Same(exception, failure.Exception);
        Assert.Equal("umu", failure.PreferredRunnerId);
        Assert.Equal(Path.Combine(gamePath, "BlueArchive.exe"), failure.Request.ExecutablePath);
        Assert.Equal(gamePath, failure.Request.WorkingDirectory);
        Assert.Equal(ManifestValidationStatus.Skipped, failure.Validation.Status);
    }

    [Fact]
    public async Task StartAsync_WhenTheEnvironmentPrecheckBlocks_ReturnsTheLocalizedFinding()
    {
        var localizer = new LocalizationService();
        const string prefix = "/home/user/pfx";
        var failure = new GameEnvironmentFailure(CompatibilityFindingCode.PrefixNotWritable, prefix);
        var service = CreateLaunchService(new StubLaunchRuntime(request => new GameRuntimeLaunchResult(
            false, "umu", null,
            new GameRuntimeDiagnosticSnapshot("umu", "1.0.0", "/usr/bin/umu-run", prefix, "auto", request.GameId, request.ExecutablePath, request.WorkingDirectory),
            [], Failure: GameRuntimeLaunchFailure.EnvironmentPrecheckFailed, EnvironmentFailures: [failure])));

        var result = await service.StartAsync(ReadySnapshot(CreateGameDir(createExe: true)));
        Assert.False(result.Success);
        var completed = Assert.IsType<GameLaunchResult.RuntimeCompleted>(result);
        Assert.Equal(failure, Assert.Single(completed.Outcome.EnvironmentFailures!));
        var feedback = new GameLaunchResultFormatter(localizer).Format(result);
        Assert.Equal(localizer.F(LocalizationKeys.GameRuntimeEnvironmentPrefixNotWritable, prefix), feedback.Message);
        Assert.Equal(feedback.Message, feedback.LaunchCheck);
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

        var result = await CreateLaunchService().StartAsync(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready,
            LocalGame = localGame,
            Settings = new LauncherSettings { LaunchCheckMode = LaunchCheckModes.None }
        });
        foreach (var process in Process.GetProcessesByName(executableName))
            using (process) await process.WaitForExitAsync();

        Assert.True(result.Success);
        Assert.Equal(ManifestValidationStatus.Skipped, Assert.IsType<GameLaunchResult.RuntimeCompleted>(result).Validation.Status);
    }

    [Fact]
    public async Task ValidateAsync_WhenInstallationStateIsCorrupted_AllowsDirectoryUninstall()
    {
        var gamePath = CreateGameDir();
        await File.WriteAllTextAsync(Path.Combine(gamePath, "manifest.json"), "{}");
        var result = await CreateUninstallService().ValidateAsync(gamePath);
        Assert.IsType<GameUninstallResult.Validated>(result);
    }

    [Fact]
    public async Task ValidateAsync_WhenGamePathIsProtectedOrDriveRoot_BlocksUninstall()
    {
        var service = CreateUninstallService();

        foreach (var path in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Path.GetPathRoot(Path.GetTempPath()) })
        {
            Assert.False(string.IsNullOrWhiteSpace(path));
            var result = await service.ValidateAsync(path!);
            Assert.Equal(new GameUninstallResult.PathProtected(path!), result);
        }
    }

    [Fact]
    public async Task ValidateAsync_WhenGameIsRunning_BlocksUninstall()
    {
        var gamePath = CreateGameDir();
        var localGame = await new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan).CommitAsync(
            gamePath, new LocalInstallationStateCommit("1.0.0", "manifest.json", "BlueArchive", [], []));
        Assert.Equal(LocalInstallationStateKind.Valid, localGame.Kind);
        var result = await CreateUninstallService(tracker: TestGameProcessTracker.Running("BlueArchive")).ValidateAsync(gamePath);

        var blocked = Assert.IsType<GameUninstallResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
    }

    [Fact]
    public async Task ValidateAsync_WhenGamePathDoesNotExist_BlocksUninstall()
    {
        var missingPath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        var result = await CreateUninstallService().ValidateAsync(missingPath);
        Assert.Equal(new GameUninstallResult.PathMissing(missingPath), result);
    }

    [Fact]
    public async Task ValidateAsync_WhenGameDirectoryNameIsInvalid_BlocksUninstall()
    {
        var result = await CreateUninstallService().ValidateAsync(CreateGameDir("WrongFolder"));
        Assert.Equal(new GameUninstallResult.InvalidDirectoryName("BlueArchive_JP"), result);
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
        Assert.IsType<GameUninstallResult.Validated>(result);
    }

    [Theory]
    [InlineData(UninstallScope.GameDirectory)]
    [InlineData(UninstallScope.GameDirectoryAndManagedCompatibility)]
    public async Task UninstallAsync_WithOnlyCoreRegistrations_RemovesConfirmedTargetsAndResumeMarkers(UninstallScope scope)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGameProcessTracker>(TestGameProcessTracker.None());
        services.AddLauncherCore(new LauncherBuildIdentity("1.0.0", "test", "", "Debug"), tempDir.DataRoot,
            LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe);
        await using var provider = services.BuildServiceProvider();
        var gamePath = CreateGameDir();
        var store = provider.GetRequiredService<ILocalInstallationStateStore>();
        var local = await store.CommitAsync(gamePath, new LocalInstallationStateCommit(
            "1.0.0", "manifest.json", "BlueArchive", [], []));
        Assert.Equal(LocalInstallationStateKind.Valid, local.Kind);
        await File.WriteAllTextAsync(Path.Combine(gamePath, "user-file.bin"), "game data");
        var paths = provider.GetRequiredService<GameCompatibilityPaths>();
        var managed = paths.GetDefaultGameCompatibilityRoot(LauncherProfiles.BlueArchiveJapan.RuntimeId);
        Directory.CreateDirectory(managed);
        await File.WriteAllTextAsync(Path.Combine(managed, "prefix.bin"), "wine");
        var custom = Directory.CreateDirectory(tempDir.Sub("custom-prefix")).FullName;
        var snapshot = ReadySnapshot(gamePath, runtimeSettings: new GameRuntimeSettings { PrefixPath = custom });
        var checkpoint = provider.GetRequiredService<DownloadCheckpointStore>();
        await checkpoint.SaveAsync(new DownloadTaskState { GamePath = gamePath, Version = "1.0.0" });
        await File.WriteAllTextAsync(tempDir.DataRoot.DownloadStatePath + ".tmp", "{}");

        var uninstall = provider.GetRequiredService<IGameUninstallService>();
        Assert.IsType<GameUninstallResult.Validated>(await uninstall.ValidateAsync(gamePath));
        var footprint = await uninstall.MeasureFootprintAsync(snapshot);
        Assert.Equal(4, footprint.PrefixBytes);
        Assert.Equal(custom, footprint.KeptPrefixPath);
        Assert.Equal(custom, footprint.KeptPrefixWithCompatibilityPath);
        var attempt = GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Attempt;
        Assert.NotNull(attempt);
        var updates = new List<UninstallProgress>();

        var result = await uninstall.UninstallAsync(attempt, scope, updates.Add);

        var completed = Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.Equal(footprint.InstallDirectoryBytes + (scope == UninstallScope.GameDirectory ? 0 : 4),
            completed.Removal.RemovedBytes);
        Assert.Empty(completed.Removal.Leftovers);
        Assert.Equal(custom, completed.KeptPrefixPath);
        Assert.True(Directory.Exists(custom));
        Assert.False(Directory.Exists(gamePath));
        Assert.Equal(scope == UninstallScope.GameDirectory, Directory.Exists(managed));
        Assert.False(File.Exists(tempDir.DataRoot.DownloadStatePath));
        Assert.False(File.Exists(tempDir.DataRoot.DownloadStatePath + ".tmp"));
        Assert.Equal(UninstallStage.Scanning, updates[0].Stage);
        Assert.Equal(UninstallStage.Cleanup, updates[^1].Stage);
        Assert.Equal(100, updates[^1].Progress);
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
            new Crc64Service(), new DiskSpaceService(), new LocalDiagnostics(),
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan), TestGameProcessTracker.None(),
            new DownloadCheckpointStore(tempDir.DataRoot));

        var result = await service.RepairAsync(new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.NotInstalled }, _ => { });
        Assert.False(result.Success);
        Assert.Equal(new GameDownloadResult.Rejected(GameOperation.Repair), result);
    }

    [Fact]
    public async Task UninstallAsync_WhenNotInstalled_ReturnsInvalidState()
    {
        var result = await CreateUninstallService().UninstallAsync(
            new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.NotInstalled },
            UninstallScope.GameDirectory, _ => { });
        Assert.IsType<GameUninstallResult.Rejected>(result);
    }

    public void Dispose() => tempDir.Dispose();

    private sealed class StubLaunchRuntime(Func<GameLaunchRequest, GameRuntimeLaunchResult> launch) : IGameRuntime
    {
        public Task<GameRuntimeLaunchResult> LaunchAsync(GameLaunchRequest request, GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default) =>
            Task.FromResult(launch(request));

        public Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameRuntimeStatusEntry>>([]);
    }

    private sealed class FailingProcessLauncher : IProcessLauncher
    {
        public Process? Start(ProcessStartInfo startInfo) => throw new InvalidOperationException("umu failed to create a process.");
    }
}
