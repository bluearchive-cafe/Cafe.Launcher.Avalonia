using System.Diagnostics;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameRuntimeTests
{
    private static GameLaunchRequest CreateRequest() => new(
        LauncherProfiles.BlueArchiveJapan.RuntimeId,
        @"C:\Games\BlueArchive_JP\BlueArchive.exe",
        @"C:\Games\BlueArchive_JP", []);

    private static GameRunnerDefinition Def(string id, bool supported = true, string? exe = "umu-run",
        GameRuntimeEnvironmentStyle style = GameRuntimeEnvironmentStyle.Umu, string display = "UMU") =>
        new(id, supported, "Linux", display, exe, "--version", style);

    private static GameRunnerDefinition Umu() => Def("umu");
    private static GameRunnerDefinition Wine() => Def("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine");
    private static GameRunnerDefinition Native(bool supported = true) => Def("native", supported, null, GameRuntimeEnvironmentStyle.Native, "Native execution");

    private static GameRuntime CreateRuntime(
        IReadOnlyList<GameRunnerDefinition> definitions,
        IProcessLauncher launcher,
        Func<string, string?, string?>? locate = null,
        Func<string, string, TimeSpan, CancellationToken, Task<RuntimeProbeResult>>? probe = null,
        IGameProcessTracker? tracker = null,
        List<(string Name, string? Path)>? locateCalls = null,
        RunnerOutputCapture? capture = null,
        CompatibilityEnvironmentPrecheck? precheck = null,
        PrefixMetadataStore? metadata = null,
        GameCompatibilityPaths? compatibilityPaths = null) =>
        new(definitions, launcher, tracker ?? new RecordingProcessTracker(),
            compatibilityPaths ?? new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()),
            locate ?? ((name, explicitPath) => { locateCalls?.Add((name, explicitPath)); return explicitPath ?? $"/usr/bin/{name}"; }),
            probe ?? ((_, _, _, _) => Task.FromResult(RuntimeProbeResult.Success("9.0", 0, "", ""))),
            capture, precheck, metadata);

    [Theory]
    [InlineData(GameWindowModes.Windowed, true, true)]
    [InlineData(GameWindowModes.Default, true, false)]
    [InlineData(GameWindowModes.Windowed, false, false)]
    public async Task LaunchAsync_OnlyExplicitNativeModeUpdatesDeviceOption(string mode, bool native, bool change)
    {
        using var directory = TestDirectory.Create();
        var path = directory.Sub("DeviceOption");
        const string original = """{"ScreenModeType":0,"ScreenRatioType":3}""";
        await File.WriteAllTextAsync(path, original);
        var launcher = new RecordingProcessLauncher();
        var runtime = new GameRuntime([native ? Native() : Wine()], launcher, new RecordingProcessTracker(),
            new GameCompatibilityPaths(directory.DataRoot), (_, _) => "/usr/bin/wine",
            (_, _, _, _) => Task.FromResult(RuntimeProbeResult.Success("9.0", 0, "", "")))
        {
            DeviceOptionPath = path
        };
        var result = await runtime.LaunchAsync(CreateRequest() with { WindowMode = mode }, new GameRuntimeConfiguration());
        Assert.True(result.Success);
        Assert.Single(launcher.StartInfos);
        var text = await File.ReadAllTextAsync(path);
        if (!change) Assert.Equal(original, text);
        var json = System.Text.Json.Nodes.JsonNode.Parse(text)!;
        Assert.Equal(change ? 1 : 0, json["ScreenModeType"]!.GetValue<int>());
        Assert.Equal(3, json["ScreenRatioType"]!.GetValue<int>());
    }

    [Fact]
    public void FromSettings_MapsAllFieldsAndRunnerPinning()
    {
        var settings = new GameRuntimeSettings
        {
            Runner = GameRuntimeRunners.Auto, RunnerPath = "/opt/umu/bin/umu-run",
            PrefixPath = "/home/user/prefix", ProtonPath = "/home/user/proton", EnableMangoHud = true
        };
        var auto = GameRuntimeConfiguration.FromSettings(settings);
        Assert.Null(auto.PreferredRunnerId);
        Assert.Equal(settings.RunnerPath, auto.RunnerPath);
        Assert.Equal(settings.PrefixPath, auto.PrefixPath);
        Assert.Equal(settings.ProtonPath, auto.ProtonPath);
        Assert.True(auto.EnableMangoHud);

        var pinned = GameRuntimeConfiguration.FromSettings(new GameRuntimeSettings { Runner = GameRuntimeRunners.Wine });
        Assert.Equal(GameRuntimeRunners.Wine, pinned.PreferredRunnerId);
    }

    [Fact]
    public async Task LaunchAsync_WhenAvailabilityCheckThrows_ReturnsFailedResultWithException()
    {
        var runtime = CreateRuntime([Umu()], new RecordingProcessLauncher(), probe: (_, _, _, _) => throw new InvalidOperationException("probe boom"));
        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.AvailabilityCheckFailed, result.Failure);
        Assert.IsType<InvalidOperationException>(result.FailureException);
        Assert.Null(result.Process);
        Assert.Empty(result.Candidates);
    }

    [Fact]
    public async Task LaunchAsync_AutoMode_StartsFirstAvailableSupportedRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var result = await CreateRuntime([Native(supported: false), Umu(), Wine()], launcher).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        Assert.Equal("umu", result.RunnerId);
        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.Equal("/usr/bin/umu-run", startInfo.FileName);
        Assert.Equal("blue-archive-jp", startInfo.Environment["GAMEID"]);
    }

    [Fact]
    public async Task LaunchAsync_RedirectsRunnerOutputOnlyForCompatibilityRunnersWithCapture()
    {
        using var tempDir = TestDirectory.Create();
        var launcher = new RecordingProcessLauncher { FailStart = true };
        var runtime = CreateRuntime([Native(), Umu()], launcher, capture: new RunnerOutputCapture(tempDir.DataRoot));
        _ = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration { PreferredRunnerId = "native" });
        _ = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration { PreferredRunnerId = "umu" });

        Assert.Equal(2, launcher.StartInfos.Count);
        Assert.False(launcher.StartInfos[0].RedirectStandardOutput || launcher.StartInfos[0].RedirectStandardError);
        Assert.True(launcher.StartInfos[1].RedirectStandardOutput && launcher.StartInfos[1].RedirectStandardError);

        var noCaptureLauncher = new RecordingProcessLauncher();
        var noCapture = await CreateRuntime([Umu()], noCaptureLauncher, capture: null).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.True(noCapture.Success);
        var si = Assert.Single(noCaptureLauncher.StartInfos);
        Assert.False(si.RedirectStandardOutput || si.RedirectStandardError);
    }

    [Fact]
    public async Task LaunchAsync_WritesTheOwnershipMarkerIntoTheRunnerEnvironment()
    {
        var launcher = new RecordingProcessLauncher();
        var result = await CreateRuntime([Umu()], launcher).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.True(result.Success);
        Assert.Equal(LauncherProfiles.BlueArchiveJapan.RuntimeId, launcher.StartInfos[0].Environment[UnixGameProcessMatcher.OwnershipMarkerKey]);
    }

    [Fact]
    public async Task LaunchAsync_WhenTheRunnerWritesOutput_CapturesItUnderTheDataRoot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The output-producing runner stub uses /bin/sh.");
        using var tempDir = TestDirectory.Create();
        var capture = new RunnerOutputCapture(tempDir.DataRoot);
        var result = await CreateRuntime([Umu()], new ShellOutputLauncher(), capture: capture).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        await TestWait.UntilAsync(() => ReadIfAvailable(capture.FilePath).Contains("runner-stdout", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5), "The runner output capture never recorded the stub output.");
        Assert.Contains("runner-stderr", ReadIfAvailable(capture.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LaunchAsync_WithAnEnvironmentPrecheck_WritesTheReportBeforeStarting()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The stub runner definition is Linux-only, so the launch succeeds only there.");
        using var tempDir = TestDirectory.Create();
        var precheck = new CompatibilityEnvironmentPrecheck(tempDir.DataRoot);
        var result = await CreateRuntime([Umu()], new RecordingProcessLauncher(), precheck: precheck)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration { PrefixPath = Path.Combine(tempDir, "prefix") });

        Assert.True(result.Success);
        Assert.True(File.Exists(precheck.ReportPath));
    }

    [Fact]
    public async Task LaunchAsync_WhenTheEnvironmentPrecheckFindsABlocker_RefusesBeforeStarting()
    {
        using var tempDir = TestDirectory.Create();
        var blocker = Path.Combine(tempDir, "blocker");
        File.WriteAllText(blocker, "");
        var launcher = new RecordingProcessLauncher();
        var result = await CreateRuntime([Umu()], launcher, precheck: new CompatibilityEnvironmentPrecheck(tempDir.DataRoot))
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration { PrefixPath = Path.Combine(blocker, "prefix") });

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.EnvironmentPrecheckFailed, result.Failure);
        Assert.Contains(result.EnvironmentFailures!, f => f.Code == CompatibilityFindingCode.PrefixNotWritable);
        Assert.Empty(launcher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_WithPrefixMetadata_RecordsTheCombination()
    {
        using var tempDir = TestDirectory.Create();
        var metadata = new PrefixMetadataStore(tempDir.DataRoot);
        var result = await CreateRuntime([Umu()], new RecordingProcessLauncher(), metadata: metadata)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration { PrefixPath = Path.Combine(tempDir, "prefix") });
        Assert.True(result.Success);
        Assert.True(File.Exists(metadata.FilePath));
    }

    [Fact]
    public async Task LaunchAsync_AutoMode_DoesNotProbeFallbackAfterFirstAvailableRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Umu(), Wine()], launcher, probe: (exe, _, _, _) =>
            exe.EndsWith("wine", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Wine probe should not run after UMU is selected.")
                : Task.FromResult(RuntimeProbeResult.Success("9.0", 0, "", "")));

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.True(result.Success);
        Assert.Equal("umu", result.RunnerId);
        Assert.Single(launcher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_AutoMode_NoAvailableRunner_ReturnsNoRunnerSelectedWithCandidates()
    {
        var runtime = CreateRuntime([Umu(), Wine()], new RecordingProcessLauncher(),
            probe: (_, _, _, _) => Task.FromResult(new RuntimeProbeResult(RuntimeProbeFailureKind.NonZeroExit, ExitCode: 1)));

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, result.Failure);
        Assert.Null(result.Process);
        Assert.Equal(2, result.Candidates.Count);
        Assert.All(result.Candidates, c => Assert.Equal(GameRunnerAvailabilityStatus.Broken, c.Availability.Status));
    }

    [Fact]
    public async Task LaunchAsync_PreferredRunner_StartsPinnedHandlesUnavailableAndUnknown()
    {
        var launcher = new RecordingProcessLauncher();
        var ok = await CreateRuntime([Umu(), Wine()], launcher).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "wine"));
        Assert.True(ok.Success);
        Assert.Equal("wine", ok.RunnerId);
        Assert.Equal("/usr/bin/wine", Assert.Single(launcher.StartInfos).FileName);

        var unavailableLauncher = new RecordingProcessLauncher();
        var unavailable = await CreateRuntime([Wine()], unavailableLauncher,
            probe: (_, _, _, _) => Task.FromResult(new RuntimeProbeResult(RuntimeProbeFailureKind.TimedOut)))
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "wine"));
        Assert.False(unavailable.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, unavailable.Failure);
        Assert.Equal(GameRunnerAvailabilityStatus.Broken, Assert.Single(unavailable.Candidates).Availability.Status);
        Assert.Empty(unavailableLauncher.StartInfos);

        var unknownLauncher = new RecordingProcessLauncher();
        var unknown = await CreateRuntime([Umu()], unknownLauncher).LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "crossover"));
        Assert.False(unknown.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, unknown.Failure);
        Assert.Empty(unknown.Candidates);
        Assert.Empty(unknownLauncher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_CustomRunnerPath_IgnoredInAutoModeAndScopedWhenPinned()
    {
        var autoCalls = new List<(string, string?)>();
        await CreateRuntime([Umu(), Wine()], new RecordingProcessLauncher(), locateCalls: autoCalls)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(RunnerPath: "/opt/wine/bin/wine"));
        Assert.Equal(2, autoCalls.Count);
        Assert.All(autoCalls, c => Assert.Null(c.Item2));

        var pinnedLauncher = new RecordingProcessLauncher();
        var pinnedCalls = new List<(string, string?)>();
        await CreateRuntime([Umu(), Wine()], pinnedLauncher, locateCalls: pinnedCalls)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "umu", RunnerPath: "/opt/umu/bin/umu-run"));
        Assert.Equal("/opt/umu/bin/umu-run", Assert.Single(pinnedLauncher.StartInfos).FileName);
        Assert.Equal(2, pinnedCalls.Count);
        Assert.All(pinnedCalls, c => { Assert.Equal("umu-run", c.Item1); Assert.Equal("/opt/umu/bin/umu-run", c.Item2); });
    }

    [Fact]
    public async Task GetStatusesAsync_ReturnsOrderScopesCustomPathAndReportsMissingExecutable()
    {
        var entries = await CreateRuntime([Umu(), Wine()], new RecordingProcessLauncher()).GetStatusesAsync(new GameRuntimeConfiguration());
        Assert.Equal(["umu", "wine"], entries.Select(e => e.RunnerId));
        Assert.All(entries, e => Assert.True(e.Availability.Available));

        var locateCalls = new List<(string, string?)>();
        var scoped = await CreateRuntime([Umu(), Wine()], new RecordingProcessLauncher(), locateCalls: locateCalls)
            .GetStatusesAsync(new GameRuntimeConfiguration(PreferredRunnerId: "wine", RunnerPath: "/opt/wine/bin/wine"));
        Assert.Equal(["umu", "wine"], scoped.Select(e => e.RunnerId));
        Assert.Equal([("umu-run", (string?)null), ("wine", "/opt/wine/bin/wine")], locateCalls);

        var missing = Assert.Single(await CreateRuntime([Wine()], new RecordingProcessLauncher(), locate: (_, _) => null)
            .GetStatusesAsync(new GameRuntimeConfiguration()));
        Assert.Equal(GameRunnerAvailabilityStatus.NotFound, missing.Availability.Status);
        Assert.Contains("wine was not found on PATH.", missing.Availability.Message);
    }

    [Fact]
    public async Task LaunchAsync_EnvironmentStyles_ConfigurePrefixProtonAndNativeExecution()
    {
        var request = CreateRequest();
        var wineLauncher = new RecordingProcessLauncher();
        await CreateRuntime([Wine()], wineLauncher).LaunchAsync(request, new GameRuntimeConfiguration());
        Assert.Equal(new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(request.GameId, "wine"),
            Assert.Single(wineLauncher.StartInfos).Environment["WINEPREFIX"]);

        var customPrefixLauncher = new RecordingProcessLauncher();
        await CreateRuntime([Wine()], customPrefixLauncher).LaunchAsync(request, new GameRuntimeConfiguration(PrefixPath: "/home/user/prefix"));
        Assert.Equal("/home/user/prefix", Assert.Single(customPrefixLauncher.StartInfos).Environment["WINEPREFIX"]);

        var umuLauncher = new RecordingProcessLauncher();
        await CreateRuntime([Umu()], umuLauncher).LaunchAsync(request, new GameRuntimeConfiguration(ProtonPath: "/usr/lib/proton"));
        var umuStart = Assert.Single(umuLauncher.StartInfos);
        Assert.Equal("blue-archive-jp", umuStart.Environment["GAMEID"]);
        Assert.Equal("/usr/lib/proton", umuStart.Environment["PROTONPATH"]);

        var nativeLauncher = new RecordingProcessLauncher();
        var nativeResult = await CreateRuntime([Native()], nativeLauncher).LaunchAsync(request, new GameRuntimeConfiguration());
        var nativeStart = Assert.Single(nativeLauncher.StartInfos);
        Assert.Equal(@"C:\Games\BlueArchive_JP\BlueArchive.exe", nativeStart.FileName);
        Assert.False(nativeStart.Environment.ContainsKey("WINEPREFIX"));
        Assert.Empty(nativeStart.ArgumentList);
        Assert.Null(nativeResult.Diagnostic.PrefixPath);
    }

    [Theory]
    [InlineData(GameRuntimeEnvironmentStyle.Umu, true)]
    [InlineData(GameRuntimeEnvironmentStyle.Wine, true)]
    [InlineData(GameRuntimeEnvironmentStyle.Umu, false)]
    [InlineData(GameRuntimeEnvironmentStyle.Wine, false)]
    [InlineData(GameRuntimeEnvironmentStyle.Native, true)]
    public async Task LaunchAsync_MangoHud_OnlyEnablesForLinuxCompatibilityLaunches(GameRuntimeEnvironmentStyle style, bool enabled)
    {
        var inherited = Environment.GetEnvironmentVariable("MANGOHUD");
        var launcher = new RecordingProcessLauncher();
        var exe = style == GameRuntimeEnvironmentStyle.Native ? null : "runner";
        var result = await CreateRuntime([Def("test", exe: exe, style: style)], launcher)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(EnableMangoHud: enabled));

        Assert.True(result.Success);
        var startInfo = Assert.Single(launcher.StartInfos);
        startInfo.Environment.TryGetValue("MANGOHUD", out var actual);
        Assert.Equal(OperatingSystem.IsLinux() && style != GameRuntimeEnvironmentStyle.Native && enabled ? "1" : inherited, actual);
        Assert.Equal(inherited, Environment.GetEnvironmentVariable("MANGOHUD"));
        Assert.Equal(exe is null ? CreateRequest().ExecutablePath : "/usr/bin/runner", startInfo.FileName);
    }

    [Fact]
    public async Task LaunchAsync_WhenStartFailsOrSucceeds_ReturnsDiagnosticAndTracksProcess()
    {
        var failed = await CreateRuntime([Umu()], new RecordingProcessLauncher { FailStart = true })
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.False(failed.Success);
        Assert.Equal(GameRuntimeLaunchFailure.StartFailed, failed.Failure);
        Assert.NotNull(failed.FailureException);
        Assert.Equal("umu", failed.Diagnostic.RunnerId);
        Assert.Equal("auto", failed.Diagnostic.ProtonPath);
        Assert.Equal(new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(LauncherProfiles.BlueArchiveJapan.RuntimeId, "umu"),
            failed.Diagnostic.PrefixPath);

        var tracker = new RecordingProcessTracker();
        var ok = await CreateRuntime([Umu()], new RecordingProcessLauncher(), tracker: tracker)
            .LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());
        Assert.True(ok.Success);
        Assert.Equal(1, tracker.RegisterCount);
        Assert.Equal("umu", ok.Process!.RunnerId);
        Assert.Equal("umu", tracker.LastRegisteredRunnerId);
    }

    private static string ReadIfAvailable(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private sealed class ShellOutputLauncher : IProcessLauncher
    {
        public Process? Start(ProcessStartInfo startInfo)
        {
            var shell = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            shell.ArgumentList.Add("-c");
            shell.ArgumentList.Add("echo runner-stdout; echo runner-stderr >&2");
            return Process.Start(shell);
        }
    }

    private sealed class RecordingProcessLauncher : IProcessLauncher
    {
        public List<ProcessStartInfo> StartInfos { get; } = [];
        public bool FailStart { get; set; }
        public Process? Start(ProcessStartInfo startInfo) { StartInfos.Add(startInfo); return FailStart ? null : new Process { StartInfo = startInfo }; }
    }

    private sealed class RecordingProcessTracker : IGameProcessTracker
    {
        public int RegisterCount { get; private set; }
        public string? LastRegisteredRunnerId { get; private set; }
        public void Register(GameProcess process) { RegisterCount++; LastRegisteredRunnerId = process.RunnerId; }
        public bool HasLiveTrackedProcess => false;
        public GameLaunchExitInfo? LastExit => null;
        public event Action? TrackedProcessExited;
        public void RaiseExited() => TrackedProcessExited?.Invoke();
        public Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(RunningGameQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<GameProcessTerminationResult> TerminateGameProcessesAsync(RunningGameQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []));
    }
}
