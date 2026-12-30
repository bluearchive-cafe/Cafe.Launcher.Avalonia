using System.ComponentModel;
using System.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameProcessTrackerTests
{
    private static readonly IReadOnlyList<string> KnownNames =
        GameProcessNames.FromLaunchConfiguration("xldr_BlueArchiveOnline_JP_loader_x64", ["BlueArchive.exe"]);

    private static readonly RunningGameQuery Query = new(KnownNames);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindRunningGameProcessesAsync_WhenEnumerationFails_PreservesGatePolicyAndLiveHost(bool liveHost)
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker((_, _) => throw new Win32Exception(5), _ => fake);
        using var process = new Process();
        if (liveHost) { tracker.Register(new GameProcess(process, "native")); }

        Assert.Equal(liveHost ? [Query.KnownExeNames[0]] : Array.Empty<string>(), await tracker.FindRunningGameProcessesAsync(Query));
        fake.RaiseExited();
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_HandlesErrorsLiveTrackedHostAndScanFallback()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new GameProcessTracker((_, _) => throw new OperationCanceledException()).FindRunningGameProcessesAsync(Query));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new GameProcessTracker((_, _) => throw new ArgumentException("invalid probe state")).FindRunningGameProcessesAsync(Query));

        var fake = new FakeTrackedProcess { HasExited = false };
        var liveTracker = new GameProcessTracker(StubProbe(), _ => fake);
        Register(liveTracker);
        Assert.True(liveTracker.HasLiveTrackedProcess);
        Assert.NotEmpty(await liveTracker.FindRunningGameProcessesAsync(Query));
        Assert.Null(liveTracker.LastExit);

        var scanTracker = new GameProcessTracker(StubProbe("BlueArchive"));
        Assert.False(scanTracker.HasLiveTrackedProcess);
        Assert.NotEmpty(await scanTracker.FindRunningGameProcessesAsync(Query));
        Assert.Empty(await new GameProcessTracker(StubProbe()).FindRunningGameProcessesAsync(Query));
    }

    [Theory]
    [InlineData("native", 0)]
    [InlineData("native", 3)]
    [InlineData("umu", 42)]
    public async Task Register_WhenTrackedProcessExits_RecordsExitInfoRaisesOnceAndClearsTracking(string runner, int exitCode)
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);
        var exitEvents = 0;
        tracker.TrackedProcessExited += () => exitEvents++;

        Register(tracker, runner);
        fake.ExitCode = exitCode;
        fake.RaiseExited();

        Assert.NotNull(tracker.LastExit);
        Assert.Equal((exitCode, runner, 1, false, true), (tracker.LastExit!.ExitCode, tracker.LastExit.RunnerId, exitEvents, tracker.HasLiveTrackedProcess, fake.DisposeSucceeded));
        Assert.True(tracker.LastExit.Duration >= TimeSpan.Zero);
        Assert.Empty(await tracker.FindRunningGameProcessesAsync(Query));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public void Register_WhenProcessAlreadyExited_RecordsLastExitImmediatelyWithoutEvent(int exitCode)
    {
        var fake = new FakeTrackedProcess { HasExited = true, ExitCode = exitCode };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);
        Register(tracker, "wine");

        var exitEvents = 0;
        tracker.TrackedProcessExited += () => exitEvents++;
        Assert.NotNull(tracker.LastExit);
        Assert.Equal((0, exitCode, "wine", false), (exitEvents, tracker.LastExit!.ExitCode, tracker.LastExit.RunnerId, tracker.HasLiveTrackedProcess));
    }

    [Fact]
    public void Register_WhenReplacingOrRestartingSession_TracksLatestProcessAndIgnoresStaleExits()
    {
        var prev = new FakeTrackedProcess { ExitCode = 1 };
        var next = new FakeTrackedProcess();
        var restartTracker = CreateSequenceTracker(prev, next);
        Register(restartTracker, "wine");
        prev.RaiseExited();
        Assert.NotNull(restartTracker.LastExit);
        Register(restartTracker, "umu");
        Assert.Null(restartTracker.LastExit);

        var first = new FakeTrackedProcess { ExitCode = 7 };
        var second = new FakeTrackedProcess();
        var replaceTracker = CreateSequenceTracker(first, second);
        Register(replaceTracker, "wine");
        Register(replaceTracker, "umu");
        Assert.Null(replaceTracker.LastExit);

        first.RaiseExited();
        Assert.Equal((true, true), (first.DisposeSucceeded, replaceTracker.HasLiveTrackedProcess));
        Assert.Null(replaceTracker.LastExit);

        second.ExitCode = 9;
        second.RaiseExited();
        Assert.Equal("umu", replaceTracker.LastExit!.RunnerId);
        first.RaiseExited();
        Assert.Equal("umu", replaceTracker.LastExit!.RunnerId);
    }

    [Fact]
    public void Dispose_WhenProcessIsTracked_UnsubscribesDisposesSuppressesExitAndIsIdempotent()
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);
        var exitEvents = 0;
        tracker.TrackedProcessExited += () => exitEvents++;

        Register(tracker);
        Assert.True(tracker.HasLiveTrackedProcess);
        Assert.True(fake.HasExitedSubscribers);

        tracker.Dispose();
        tracker.Dispose();

        Assert.False(tracker.HasLiveTrackedProcess);
        Assert.False(fake.HasExitedSubscribers);
        Assert.Equal(1, fake.DisposeCallCount);

        fake.RaiseExited();

        Assert.Equal(0, exitEvents);
        Assert.Null(tracker.LastExit);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_HandlesHostOrderPartialFailureAndScanEnumerationFailures()
    {
        var okHost = new FakeTrackedProcess();
        var hostKilledBeforeScan = false;
        var okTracker = new GameProcessTracker(StubProbe(), (_, _) =>
        {
            hostKilledBeforeScan = okHost.KillCallCount == 1;
            return Task.FromResult(new GameProcessTerminationResult(GameProcessTerminationStatus.Terminated, ["BlueArchive"], []));
        }, _ => okHost);
        Register(okTracker);
        var merged = await okTracker.TerminateGameProcessesAsync(Query);
        Assert.Equal((true, 1), (hostKilledBeforeScan, okHost.KillCallCount));
        AssertTermination(merged, GameProcessTerminationStatus.Terminated, ["xldr_BlueArchiveOnline_JP_loader_x64", "BlueArchive"], []);

        var failHost = new FakeTrackedProcess { KillSucceeds = false, KillFailureReason = "Access denied" };
        var partialTracker = new GameProcessTracker(StubProbe(), (_, _) =>
            Task.FromResult(new GameProcessTerminationResult(GameProcessTerminationStatus.Terminated, ["BlueArchive"], [])), _ => failHost);
        Register(partialTracker);
        var partial = await partialTracker.TerminateGameProcessesAsync(Query);
        AssertTermination(partial, GameProcessTerminationStatus.PartiallyTerminated, ["BlueArchive"], ["xldr_BlueArchiveOnline_JP_loader_x64"]);
        Assert.Contains("Access denied", partial.DiagnosticDetail, StringComparison.Ordinal);

        var liveHost = new FakeTrackedProcess();
        var scanFailWithHost = new GameProcessTracker(StubProbe(), (_, _) => throw new Win32Exception(5), _ => liveHost);
        Register(scanFailWithHost);
        var hostOnly = await scanFailWithHost.TerminateGameProcessesAsync(Query);
        Assert.Equal(1, liveHost.KillCallCount);
        AssertTermination(hostOnly, GameProcessTerminationStatus.Terminated, ["xldr_BlueArchiveOnline_JP_loader_x64"], []);
        Assert.NotNull(hostOnly.DiagnosticDetail);

        var scanFailWithoutHost = new GameProcessTracker(StubProbe(), (_, _) => throw new Win32Exception(5));
        await Assert.ThrowsAsync<Win32Exception>(() => scanFailWithoutHost.TerminateGameProcessesAsync(Query));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminateGameProcessesAsync_DeduplicatesScanAndKeepsFailedNames(bool familyKnown)
    {
        var host = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(StubProbe(), (_, _) => Task.FromResult(new GameProcessTerminationResult(
            GameProcessTerminationStatus.PartiallyTerminated,
            ["runner", "RUNNER", "BlueArchive", "BLUEARCHIVE"],
            ["anti-cheat", "ANTI-CHEAT"], "scan could not terminate anti-cheat")), _ => host);
        using var process = new Process();
        tracker.Register(new GameProcess(process, "native"));

        var result = await tracker.TerminateGameProcessesAsync(familyKnown ? Query : new RunningGameQuery([]));
        AssertTermination(result, GameProcessTerminationStatus.PartiallyTerminated,
            familyKnown ? [KnownNames[0], "BlueArchive"] : ["game", "runner", "BlueArchive"], ["anti-cheat"]);
        Assert.Equal("scan could not terminate anti-cheat", result.DiagnosticDetail);
    }

    private static void AssertTermination(GameProcessTerminationResult r, GameProcessTerminationStatus status, string[] terminated, string[] failed)
    {
        Assert.Equal(status, r.Status);
        Assert.Equal(terminated, r.TerminatedProcessNames);
        Assert.Equal(failed, r.FailedProcessNames);
    }

    private static void Register(GameProcessTracker tracker, string runner = "native") =>
        tracker.Register(new GameProcess(new Process(), runner));

    private static GameProcessTracker CreateSequenceTracker(params ITrackedProcess[] processes)
    {
        var queue = new Queue<ITrackedProcess>(processes);
        return new GameProcessTracker(StubProbe(), _ => queue.Dequeue());
    }

    private static Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> StubProbe(params string[] matches) =>
        (_, _) => Task.FromResult<IReadOnlyList<string>>(matches);

    private sealed class FakeTrackedProcess : ITrackedProcess
    {
        public bool HasExited { get; set; }
        public int ExitCode { get; set; } = -1;
        public bool DisposeSucceeded => DisposeCallCount > 0;
        public int DisposeCallCount { get; private set; }
        public bool HasExitedSubscribers => Exited is not null;
        public int KillCallCount { get; private set; }
        public bool KillSucceeds { get; set; } = true;
        public string? KillFailureReason { get; set; }
        public event Action? Exited;
        public void RaiseExited() => Exited?.Invoke();
        public void StartObserving() { }
        public void Dispose() => DisposeCallCount++;

        public bool TryKill(out string? failureReason)
        {
            KillCallCount++;
            if (KillSucceeds) { HasExited = true; failureReason = null; return true; }
            failureReason = KillFailureReason ?? "Access denied";
            return false;
        }
    }
}
