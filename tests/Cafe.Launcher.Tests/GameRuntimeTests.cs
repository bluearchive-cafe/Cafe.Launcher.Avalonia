using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services.GameRuntime;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class GameRuntimeTests
{
    private static GameLaunchRequest CreateRequest() => new(
        GameId: LauncherProfiles.BlueArchiveJapan.RuntimeId,
        ExecutablePath: @"C:\Games\BlueArchive_JP\BlueArchive.exe",
        WorkingDirectory: @"C:\Games\BlueArchive_JP",
        Arguments: []);

    private static GameRunnerDefinition Definition(
        string id,
        bool supported = true,
        string? executableName = "umu-run",
        GameRuntimeEnvironmentStyle style = GameRuntimeEnvironmentStyle.Umu,
        string displayName = "UMU") =>
        new(
            id,
            supported,
            "Linux",
            displayName,
            executableName,
            "--version",
            style);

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
        GameCompatibilityPaths? compatibilityPaths = null)
    {
        return new GameRuntime(
            definitions,
            launcher,
            tracker ?? new RecordingProcessTracker(),
            compatibilityPaths ?? new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()),
            locate ?? ((name, explicitPath) =>
            {
                locateCalls?.Add((name, explicitPath));
                return explicitPath ?? $"/usr/bin/{name}";
            }),
            probe ?? ((_, _, _, _) =>
                Task.FromResult(RuntimeProbeResult.Success("9.0", 0, "", ""))),
            capture,
            precheck,
            metadata);
    }

    [Fact]
    public void FromSettings_WhenAutoRunnerSelected_MapsAllFieldsAndLeavesRunnerUnpinned()
    {
        var settings = new GameRuntimeSettings
        {
            Runner = GameRuntimeRunners.Auto,
            RunnerPath = "/opt/umu/bin/umu-run",
            PrefixPath = "/home/user/prefix",
            ProtonPath = "/home/user/proton",
            EnableMangoHud = true
        };

        var configuration = GameRuntimeConfiguration.FromSettings(settings);

        Assert.Null(configuration.PreferredRunnerId);
        Assert.Equal(settings.RunnerPath, configuration.RunnerPath);
        Assert.Equal(settings.PrefixPath, configuration.PrefixPath);
        Assert.Equal(settings.ProtonPath, configuration.ProtonPath);
        Assert.True(configuration.EnableMangoHud);
    }

    [Fact]
    public void FromSettings_WhenRunnerIsPinned_PreservesItsIdentifier()
    {
        var configuration = GameRuntimeConfiguration.FromSettings(new GameRuntimeSettings
        {
            Runner = GameRuntimeRunners.Wine
        });

        Assert.Equal(GameRuntimeRunners.Wine, configuration.PreferredRunnerId);
    }

    [Fact]
    public async Task LaunchAsync_WhenAvailabilityCheckThrows_ReturnsFailedResultWithException()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("umu")],
            launcher,
            probe: (_, _, _, _) => throw new InvalidOperationException("probe boom"));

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
        var runtime = CreateRuntime(
            [
                Definition("native", false, null, GameRuntimeEnvironmentStyle.Native, "Native execution"),
                Definition("umu"),
                Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")
            ],
            launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        Assert.Equal("umu", result.RunnerId);
        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.Equal("/usr/bin/umu-run", startInfo.FileName);
        Assert.Equal("blue-archive-jp", startInfo.Environment["GAMEID"]);
    }

    [Fact]
    public async Task LaunchAsync_RedirectsRunnerOutputOnlyForCompatibilityRunners()
    {
        using var tempDir = TestDirectory.Create();
        // RecordingProcessLauncher 返回未启动的假 Process，读取其 StandardOutput 会抛
        // InvalidOperationException；此处只验证 BuildStartInfo 对 Native 与兼容运行器的重定向策略。
        var launcher = new RecordingProcessLauncher { FailStart = true };
        var runtime = CreateRuntime(
            [
                Definition("native", true, null, GameRuntimeEnvironmentStyle.Native, "Native execution"),
                Definition("umu")
            ],
            launcher,
            capture: new RunnerOutputCapture(tempDir.DataRoot));

        _ = await runtime.LaunchAsync(
            CreateRequest(),
            new GameRuntimeConfiguration { PreferredRunnerId = "native" });
        _ = await runtime.LaunchAsync(
            CreateRequest(),
            new GameRuntimeConfiguration { PreferredRunnerId = "umu" });

        Assert.Equal(2, launcher.StartInfos.Count);
        Assert.False(launcher.StartInfos[0].RedirectStandardOutput);
        Assert.False(launcher.StartInfos[0].RedirectStandardError);
        Assert.True(launcher.StartInfos[1].RedirectStandardOutput);
        Assert.True(launcher.StartInfos[1].RedirectStandardError);
    }

    [Fact]
    public async Task LaunchAsync_WithoutRunnerOutputCapture_DoesNotRedirectCompatibilityRunnerOutput()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("umu")], launcher, capture: null);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.False(startInfo.RedirectStandardOutput);
        Assert.False(startInfo.RedirectStandardError);
    }

    [Fact]
    public async Task LaunchAsync_WritesTheOwnershipMarkerIntoTheRunnerEnvironment()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("umu")], launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        Assert.Equal(
            LauncherProfiles.BlueArchiveJapan.RuntimeId,
            launcher.StartInfos[0].Environment[UnixGameProcessMatcher.OwnershipMarkerKey]);
    }

    [Fact]
    public async Task LaunchAsync_WhenTheRunnerWritesOutput_CapturesItUnderTheDataRoot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The output-producing runner stub uses /bin/sh.");
        using var tempDir = TestDirectory.Create();
        var capture = new RunnerOutputCapture(tempDir.DataRoot);
        var runtime = CreateRuntime([Definition("umu")], new ShellOutputLauncher(), capture: capture);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        await TestWait.UntilAsync(
            () => ReadIfAvailable(capture.FilePath).Contains("runner-stdout", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5),
            "The runner output capture never recorded the stub output.");
        Assert.Contains("runner-stderr", ReadIfAvailable(capture.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LaunchAsync_WithAnEnvironmentPrecheck_WritesTheReportBeforeStarting()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "The stub runner definition is Linux-only, so the launch succeeds only there.");

        using var tempDir = TestDirectory.Create();
        var precheck = new CompatibilityEnvironmentPrecheck(tempDir.DataRoot);
        var runtime = CreateRuntime(
            [Definition("umu")],
            new RecordingProcessLauncher(),
            precheck: precheck);
        var configuration = new GameRuntimeConfiguration { PrefixPath = Path.Combine(tempDir, "prefix") };

        var result = await runtime.LaunchAsync(CreateRequest(), configuration);

        Assert.True(result.Success);
        Assert.True(File.Exists(precheck.ReportPath));
    }

    [Fact]
    public async Task LaunchAsync_WhenTheEnvironmentPrecheckFindsABlocker_RefusesBeforeStarting()
    {
        using var tempDir = TestDirectory.Create();
        var blocker = Path.Combine(tempDir, "blocker");
        File.WriteAllText(blocker, "");
        var precheck = new CompatibilityEnvironmentPrecheck(tempDir.DataRoot);
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("umu")], launcher, precheck: precheck);
        var configuration = new GameRuntimeConfiguration { PrefixPath = Path.Combine(blocker, "prefix") };

        var result = await runtime.LaunchAsync(CreateRequest(), configuration);

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.EnvironmentPrecheckFailed, result.Failure);
        Assert.NotNull(result.EnvironmentFailures);
        Assert.Contains(
            result.EnvironmentFailures,
            failure => failure.Code == CompatibilityFindingCode.PrefixNotWritable);
        Assert.Empty(launcher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_WithPrefixMetadata_RecordsTheCombination()
    {
        using var tempDir = TestDirectory.Create();
        var metadata = new PrefixMetadataStore(tempDir.DataRoot);
        var runtime = CreateRuntime(
            [Definition("umu")],
            new RecordingProcessLauncher(),
            metadata: metadata);
        var configuration = new GameRuntimeConfiguration { PrefixPath = Path.Combine(tempDir, "prefix") };

        var result = await runtime.LaunchAsync(CreateRequest(), configuration);

        Assert.True(result.Success);
        Assert.True(File.Exists(metadata.FilePath));
    }

    [Fact]
    public async Task LaunchAsync_AutoMode_DoesNotProbeFallbackAfterFirstAvailableRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            probe: (executablePath, _, _, _) => executablePath.EndsWith("wine", StringComparison.Ordinal)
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
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            probe: (_, _, _, _) => Task.FromResult(new RuntimeProbeResult(
                RuntimeProbeFailureKind.NonZeroExit,
                ExitCode: 1)));

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, result.Failure);
        Assert.Null(result.Process);
        Assert.Equal(2, result.Candidates.Count);
        Assert.All(result.Candidates, candidate => Assert.Equal(GameRunnerAvailabilityStatus.Broken, candidate.Availability.Status));
    }

    [Fact]
    public async Task LaunchAsync_WithPreferredRunner_StartsOnlyThatRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "wine"));

        Assert.True(result.Success);
        Assert.Equal("wine", result.RunnerId);
        Assert.Equal("/usr/bin/wine", Assert.Single(launcher.StartInfos).FileName);
    }

    [Fact]
    public async Task LaunchAsync_WithUnavailablePreferredRunner_ReturnsNoRunnerSelected()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            probe: (_, _, _, _) => Task.FromResult(new RuntimeProbeResult(RuntimeProbeFailureKind.TimedOut)));

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "wine"));

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, result.Failure);
        Assert.Single(result.Candidates);
        Assert.Equal(GameRunnerAvailabilityStatus.Broken, result.Candidates[0].Availability.Status);
        Assert.Empty(launcher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_WithUnknownPreferredRunner_ReturnsEmptyCandidates()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("umu")], launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration(PreferredRunnerId: "crossover"));

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.NoRunnerSelected, result.Failure);
        Assert.Empty(result.Candidates);
        Assert.Empty(launcher.StartInfos);
    }

    [Fact]
    public async Task LaunchAsync_AutoMode_IgnoresSharedCustomRunnerPathForEveryRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var locateCalls = new List<(string, string?)>();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            locateCalls: locateCalls);
        var configuration = new GameRuntimeConfiguration(RunnerPath: "/opt/wine/bin/wine");

        await runtime.LaunchAsync(CreateRequest(), configuration);

        // Auto mode clears the shared custom path for the selected runner's
        // availability check and start; fallback runners are not probed after
        // the first usable runner is selected.
        Assert.Equal(2, locateCalls.Count);
        Assert.All(locateCalls, call => Assert.Null(call.Item2));
    }

    [Fact]
    public async Task LaunchAsync_WithPreferredRunner_AppliesCustomPathOnlyToThatRunner()
    {
        var launcher = new RecordingProcessLauncher();
        var locateCalls = new List<(string, string?)>();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            locateCalls: locateCalls);
        var configuration = new GameRuntimeConfiguration(
            PreferredRunnerId: "umu",
            RunnerPath: "/opt/umu/bin/umu-run");

        await runtime.LaunchAsync(CreateRequest(), configuration);

        Assert.True(launcher.StartInfos.Count == 1);
        Assert.Equal("/opt/umu/bin/umu-run", Assert.Single(launcher.StartInfos).FileName);
        // Availability check and start both use the pinned runner's custom path.
        Assert.Equal(2, locateCalls.Count);
        Assert.All(locateCalls, call =>
        {
            Assert.Equal("umu-run", call.Item1);
            Assert.Equal("/opt/umu/bin/umu-run", call.Item2);
        });
    }

    [Fact]
    public async Task GetStatusesAsync_ReturnsEntriesInRegistrationOrder()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher);

        var entries = await runtime.GetStatusesAsync(new GameRuntimeConfiguration());

        Assert.Collection(
            entries,
            entry => Assert.Equal("umu", entry.RunnerId),
            entry => Assert.Equal("wine", entry.RunnerId));
        Assert.All(entries, entry => Assert.True(entry.Availability.Available));
    }

    [Fact]
    public async Task GetStatusesAsync_WithPreferredRunner_ChecksEveryRunnerAndScopesCustomPath()
    {
        var launcher = new RecordingProcessLauncher();
        var locateCalls = new List<(string, string?)>();
        var runtime = CreateRuntime(
            [Definition("umu"), Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            locateCalls: locateCalls);

        var entries = await runtime.GetStatusesAsync(new GameRuntimeConfiguration(
            PreferredRunnerId: "wine",
            RunnerPath: "/opt/wine/bin/wine"));

        Assert.Collection(
            entries,
            entry => Assert.Equal("umu", entry.RunnerId),
            entry => Assert.Equal("wine", entry.RunnerId));
        Assert.Collection(
            locateCalls,
            call =>
            {
                Assert.Equal("umu-run", call.Item1);
                Assert.Null(call.Item2);
            },
            call =>
            {
                Assert.Equal("wine", call.Item1);
                Assert.Equal("/opt/wine/bin/wine", call.Item2);
            });
    }

    [Fact]
    public async Task GetStatusesAsync_WhenExecutableMissing_ReportsNotFoundWithConfiguredPath()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")],
            launcher,
            locate: (_, _) => null);

        var entries = await runtime.GetStatusesAsync(new GameRuntimeConfiguration());

        var entry = Assert.Single(entries);
        Assert.Equal(GameRunnerAvailabilityStatus.NotFound, entry.Availability.Status);
        Assert.Contains("wine was not found on PATH.", entry.Availability.Message);
    }

    [Fact]
    public async Task LaunchAsync_WineStyle_AppliesEffectivePrefix()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")], launcher);
        var request = CreateRequest();

        await runtime.LaunchAsync(request, new GameRuntimeConfiguration());

        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.Equal(
            new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(request.GameId, "wine"),
            startInfo.Environment["WINEPREFIX"]);
    }

    [Fact]
    public async Task LaunchAsync_WineStyle_ConfiguredPrefixWins()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("wine", true, "wine", GameRuntimeEnvironmentStyle.Wine, "Wine")], launcher);

        await runtime.LaunchAsync(
            CreateRequest(),
            new GameRuntimeConfiguration(PrefixPath: "/home/user/prefix"));

        Assert.Equal(
            "/home/user/prefix",
            Assert.Single(launcher.StartInfos).Environment["WINEPREFIX"]);
    }

    [Fact]
    public async Task LaunchAsync_UmuStyle_SetsGameIdAndOptionalProtonPath()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime([Definition("umu")], launcher);

        await runtime.LaunchAsync(
            CreateRequest(),
            new GameRuntimeConfiguration(ProtonPath: "/usr/lib/proton"));

        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.Equal("blue-archive-jp", startInfo.Environment["GAMEID"]);
        Assert.Equal("/usr/lib/proton", startInfo.Environment["PROTONPATH"]);
    }

    [Theory]
    [InlineData(GameRuntimeEnvironmentStyle.Umu, true)]
    [InlineData(GameRuntimeEnvironmentStyle.Wine, true)]
    [InlineData(GameRuntimeEnvironmentStyle.Umu, false)]
    [InlineData(GameRuntimeEnvironmentStyle.Wine, false)]
    [InlineData(GameRuntimeEnvironmentStyle.Native, true)]
    public async Task LaunchAsync_MangoHud_OnlyEnablesForLinuxCompatibilityLaunches(
        GameRuntimeEnvironmentStyle style,
        bool enabled)
    {
        var inheritedValue = Environment.GetEnvironmentVariable("MANGOHUD");
        var launcher = new RecordingProcessLauncher();
        var executableName = style == GameRuntimeEnvironmentStyle.Native ? null : "runner";
        var runtime = CreateRuntime([Definition("test", executableName: executableName, style: style)], launcher);

        var result = await runtime.LaunchAsync(
            CreateRequest(), new GameRuntimeConfiguration(EnableMangoHud: enabled));

        Assert.True(result.Success);
        var startInfo = Assert.Single(launcher.StartInfos);
        startInfo.Environment.TryGetValue("MANGOHUD", out var actual);
        var expected = OperatingSystem.IsLinux() && style != GameRuntimeEnvironmentStyle.Native && enabled
            ? "1"
            : inheritedValue;
        Assert.Equal(expected, actual);
        Assert.Equal(inheritedValue, Environment.GetEnvironmentVariable("MANGOHUD"));
        Assert.Equal(executableName is null ? CreateRequest().ExecutablePath : "/usr/bin/runner", startInfo.FileName);
    }

    [Fact]
    public async Task LaunchAsync_Native_StartsGameExecutableDirectly()
    {
        var launcher = new RecordingProcessLauncher();
        var runtime = CreateRuntime(
            [Definition("native", supported: true, executableName: null, GameRuntimeEnvironmentStyle.Native, "Native execution")],
            launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        var startInfo = Assert.Single(launcher.StartInfos);
        Assert.Equal(@"C:\Games\BlueArchive_JP\BlueArchive.exe", startInfo.FileName);
        Assert.False(startInfo.Environment.ContainsKey("WINEPREFIX"));
        Assert.Empty(startInfo.ArgumentList);
        Assert.Null(result.Diagnostic.PrefixPath);
    }

    [Fact]
    public async Task LaunchAsync_WhenStartFails_ReturnsStartFailedWithDiagnostic()
    {
        var launcher = new RecordingProcessLauncher { FailStart = true };
        var runtime = CreateRuntime([Definition("umu")], launcher);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.False(result.Success);
        Assert.Equal(GameRuntimeLaunchFailure.StartFailed, result.Failure);
        Assert.NotNull(result.FailureException);
        Assert.Equal("umu", result.Diagnostic.RunnerId);
        Assert.Equal("auto", result.Diagnostic.ProtonPath);
        Assert.Equal(
            new GameCompatibilityPaths(TestDataRoot.ForCurrentProcess()).GetDefaultPrefixPath(LauncherProfiles.BlueArchiveJapan.RuntimeId, "umu"),
            result.Diagnostic.PrefixPath);
    }

    [Fact]
    public async Task LaunchAsync_AfterSuccessfulStart_RegistersProcessWithTracker()
    {
        var launcher = new RecordingProcessLauncher();
        var tracker = new RecordingProcessTracker();
        var runtime = CreateRuntime([Definition("umu")], launcher, tracker: tracker);

        var result = await runtime.LaunchAsync(CreateRequest(), new GameRuntimeConfiguration());

        Assert.True(result.Success);
        Assert.Equal(1, tracker.RegisterCount);
        Assert.Equal("umu", result.Process!.RunnerId);
        Assert.Equal("umu", tracker.LastRegisteredRunnerId);
    }

    private static string ReadIfAvailable(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Starts a real shell that writes to both streams, to drive the capture end-to-end.</summary>
    private sealed class ShellOutputLauncher : IProcessLauncher
    {
        public Process? Start(ProcessStartInfo startInfo)
        {
            var shell = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            shell.ArgumentList.Add("-c");
            shell.ArgumentList.Add("echo runner-stdout; echo runner-stderr >&2");
            return Process.Start(shell);
        }
    }

    private sealed class RecordingProcessLauncher : IProcessLauncher
    {
        public List<ProcessStartInfo> StartInfos { get; } = [];
        public bool FailStart { get; set; }

        public Process? Start(ProcessStartInfo startInfo)
        {
            StartInfos.Add(startInfo);
            return FailStart ? null : new Process { StartInfo = startInfo };
        }
    }

    private sealed class RecordingProcessTracker : IGameProcessTracker
    {
        public int RegisterCount { get; private set; }
        public string? LastRegisteredRunnerId { get; private set; }

        public void Register(GameProcess process)
        {
            RegisterCount++;
            LastRegisteredRunnerId = process.RunnerId;
        }

        public bool HasLiveTrackedProcess => false;
        public GameLaunchExitInfo? LastExit => null;
        public event Action? TrackedProcessExited;

        public void RaiseExited() => TrackedProcessExited?.Invoke();

        public Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
            RunningGameQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
            RunningGameQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []));
    }
}
