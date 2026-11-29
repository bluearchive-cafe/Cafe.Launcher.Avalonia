using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Services.GameRuntime;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameProcessTrackerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindRunningGameProcessesAsync_WhenEnumerationFails_PreservesGatePolicyAndLiveHost(bool liveHost)
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker((_, _) => throw new System.ComponentModel.Win32Exception(5), _ => fake);
        using var process = new Process();
        if (liveHost)
        {
            tracker.Register(new GameProcess(process, "native"));
        }

        var running = await tracker.FindRunningGameProcessesAsync(Query);

        Assert.Equal(liveHost ? [Query.KnownExeNames[0]] : Array.Empty<string>(), running);
        fake.RaiseExited();
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenScanIsCanceled_PropagatesCancellation()
    {
        var tracker = new GameProcessTracker((_, _) => throw new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tracker.FindRunningGameProcessesAsync(Query));
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenProbeHasAProgrammingError_PropagatesIt()
    {
        var tracker = new GameProcessTracker((_, _) => throw new ArgumentException("invalid probe state"));

        await Assert.ThrowsAsync<ArgumentException>(() => tracker.FindRunningGameProcessesAsync(Query));
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenTrackedProcessIsLive_ReportsItWithoutScanning()
    {
        var fake = new FakeTrackedProcess { HasExited = false };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);

        tracker.Register(new GameProcess(new Process(), "native"));

        Assert.True(tracker.HasLiveTrackedProcess);
        Assert.NotEmpty(await tracker.FindRunningGameProcessesAsync(Query));
        Assert.Null(tracker.LastExit);
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenNoTrackedProcess_FallsBackToNameScan()
    {
        var tracker = new GameProcessTracker(StubProbe("BlueArchive"));

        Assert.False(tracker.HasLiveTrackedProcess);
        Assert.NotEmpty(await tracker.FindRunningGameProcessesAsync(Query));

        var falseTracker = new GameProcessTracker(StubProbe());
        Assert.Empty(await falseTracker.FindRunningGameProcessesAsync(Query));
    }

    [Fact]
    public async Task Register_WhenTrackedProcessExits_RecordsExitInfoAndClearsTracking()
    {
        var fake = new FakeTrackedProcess { ExitCode = 0 };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);

        tracker.Register(new GameProcess(new Process(), "native"));
        fake.RaiseExited();

        Assert.NotNull(tracker.LastExit);
        Assert.Equal(0, tracker.LastExit!.ExitCode);
        Assert.Equal("native", tracker.LastExit.RunnerId);
        Assert.True(tracker.LastExit.Duration >= TimeSpan.Zero);

        Assert.False(tracker.HasLiveTrackedProcess);
        Assert.Empty(await tracker.FindRunningGameProcessesAsync(Query));
    }

    [Fact]
    public async Task Register_WhenTrackedProcessExits_RaisesTrackedProcessExitedOnce()
    {
        var fake = new FakeTrackedProcess { ExitCode = 3 };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);
        var exitEvents = 0;
        tracker.TrackedProcessExited += () => exitEvents++;

        tracker.Register(new GameProcess(new Process(), "native"));
        fake.RaiseExited();

        Assert.Equal(1, exitEvents);
        Assert.Equal(3, tracker.LastExit!.ExitCode);
    }

    [Fact]
    public async Task Register_WhenProcessExitedBeforeSubscribing_TheExitIsCarriedByLastExit()
    {
        // Register→订阅之间发生的退出不会作为事件补发：订阅方以 LastExit 非空即当前
        // 会话宿主已亡的约定收口（会话看护的 BeginSession 正是这样接住它的）。
        var fake = new FakeTrackedProcess { HasExited = true, ExitCode = 5 };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);

        tracker.Register(new GameProcess(new Process(), "wine"));

        var exitEvents = 0;
        tracker.TrackedProcessExited += () => exitEvents++;

        Assert.Equal(0, exitEvents);
        Assert.NotNull(tracker.LastExit);
        Assert.Equal(5, tracker.LastExit!.ExitCode);
    }

    [Fact]
    public async Task Register_WhenNewSessionBegins_LastExitBelongsToTheNewProcessOnly()
    {
        var first = new FakeTrackedProcess { ExitCode = 1 };
        var second = new FakeTrackedProcess();
        var processes = new List<ITrackedProcess>();
        var tracker = new GameProcessTracker(
            StubProbe(),
            _ =>
            {
                var current = processes.Count == 0 ? (ITrackedProcess)first : second;
                processes.Add(current);
                return current;
            });

        tracker.Register(new GameProcess(new Process(), "wine"));
        first.RaiseExited();
        Assert.NotNull(tracker.LastExit);

        tracker.Register(new GameProcess(new Process(), "umu"));

        // 重开即清零：LastExit 归属当前被跟踪的进程，上一局的旧账不再冒充本局事实。
        Assert.Null(tracker.LastExit);
    }

    private static readonly IReadOnlyList<string> KnownNames =
        GameProcessNames.FromLaunchConfiguration("xldr_BlueArchiveOnline_JP_loader_x64", ["BlueArchive.exe"]);

    private static readonly RunningGameQuery Query = new(KnownNames);

    /// <summary>名字扫描的替身：返回给定的命中列表，空表示没在跑。</summary>
    private static Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> StubProbe(
        params string[] matches) =>
        (_, _) => Task.FromResult<IReadOnlyList<string>>(matches);

    [Fact]
    public async Task Register_WhenFakeProcessExits_RecordsExitDetailsAndClearsTracking()
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);

        tracker.Register(new GameProcess(new Process(), "umu"));
        fake.ExitCode = 42;
        fake.RaiseExited();

        Assert.NotNull(tracker.LastExit);
        Assert.Equal(42, tracker.LastExit!.ExitCode);
        Assert.Equal("umu", tracker.LastExit.RunnerId);
        Assert.False(tracker.HasLiveTrackedProcess);
        Assert.Empty(await tracker.FindRunningGameProcessesAsync(Query));
        Assert.True(fake.DisposeSucceeded);
    }

    [Fact]
    public async Task Register_WhenFakeProcessAlreadyExited_RecordsImmediatelyWithoutEvent()
    {
        var fake = new FakeTrackedProcess { HasExited = true, ExitCode = 7 };
        var tracker = new GameProcessTracker(StubProbe(), _ => fake);

        tracker.Register(new GameProcess(new Process(), "wine"));

        Assert.NotNull(tracker.LastExit);
        Assert.Equal(7, tracker.LastExit!.ExitCode);
        Assert.Equal("wine", tracker.LastExit.RunnerId);
        Assert.False(tracker.HasLiveTrackedProcess);
    }

    [Fact]
    public async Task Register_WhenNewProcessReplacesLiveOne_OnlyLatestExitsRecordsExitInfo()
    {
        var first = new FakeTrackedProcess();
        var second = new FakeTrackedProcess();
        var processes = new List<ITrackedProcess>();
        var tracker = new GameProcessTracker(
            StubProbe(),
            _ =>
            {
                var current = processes.Count == 0 ? (ITrackedProcess)first : second;
                processes.Add(current);
                return current;
            });

        tracker.Register(new GameProcess(new Process(), "wine"));
        tracker.Register(new GameProcess(new Process(), "umu"));
        Assert.Null(tracker.LastExit);

        second.ExitCode = 9;
        second.RaiseExited();
        Assert.Equal("umu", tracker.LastExit!.RunnerId);
        first.RaiseExited();
        Assert.Equal("umu", tracker.LastExit!.RunnerId);
    }

    [Fact]
    public void Register_WhenReplacedProcessExits_KeepsLatestProcessTracked()
    {
        var first = new FakeTrackedProcess { ExitCode = 7 };
        var second = new FakeTrackedProcess();
        var processes = new List<ITrackedProcess> { first, second };
        var tracker = new GameProcessTracker(
            StubProbe(),
            _ => processes[0]);

        tracker.Register(new GameProcess(new Process(), "wine"));
        processes.RemoveAt(0);
        tracker.Register(new GameProcess(new Process(), "umu"));
        first.RaiseExited();

        Assert.True(first.DisposeSucceeded);
        Assert.True(tracker.HasLiveTrackedProcess);
        Assert.Null(tracker.LastExit);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_WhenLiveHostAndFamilyExist_KillsHostFirstAndMergesResults()
    {
        var fake = new FakeTrackedProcess();
        var hostKilledBeforeScan = false;
        var tracker = new GameProcessTracker(
            StubProbe(),
            (_, _) =>
            {
                hostKilledBeforeScan = fake.KillCallCount == 1;
                return Task.FromResult(new GameProcessTerminationResult(
                    GameProcessTerminationStatus.Terminated,
                    ["BlueArchive"],
                    []));
            },
            _ => fake);

        tracker.Register(new GameProcess(new Process(), "native"));
        var result = await tracker.TerminateGameProcessesAsync(Query);

        Assert.True(hostKilledBeforeScan);
        Assert.Equal(1, fake.KillCallCount);
        Assert.Equal(GameProcessTerminationStatus.Terminated, result.Status);
        Assert.Equal(["xldr_BlueArchiveOnline_JP_loader_x64", "BlueArchive"], result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_WhenHostKillFailsAndFamilySucceeds_ReturnsPartiallyTerminated()
    {
        var fake = new FakeTrackedProcess { KillSucceeds = false, KillFailureReason = "Access denied" };
        var tracker = new GameProcessTracker(
            StubProbe(),
            (_, _) => Task.FromResult(new GameProcessTerminationResult(
                GameProcessTerminationStatus.Terminated,
                ["BlueArchive"],
                [])),
            _ => fake);

        tracker.Register(new GameProcess(new Process(), "native"));
        var result = await tracker.TerminateGameProcessesAsync(Query);

        Assert.Equal(GameProcessTerminationStatus.PartiallyTerminated, result.Status);
        Assert.Equal(["BlueArchive"], result.TerminatedProcessNames);
        Assert.Equal(["xldr_BlueArchiveOnline_JP_loader_x64"], result.FailedProcessNames);
        Assert.Contains("Access denied", result.DiagnosticDetail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_WhenHostAliveAndScanFails_StillReportsHostTermination()
    {
        var fake = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(
            StubProbe(),
            (_, _) => throw new System.ComponentModel.Win32Exception(5),
            _ => fake);

        tracker.Register(new GameProcess(new Process(), "native"));
        var result = await tracker.TerminateGameProcessesAsync(Query);

        Assert.Equal(1, fake.KillCallCount);
        Assert.Equal(GameProcessTerminationStatus.Terminated, result.Status);
        Assert.Equal(["xldr_BlueArchiveOnline_JP_loader_x64"], result.TerminatedProcessNames);
        Assert.NotNull(result.DiagnosticDetail);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_WhenNoHostAndScanThrowsEnumerationFailure_PropagatesFailure()
    {
        var tracker = new GameProcessTracker(
            StubProbe(),
            (_, _) => throw new System.ComponentModel.Win32Exception(5));

        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => tracker.TerminateGameProcessesAsync(Query));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminateGameProcessesAsync_DeduplicatesScanAndKeepsFailedNames(bool familyKnown)
    {
        var query = familyKnown ? Query : new RunningGameQuery([]);
        var host = new FakeTrackedProcess();
        var tracker = new GameProcessTracker(StubProbe(), (_, _) => Task.FromResult(new GameProcessTerminationResult(
            GameProcessTerminationStatus.PartiallyTerminated,
            ["runner", "RUNNER", "BlueArchive", "BLUEARCHIVE"],
            ["anti-cheat", "ANTI-CHEAT"], "scan could not terminate anti-cheat")), _ => host);
        using var process = new Process();
        tracker.Register(new GameProcess(process, "native"));

        var result = await tracker.TerminateGameProcessesAsync(query);

        Assert.Equal(GameProcessTerminationStatus.PartiallyTerminated, result.Status);
        Assert.Equal(familyKnown ? [KnownNames[0], "BlueArchive"] : ["game", "runner", "BlueArchive"],
            result.TerminatedProcessNames);
        Assert.Equal(["anti-cheat"], result.FailedProcessNames);
        Assert.Equal("scan could not terminate anti-cheat", result.DiagnosticDetail);
    }

    private sealed class FakeTrackedProcess : ITrackedProcess
    {
        public bool HasExited { get; set; }
        public int ExitCode { get; set; } = -1;
        public bool DisposeSucceeded { get; private set; }
        public int KillCallCount { get; private set; }
        public bool KillSucceeds { get; set; } = true;
        public string? KillFailureReason { get; set; }
        public event Action? Exited;

        public void RaiseExited() => Exited?.Invoke();

        public void StartObserving()
        {
        }

        public bool TryKill(out string? failureReason)
        {
            KillCallCount++;
            if (KillSucceeds)
            {
                HasExited = true;
                failureReason = null;
                return true;
            }

            failureReason = KillFailureReason ?? "Access denied";
            return false;
        }

        public void Dispose() => DisposeSucceeded = true;
    }
}
