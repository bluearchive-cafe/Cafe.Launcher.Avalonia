using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameSessionMonitorTests
{
    private static readonly IReadOnlyList<string> Family =
        GameProcessNames.FromLaunchConfiguration("xldr_BlueArchiveOnline_JP_loader_x64", ["BlueArchive.exe"]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchRunning_WhenRealScannerFails_KeepsRunningUntilSuccessfulScansConfirmAbsence(bool linux)
    {
        using var directory = TestDirectory.Create();
        var procRoot = directory.Sub("proc");
        var failing = true;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delays = 0;
        using var monitor = CreateMonitor(
            new FakeTracker(),
            (names, token) => Task.FromResult(linux
                ? LinuxProcessScanner.Scan(new RunningGameQuery(names), procRoot, token)
                : ProcessSnapshotTestHelpers.FindNames(names, () => failing ? throw new System.ComponentModel.Win32Exception(5) : [], token)),
            (_, _) => ++delays == 2 ? resume.Task : Task.CompletedTask);
        try
        {
            monitor.BeginSession(GameRuntimeRunners.Native, Family);
            Assert.Equal(GameSessionState.Running, monitor.State);
            Assert.Null(monitor.LastSessionExit);

            failing = false;
            Directory.CreateDirectory(procRoot);
            resume.SetResult();
            await WaitForStateAsync(monitor, GameSessionState.Exited, "成功扫描连续确认缺席后应结束会话");
        }
        finally { resume.TrySetResult(); }
    }

    [Fact]
    public async Task TrackedProcessExited_WhenConfirmationScanFails_KeepsRunningAndResumesWatching()
    {
        var failing = false;
        var scans = 0;
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, Probe(() => { scans++; return failing ? throw new InvalidOperationException("scan unavailable") : FamilyRuns(); }), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Native, Family);

        failing = true;
        tracker.RaiseExited();

        await TestWait.UntilAsync(() => scans >= 3, TimeSpan.FromSeconds(5), "核实失败后必须恢复看护，等待下一次成功扫描。");
        Assert.Equal(GameSessionState.Running, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public void WatchStarting_WhenScanFailsAndHostAlreadyExited_DoesNotTreatFailureAsAbsence()
    {
        using var monitor = CreateMonitor(new FakeTracker { HasLive = false },
            Probe(() => throw new InvalidOperationException("scan unavailable")), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        Assert.Equal(GameSessionState.Starting, monitor.State);
    }

    [Fact]
    public async Task WatchStarting_WhenScanNeverAnswers_TimesOutAsUnknownAndKeepsWatching()
    {
        var diagnostics = new RecordingDiagnostics();
        var scans = 0;
        var hangingScan = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = new GameSessionMonitor(
            new FakeTracker(),
            (_, _) => Interlocked.Increment(ref scans) == 1 ? hangingScan.Task : Task.FromResult(FamilyRuns()),
            CountingDelay(1), diagnostics, scanTimeout: TimeSpan.FromMilliseconds(50));

        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        Assert.Equal(GameSessionState.Starting, monitor.State);
        await WaitForStateAsync(monitor, GameSessionState.Running, "超时按未知处理后应继续轮询并认出家族");
        Assert.True(scans >= 2);
        Assert.Contains(diagnostics.Warnings, w => w.Contains("did not answer", StringComparison.Ordinal));
        hangingScan.TrySetResult(FamilyRuns());
    }

    [Fact]
    public async Task DelayNextPoll_WhenWatchIsSuperseded_ObservesCancellation()
    {
        var delayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = new GameSessionMonitor(new FakeTracker(), (_, _) => Task.FromResult(EmptyRuns()),
            async (_, token) =>
            {
                delayStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { delayCancelled.TrySetResult(); throw; }
            });

        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await delayStarted.Task;
        monitor.BeginSession(GameRuntimeRunners.Native, Family);

        await TestWait.UntilAsync(() => delayCancelled.Task.IsCompleted, TimeSpan.FromSeconds(5), "重开会话应立即取消上一轮的等待");
        Assert.Equal(GameSessionState.Running, monitor.State);
    }

    [Fact]
    public async Task TrackedProcessExited_WhenConfirmationScanTimesOut_KeepsRunningAndResumesWatching()
    {
        var tracker = new FakeTracker();
        var initialScanSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hangingConfirmation = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostExited = false;
        var postExitScans = 0;
        using var monitor = new GameSessionMonitor(tracker, (_, _) =>
        {
            if (!hostExited) { initialScanSeen.TrySetResult(); return Task.FromResult(FamilyRuns()); }
            return Interlocked.Increment(ref postExitScans) == 1 ? hangingConfirmation.Task : Task.FromResult(FamilyRuns());
        }, CountingDelay(0), scanTimeout: TimeSpan.FromMilliseconds(50));

        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        await initialScanSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));
        hostExited = true;
        tracker.RaiseExited();

        await TestWait.UntilAsync(() => postExitScans >= 2, TimeSpan.FromSeconds(5), "核实超时后应维持运行中并恢复看护");
        Assert.Equal(GameSessionState.Running, monitor.State);
        Assert.Null(monitor.LastSessionExit);
        hangingConfirmation.TrySetResult(FamilyRuns());
    }

    [Theory]
    [InlineData(GameRuntimeRunners.Native, nameof(GameSessionState.Running))]
    [InlineData(GameRuntimeRunners.Wine, nameof(GameSessionState.Starting))]
    public void BeginSession_SetsInitialStateForRunner(string runner, string expectedName)
    {
        var expected = Enum.Parse<GameSessionState>(expectedName);
        using var monitor = CreateMonitor(new FakeTracker(), NeverRunning(), CountingDelay(0));
        monitor.BeginSession(runner, Family);
        Assert.Equal(expected, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task WatchStarting_WhenOnlyMarkedRunnerIsPresent_ReportsFailedHostExit()
    {
        var runner = new UnixProcessRecord(1, 0, "umu-run",
            ["/usr/bin/umu-run", "/games/xldr_BlueArchiveOnline_JP_loader_x64.exe", "BlueArchive.exe"],
            [], new Dictionary<string, string> { [UnixGameProcessMatcher.OwnershipMarkerKey] = "blue-archive-jp" });
        var tracker = new FakeTracker();
        var scanned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = CreateMonitor(tracker, (names, _) =>
        {
            var running = LinuxProcessScanner.SelectRunning([runner], new RunningGameQuery(names));
            scanned.TrySetResult();
            return Task.FromResult(running);
        }, (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token));

        monitor.BeginSession(GameRuntimeRunners.Umu, Family);
        await scanned.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GameSessionState.Starting, monitor.State);

        tracker.RaiseExited();
        await WaitForStateAsync(monitor, GameSessionState.StartFailed, "运行器未启动游戏就退出应报告启动失败");
    }

    [Fact]
    public async Task WatchStarting_WhenFamilyAppears_ClassifiesRunning()
    {
        var states = new CallbackRecorder<GameSessionState>();
        var resumeScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reachedRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayCount = 0;
        using var monitor = CreateMonitor(new FakeTracker(), Scripted([], FamilyRuns()),
            (_, token) => Interlocked.Increment(ref delayCount) == 1 ? resumeScan.Task.WaitAsync(token) : Task.Delay(Timeout.InfiniteTimeSpan, token));
        monitor.StateChanged += () => { states.Add(monitor.State); if (monitor.State == GameSessionState.Running) reachedRunning.TrySetResult(); };

        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        Assert.Equal(GameSessionState.Starting, Assert.Single(states));
        resumeScan.SetResult();
        await reachedRunning.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GameSessionState.Running, monitor.State);
        Assert.Equal([GameSessionState.Starting, GameSessionState.Running], states);
    }

    [Fact]
    public async Task WatchStarting_WhileHostLivesAndFamilyAbsent_KeepsPollingUntilItAppears()
    {
        var polls = 0;
        using var monitor = CreateMonitor(new FakeTracker(), Probe(() => ++polls < 4 ? EmptyRuns() : FamilyRuns()), CountingDelay(3));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);

        await WaitForStateAsync(monitor, GameSessionState.Running, "家族出现后应判定运行中");
        Assert.True(polls >= 4, "家族出现前必须持续轮询，而不是一轮就定论。");
    }

    [Fact]
    public async Task WatchStarting_WhenScanThrows_KeepsWatchingAndRecovers()
    {
        var calls = 0;
        using var monitor = CreateMonitor(new FakeTracker(), Probe(() => ++calls == 1 ? throw new InvalidOperationException("process enumeration failed") : FamilyRuns()), CountingDelay(1));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await WaitForStateAsync(monitor, GameSessionState.Running, "枚举失败后应继续轮询并恢复");
    }

    [Fact]
    public async Task WatchStarting_WhenHostDiedBeforeWatching_ClassifiesStartFailed()
    {
        var tracker = new FakeTracker { HasLive = false, Exit = new GameLaunchExitInfo(53, TimeSpan.FromSeconds(1), DateTimeOffset.Now, "wine") };
        using var monitor = CreateMonitor(tracker, NeverRunning(), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);

        await WaitForStateAsync(monitor, GameSessionState.StartFailed, "宿主已亡且家族缺席应判定启动失败");
        Assert.Equal(53, monitor.LastSessionExit!.ExitCode);
    }

    [Fact]
    public void TrackedProcessExited_WhileStarting_ClassifiesStartFailed()
    {
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, NeverRunning(), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        Assert.Equal(GameSessionState.Starting, monitor.State);

        tracker.Exit = new GameLaunchExitInfo(-1073741515, TimeSpan.FromSeconds(3), DateTimeOffset.Now, "wine");
        tracker.RaiseExited();
        Assert.Equal(GameSessionState.StartFailed, monitor.State);
        Assert.Equal(-1073741515, monitor.LastSessionExit!.ExitCode);
    }

    [Fact]
    public async Task TrackedProcessExited_WhileRunningAndFamilyGone_ClassifiesExited()
    {
        var familyVisible = true;
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, Probe(() => familyVisible ? FamilyRuns() : EmptyRuns()), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await WaitForStateAsync(monitor, GameSessionState.Running, "家族现身应判定运行中");

        familyVisible = false;
        tracker.Exit = new GameLaunchExitInfo(0, TimeSpan.FromHours(2), DateTimeOffset.Now, "umu");
        tracker.RaiseExited();
        await WaitForStateAsync(monitor, GameSessionState.Exited, "宿主退出且家族缺席应判定已退出");
        Assert.Equal(0, monitor.LastSessionExit!.ExitCode);
    }

    [Fact]
    public async Task TrackedProcessExited_WhileRunningButFamilyStillVisible_StaysRunningAndKeepsWatching()
    {
        var scans = 0;
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, Probe(() => { scans++; return FamilyRuns(); }), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await WaitForStateAsync(monitor, GameSessionState.Running, "家族现身应判定运行中");

        tracker.Exit = new GameLaunchExitInfo(0, TimeSpan.FromMinutes(1), DateTimeOffset.Now, "wine");
        tracker.RaiseExited();
        await TestWait.UntilAsync(() => scans >= 2, TimeSpan.FromSeconds(5), "宿主退出后应完成家族核实");
        Assert.Equal(GameSessionState.Running, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task WatchRunning_WhenFamilyDisappearsConsecutively_ClassifiesExitedWithoutExitInfo()
    {
        using var monitor = CreateMonitor(new FakeTracker(), Scripted([], FamilyRuns(), FamilyRuns(), EmptyRuns(), EmptyRuns()), CountingDelay(3));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await WaitForStateAsync(monitor, GameSessionState.Exited, "家族连续缺席应判定退出");
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task WatchRunning_WhenFamilyDisappearsForOneScan_KeepsRunning()
    {
        var scans = 0;
        using var monitor = CreateMonitor(new FakeTracker(), Probe(() => ++scans is 1 or 4 ? EmptyRuns() : FamilyRuns()), CountingDelay(3));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await TestWait.UntilAsync(() => scans >= 5, TimeSpan.FromSeconds(5), "缺席一轮后应继续轮询");
        Assert.Equal(GameSessionState.Running, monitor.State);
    }

    [Fact]
    public async Task WatchRunning_WhenScanFails_MissIsNotCounted()
    {
        var calls = 0;
        using var monitor = CreateMonitor(new FakeTracker(), Probe(() => ++calls switch
        {
            1 or 4 => EmptyRuns(),
            3 => throw new InvalidOperationException("process enumeration failed"),
            _ => FamilyRuns()
        }), CountingDelay(3));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await TestWait.UntilAsync(() => calls >= 5, TimeSpan.FromSeconds(5), "枚举失败的一拍不应计入缺席");
        Assert.Equal(GameSessionState.Running, monitor.State);
    }

    [Fact]
    public async Task WatchRunning_WhenNativeHostDiedEarlyAndGameQuitsLater_ClassifiesExited()
    {
        var familyVisible = true;
        var hostExited = false;
        var postExitScans = 0;
        var tracker = new FakeTracker();
        var gate = new Gate();
        using var monitor = CreateMonitor(tracker, Probe(() => { if (hostExited) postExitScans++; return familyVisible ? FamilyRuns() : EmptyRuns(); }), gate.Delay());

        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        Assert.Equal(GameSessionState.Running, monitor.State);

        tracker.Exit = new GameLaunchExitInfo(0, TimeSpan.FromSeconds(4), DateTimeOffset.Now, "native");
        hostExited = true;
        tracker.RaiseExited();
        await TestWait.UntilAsync(() => postExitScans >= 2, TimeSpan.FromSeconds(5), "宿主退出后的核实应看见仍在跑的家族");
        Assert.Equal(GameSessionState.Running, monitor.State);
        Assert.Null(monitor.LastSessionExit);

        familyVisible = false;
        await TestWait.UntilAsync(() => { gate.TryReleaseNext(); return monitor.State == GameSessionState.Exited; },
            TimeSpan.FromSeconds(10), "游戏家族连续缺席后应判定退出");
        Assert.Equal(GameSessionState.Exited, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task BeginSession_ForwardsInstallDirectoryToRunningGameQuery()
    {
        const string installDir = @"E:\Games\YostarGames\BlueArchive_JP";
        var observed = new CallbackRecorder<RunningGameQuery>();
        using var monitor = GameSessionMonitor.CreateForQueryScan(new FakeTracker(), (q, _) => { observed.Add(q); return Task.FromResult(EmptyRuns()); }, CountingDelay(1));

        monitor.BeginSession(GameRuntimeRunners.Native, Family, installDir);
        await WaitForStateAsync(monitor, GameSessionState.Exited, "无命中进程时应经两轮扫描转入已退出");
        Assert.NotEmpty(observed);
        Assert.All(observed, q => { Assert.Equal(Family, q.KnownExeNames); Assert.Equal(installDir, q.InstallDirectory); });
    }

    [Fact]
    public void MarkExitedIfRunning_TransitionsRunningToExitedAndIgnoresStarting()
    {
        using var monitor = CreateMonitor(new FakeTracker(), NeverRunning(), CountingDelay(0));
        var states = new CallbackRecorder<GameSessionState>();
        monitor.StateChanged += () => states.Add(monitor.State);

        monitor.BeginSession(GameRuntimeRunners.Umu, Family);
        monitor.MarkExitedIfRunning();
        Assert.Equal(GameSessionState.Starting, monitor.State);

        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        Assert.Equal(GameSessionState.Running, monitor.State);
        monitor.MarkExitedIfRunning();
        Assert.Equal(GameSessionState.Exited, monitor.State);
        Assert.Null(monitor.LastSessionExit);
        Assert.Equal(GameSessionState.Exited, states[^1]);
    }

    [Fact]
    public void TrackedProcessExited_AfterTerminalState_DoesNothing()
    {
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, NeverRunning(), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        tracker.Exit = new GameLaunchExitInfo(1, TimeSpan.FromSeconds(1), DateTimeOffset.Now, "wine");
        tracker.RaiseExited();
        Assert.Equal(GameSessionState.StartFailed, monitor.State);

        tracker.Exit = new GameLaunchExitInfo(2, TimeSpan.FromSeconds(2), DateTimeOffset.Now, "wine");
        tracker.RaiseExited();
        Assert.Equal(GameSessionState.StartFailed, monitor.State);
        Assert.Equal(1, monitor.LastSessionExit!.ExitCode);
    }

    [Fact]
    public async Task BeginSession_WhenPreviousSessionEnded_StartsFreshWithoutOldExit()
    {
        var familyVisible = true;
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, Probe(() => familyVisible ? FamilyRuns() : EmptyRuns()), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        await WaitForStateAsync(monitor, GameSessionState.Running, "家族现身应判定运行中");

        familyVisible = false;
        tracker.RaiseExited();
        await WaitForStateAsync(monitor, GameSessionState.Exited, "家族缺席时宿主退出应判定已退出");

        familyVisible = true;
        monitor.BeginSession(GameRuntimeRunners.Wine, Family);
        Assert.Null(monitor.LastSessionExit);
        Assert.NotEqual(GameSessionState.Exited, monitor.State);
    }

    [Fact]
    public void State_InitiallyIdle()
    {
        using var monitor = CreateMonitor(new FakeTracker(), NeverRunning(), CountingDelay(0));
        Assert.Equal(GameSessionState.Idle, monitor.State);
    }

    [Fact]
    public void Termination_WhenStartingAndHostExitsMidTermination_TransitionsToExitedWithoutStartFailed()
    {
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, NeverRunning(), CountingDelay(0));
        var states = new CallbackRecorder<GameSessionState>();
        monitor.StateChanged += () => states.Add(monitor.State);

        monitor.BeginSession(GameRuntimeRunners.Umu, Family);
        monitor.BeginTermination();
        tracker.HasLive = false;
        tracker.Exit = new GameLaunchExitInfo(137, TimeSpan.FromSeconds(2), DateTimeOffset.Now, GameRuntimeRunners.Umu);
        tracker.RaiseExited();
        Assert.Equal(GameSessionState.Starting, monitor.State);

        monitor.EndTermination(terminated: true);
        Assert.Equal(GameSessionState.Exited, monitor.State);
        Assert.Null(monitor.LastSessionExit);
        Assert.DoesNotContain(GameSessionState.StartFailed, states);
    }

    [Fact]
    public async Task Termination_WhenInFlightStartingScanFinishesAfterBeginTermination_DoesNotFlipToStartFailed()
    {
        var scanStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(tracker, (_, _) => { scanStarted.TrySetResult(); return releaseScan.Task; }, CountingDelay(0));
        var states = new CallbackRecorder<GameSessionState>();
        monitor.StateChanged += () => states.Add(monitor.State);

        monitor.BeginSession(GameRuntimeRunners.Umu, Family);
        await scanStarted.Task;
        monitor.BeginTermination();
        tracker.HasLive = false;
        tracker.Exit = new GameLaunchExitInfo(137, TimeSpan.FromSeconds(2), DateTimeOffset.Now, GameRuntimeRunners.Umu);
        releaseScan.SetResult(EmptyRuns());
        await TestWait.HoldsForAsync(TestWait.PollInterval * 5, () => monitor.State == GameSessionState.Starting, "主动终止期间过时的 Starting 看护不得改写状态");

        Assert.Equal(GameSessionState.Starting, monitor.State);
        Assert.DoesNotContain(GameSessionState.StartFailed, states);
        monitor.EndTermination(terminated: true);
        Assert.Equal(GameSessionState.Exited, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task Dispose_WhileHostExitConfirmationScanInFlight_DoesNotRestartPollingOrRaiseStateChanged()
    {
        var scanCalls = 0;
        var firstPoll = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmation = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseScan = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tracker = new FakeTracker();
        using var monitor = CreateMonitor(
            tracker,
            (_, token) =>
            {
                if (Interlocked.Increment(ref scanCalls) == 1)
                {
                    return Task.FromResult<IReadOnlyList<string>>(FamilyRuns());
                }

                confirmation.TrySetResult(token);
                return releaseScan.Task;
            },
            (_, token) =>
            {
                firstPoll.TrySetResult(token);
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        var states = new CallbackRecorder<GameSessionState>();

        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        // 首轮扫描已结束并停在轮询间隔，下一次扫描才一定是宿主退出核实。
        var pollToken = await firstPoll.Task;
        monitor.StateChanged += () => states.Add(monitor.State);
        tracker.HasLive = false;
        tracker.Exit = new GameLaunchExitInfo(0, TimeSpan.FromSeconds(5), DateTimeOffset.Now, GameRuntimeRunners.Native);
        tracker.RaiseExited();
        var confirmationToken = await confirmation.Task;
        Assert.True(pollToken.IsCancellationRequested);
        Assert.False(confirmationToken.IsCancellationRequested);

        monitor.Dispose();
        Assert.True(confirmationToken.IsCancellationRequested);
        releaseScan.SetResult(FamilyRuns());

        Assert.Equal(2, Volatile.Read(ref scanCalls));
        Assert.Empty(states);
    }

    [Fact]
    public void Termination_WhenRunningAndSucceeded_ImmediatelyTransitionsToExitedWithoutMissedPolls()
    {
        using var monitor = CreateMonitor(new FakeTracker(), Probe(FamilyRuns), CountingDelay(0));
        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        monitor.BeginTermination();
        monitor.EndTermination(terminated: true);
        Assert.Equal(GameSessionState.Exited, monitor.State);
        Assert.Null(monitor.LastSessionExit);
    }

    [Fact]
    public async Task Termination_WhenFailed_ResumesRunningWatchAndRemainsRunningUntilFamilyExits()
    {
        var familyVisible = true;
        var gate = new Gate();
        using var monitor = CreateMonitor(new FakeTracker { HasLive = false }, Probe(() => familyVisible ? FamilyRuns() : EmptyRuns()), gate.Delay());
        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        monitor.BeginTermination();
        monitor.EndTermination(terminated: false);
        Assert.Equal(GameSessionState.Running, monitor.State);

        familyVisible = false;
        gate.TryReleaseNext();
        gate.TryReleaseNext();
        await WaitForStateAsync(monitor, GameSessionState.Exited, "终止失败后恢复看护应在家族缺席时转入已退出");
    }

    [Fact]
    public void Termination_WhenIdle_RemainsIdle()
    {
        using var monitor = CreateMonitor(new FakeTracker(), NeverRunning(), CountingDelay(0));
        monitor.BeginTermination();
        monitor.EndTermination(terminated: true);
        Assert.Equal(GameSessionState.Idle, monitor.State);
    }

    [Fact]
    public async Task EndTerminationAndMarkExited_AfterDispose_DoNotRestartPollingOrRaiseStateChanged()
    {
        var scanCalls = 0;
        var stateChangedCalls = 0;
        var delayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var monitor = CreateMonitor(
            new FakeTracker { HasLive = false },
            Probe(() => { Interlocked.Increment(ref scanCalls); return FamilyRuns(); }),
            (_, token) =>
            {
                var delay = Task.Delay(Timeout.InfiniteTimeSpan, token);
                delayStarted.TrySetResult();
                return delay;
            });

        monitor.BeginSession(GameRuntimeRunners.Native, Family);
        // 等首轮扫描结束并停在可取消的轮询间隔，避免把已排队的扫描误判为释放后重启。
        await delayStarted.Task;
        monitor.BeginTermination();
        monitor.StateChanged += () => Interlocked.Increment(ref stateChangedCalls);

        monitor.Dispose();
        monitor.EndTermination(terminated: false);
        monitor.EndTermination(terminated: true);
        monitor.MarkExitedIfRunning();

        Assert.Equal(1, Volatile.Read(ref scanCalls));
        Assert.Equal(0, Volatile.Read(ref stateChangedCalls));
    }

    private static GameSessionMonitor CreateMonitor(
        FakeTracker tracker,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>> scan,
        Func<TimeSpan, CancellationToken, Task> delayAsync) => new(tracker, scan, delayAsync);

    private static Task WaitForStateAsync(GameSessionMonitor monitor, GameSessionState expected, string reason) =>
        TestWait.UntilAsync(() => monitor.State == expected, TimeSpan.FromSeconds(5), reason);

    private static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>> NeverRunning() => Probe(EmptyRuns);
    private static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>> Probe(Func<IReadOnlyList<string>> next) => (_, _) => Task.FromResult(next());

    private static Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<string>>> Scripted(params IReadOnlyList<string>[] results)
    {
        var index = -1;
        return Probe(() => results[index = Math.Min(index + 1, results.Length - 1)]);
    }

    private static Func<TimeSpan, CancellationToken, Task> CountingDelay(int completedCalls)
    {
        var remaining = completedCalls;
        return (_, _) => remaining-- > 0 ? Task.CompletedTask : new TaskCompletionSource().Task;
    }

    private sealed class Gate
    {
        private readonly Queue<TaskCompletionSource> pending = [];
        public Func<TimeSpan, CancellationToken, Task> Delay()
        {
            var parked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pending.Enqueue(parked);
            return (_, _) => parked.Task;
        }
        public void TryReleaseNext() { if (pending.Count > 0) pending.Dequeue().TrySetResult(); }
    }

    private static IReadOnlyList<string> EmptyRuns() => [];
    private static IReadOnlyList<string> FamilyRuns() => ["BlueArchive"];

    private sealed class FakeTracker : IGameProcessTracker
    {
        public bool HasLive { get; set; } = true;
        public GameLaunchExitInfo? Exit { get; set; }
        public bool HasLiveTrackedProcess => HasLive;
        public GameLaunchExitInfo? LastExit => Exit;
        public event Action? TrackedProcessExited;
        public void Register(GameProcess process) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(RunningGameQuery query, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<GameProcessTerminationResult> TerminateGameProcessesAsync(RunningGameQuery query, CancellationToken cancellationToken = default) => Task.FromResult(new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []));
        public void RaiseExited() => TrackedProcessExited?.Invoke();
    }
}
