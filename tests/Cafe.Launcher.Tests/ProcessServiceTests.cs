using System.ComponentModel;
using System.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class ProcessServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindRunningExeNamesBySnapshot_WhenEnumerationFails_PropagatesTheFailure(bool accessDenied)
    {
        Exception failure = accessDenied ? new Win32Exception(5) : new InvalidOperationException("snapshot failed");
        Assert.Same(failure, Assert.ThrowsAny<Exception>(() => ProcessSnapshotTestHelpers.FindNames(["BlueArchive"], () => throw failure, CancellationToken.None)));
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_HandlesUnavailableDuplicatesAndCancellation()
    {
        using var current = Process.GetCurrentProcess();
        Assert.Equal([current.ProcessName], ProcessSnapshotTestHelpers.FindNames([current.ProcessName], () => [new Process(), Process.GetCurrentProcess()], CancellationToken.None));
        Assert.Equal([current.ProcessName], ProcessSnapshotTestHelpers.FindNames([current.ProcessName], () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()], CancellationToken.None));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => ProcessSnapshotTestHelpers.FindNames([current.ProcessName], () => [Process.GetCurrentProcess()], cts.Token));
    }

    [Fact]
    public void MatchesInstallDirectory_DistinguishesOwnedForeignSiblingProtectedPrefixesAndInvalidPaths()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var siblingDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP_Global");
        var steamExe = Path.Combine(root.Path, "Steam", "steamapps", "common", "BlueArchive", "BlueArchive.exe");
        Directory.CreateDirectory(installDir);
        var exePath = Path.Combine(installDir, "BlueArchive.exe");

        foreach (var (image, dir, expected) in new (string?, string?, bool)[]
        {
            (exePath, installDir, true), (Path.Combine(installDir, "Sub", "xldr_BlueArchiveOnline_JP.exe"), installDir, true),
            (null, installDir, true), ("", installDir, true), (steamExe, null, true),
            (steamExe, installDir, false), (Path.Combine(siblingDir, "BlueArchive.exe"), installDir, false),
            (installDir, installDir, false), (exePath, "\0", true), ("\0", installDir, true)
        })
        {
            Assert.Equal(expected, ProcessService.MatchesInstallDirectory(image, dir));
        }

        if (OperatingSystem.IsWindows())
        {
            Assert.True(ProcessService.MatchesInstallDirectory(@"\\?\" + exePath, installDir));
            // 仅将 UNC 扩展前缀放在 processImagePath 上，避免 Directory.Exists 触发 SMB 网络探测。
            Assert.False(ProcessService.MatchesInstallDirectory(@"\\?\UNC\fileserver.invalid\share\BlueArchive_JP\BlueArchive.exe", installDir));
        }
        else
        {
            Assert.True(ProcessService.MatchesInstallDirectory(exePath, "/"));
        }
    }

    [Theory]
    [InlineData("outside", false, false)]
    [InlineData("unreadable", false, true)]
    [InlineData("unreadable", true, false)]
    [InlineData("exited", false, false)]
    public void FindRunningExeNamesBySnapshot_FiltersByImagePathAndDeadState(string probeKind, bool isDead, bool expectMatch)
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var steamExe = Path.Combine(root.Path, "Steam", "BlueArchive", "BlueArchive.exe");
        using var current = Process.GetCurrentProcess();

        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName], installDir, () => [Process.GetCurrentProcess()],
            _ => CreateProbe(probeKind, steamExe), _ => isDead, CancellationToken.None);
        Assert.Equal(expectMatch ? [current.ProcessName] : Array.Empty<string>(), names);
    }

    [Fact]
    public void FindMatchingProcessIdsBySnapshot_ExcludesForeignPathsDeadProcessesAndSelf()
    {
        var group = Process.GetProcesses()
            .GroupBy(p => p.ProcessName)
            .FirstOrDefault(g => g.Select(p => p.Id).Distinct().Count() >= 4);
        if (group is null)
        {
            return; // 极端精简环境下没有至少 4 个同名进程，跳过。
        }

        var sample = group.Take(4).ToArray();
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var foreignExe = Path.Combine(root.Path, "Steam", "BlueArchive", "BlueArchive.exe");
        var byPid = sample.ToDictionary(p => p.Id);
        // sample[0] 自身（excludedProcessId）、sample[1] 安装目录外同名、sample[2] 僵尸进程、sample[3] 路径不可读但属于家族。
        var perPidProbes = new Dictionary<int, ProcessImagePathProbe>
        {
            [sample[1].Id] = ProcessImagePathProbe.Found(foreignExe),
            [sample[2].Id] = ProcessImagePathProbe.Found(Path.Combine(installDir, "BlueArchive.exe")),
            [sample[3].Id] = ProcessImagePathProbe.Unreadable()
        };
        try
        {
            var pids = ProcessService.FindMatchingProcessIdsBySnapshot(
                [sample[0].ProcessName],
                installDir,
                () => byPid.Values.Select(p => Process.GetProcessById(p.Id)).ToArray(),
                process => perPidProbes.TryGetValue(process.Id, out var probe) ? probe : ProcessImagePathProbe.Unreadable(),
                process => process.Id == sample[2].Id,
                excludedProcessId: sample[0].Id,
                CancellationToken.None).ToArray();

            Assert.Equal([sample[3].Id], pids);
        }
        finally
        {
            foreach (var p in sample)
            {
                p.Dispose();
            }
        }
    }

    [Fact]
    public void TerminateBySnapshot_ExcludesForeignProcessAndKillsOwnedOrProtectedProcesses()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var probes = new Queue<ProcessImagePathProbe>([
            ProcessImagePathProbe.Found(Path.Combine(root.Path, "Steam", "BlueArchive", "BlueArchive.exe")),
            ProcessImagePathProbe.Found(Path.Combine(installDir, "BlueArchive.exe")),
            ProcessImagePathProbe.Unreadable()
        ]);
        using var current = Process.GetCurrentProcess();
        var killedIndices = new List<int>();
        var callIndex = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName], installDir, () => [Process.GetCurrentProcess(), Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ => { callIndex++; return probes.Dequeue(); }, _ => false,
            _ => { killedIndices.Add(callIndex); return ProcessKillOutcome.Terminated(); }, -1, CancellationToken.None);

        Assert.Equal([2, 3], killedIndices);
        AssertTermination(result, GameProcessTerminationStatus.Terminated, [current.ProcessName], []);
    }

    [Theory]
    [InlineData("unreadable", true)]
    [InlineData("exited", false)]
    public void TerminateBySnapshot_WhenZombieOrExited_SkipsAndReturnsNotRunning(string probeKind, bool isDead)
    {
        using var root = TestDirectory.Create();
        using var current = Process.GetCurrentProcess();
        var killCalls = 0;
        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName], Path.Combine(root.Path, "YostarGames", "BlueArchive_JP"), () => [Process.GetCurrentProcess()],
            _ => CreateProbe(probeKind, ""), _ => isDead,
            _ => { killCalls++; return ProcessKillOutcome.Terminated(); }, -1, CancellationToken.None);

        Assert.Equal(0, killCalls);
        AssertTermination(result, GameProcessTerminationStatus.NotRunning, [], []);
    }

    [Fact]
    public void TerminateBySnapshot_HandlesEmptyKnownNamesSelfSkipSuccessPartialAndFailure()
    {
        var enumerated = false;
        var empty = ProcessSnapshotTestHelpers.Terminate([], () => { enumerated = true; return []; }, _ => ProcessKillOutcome.Terminated(), Environment.ProcessId, CancellationToken.None);
        Assert.False(enumerated);
        AssertTermination(empty, GameProcessTerminationStatus.NotRunning, [], []);

        using var current = Process.GetCurrentProcess();
        var killCalls = 0;
        var selfSkipped = ProcessSnapshotTestHelpers.Terminate([current.ProcessName], () => [Process.GetCurrentProcess()], _ => { killCalls++; return ProcessKillOutcome.Terminated(); }, current.Id, CancellationToken.None);
        Assert.Equal((0, GameProcessTerminationStatus.NotRunning), (killCalls, selfSkipped.Status));

        var succeeded = ProcessSnapshotTestHelpers.Terminate([current.ProcessName], () => [new Process(), Process.GetCurrentProcess()], _ => { killCalls++; return ProcessKillOutcome.Terminated(); }, -1, CancellationToken.None);
        Assert.Equal(1, killCalls);
        AssertTermination(succeeded, GameProcessTerminationStatus.Terminated, [current.ProcessName], []);

        var call = 0;
        var partial = ProcessSnapshotTestHelpers.Terminate([current.ProcessName], () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ => ++call == 1 ? ProcessKillOutcome.Terminated() : ProcessKillOutcome.Failed("Access denied"), -1, CancellationToken.None);
        AssertTermination(partial, GameProcessTerminationStatus.PartiallyTerminated, [current.ProcessName], [current.ProcessName], "Access denied");

        var failed = ProcessSnapshotTestHelpers.Terminate([current.ProcessName], () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ => ProcessKillOutcome.Failed(null), -1, CancellationToken.None);
        AssertTermination(failed, GameProcessTerminationStatus.Failed, [], [current.ProcessName], expectNullDetail: true);
    }

    [Fact]
    public void TerminateByLinuxScan_HandlesCurrentProcessNoMatchesPartialAndStrongOwnership()
    {
        using var proc = TestDirectory.Create();
        WriteOwnedProc(proc, 100, "BlueArchive.exe");
        WriteOwnedProc(proc, 200, "xxd-0.xem");
        WriteOwnedProc(proc, 300, "BlueArchive.exe");
        WriteProc(proc, 400, "bash", "bash\0", "");

        var killedPids = new List<int>();
        var partial = TerminateLinux(proc, pid => { killedPids.Add(pid); return pid == 200 ? ProcessKillOutcome.Failed("EPERM") : ProcessKillOutcome.Terminated(); }, currentPid: 300);
        Assert.Equal([100, 200], killedPids.Order().ToArray());
        AssertTermination(partial, GameProcessTerminationStatus.PartiallyTerminated, ["BlueArchive"], ["xxd-0.xem"], "EPERM");

        using var noMatchProc = TestDirectory.Create();
        WriteProc(noMatchProc, 100, "bash", "bash\0", "");
        AssertTermination(TerminateLinux(noMatchProc, _ => ProcessKillOutcome.Terminated()), GameProcessTerminationStatus.NotRunning, [], [], expectNullDetail: true);

        using var strongProc = TestDirectory.Create();
        WriteOwnedProc(strongProc, 101, "wine64-preloader");
        WriteOwnedProc(strongProc, 102, "wine64-preloader");
        AssertTermination(TerminateLinux(strongProc, _ => ProcessKillOutcome.Terminated()), GameProcessTerminationStatus.Terminated, ["wine64-preloader"], []);
        AssertTermination(TerminateLinux(strongProc, _ => ProcessKillOutcome.Failed("   ")), GameProcessTerminationStatus.Failed, [], ["wine64-preloader"], expectNullDetail: true);
    }

    [Fact]
    public async Task PublicProcessEntryPoints_ValidateArgumentsCancellationAndAbsentProcess()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ProcessService.FindRunningGameProcessesAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ProcessService.TerminateGameProcessesAsync(null!));
        Assert.Empty(await ProcessService.FindRunningExeNamesAsync([]));
        Assert.Empty(await ProcessService.FindRunningExeNamesAsync(["DefinitelyNotRunning_CafeTest_9f8e7d6c"]));
        Assert.Equal(GameProcessTerminationStatus.NotRunning, (await ProcessService.TerminateGameProcessesAsync(new RunningGameQuery([]))).Status);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, (await ProcessService.TerminateGameProcessesAsync(new RunningGameQuery(["DefinitelyNotRunning_CafeTest_9f8e7d6c"]))).Status);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ProcessService.FindRunningExeNamesAsync(["BlueArchive"], cts.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => ProcessService.TerminateGameProcessesAsync(new RunningGameQuery(["BlueArchive"]), cts.Token));
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_OnWindows_ProbesCurrentProcessImagePathAgainstInstallDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows image path probing test.");

        using var current = Process.GetCurrentProcess();
        var currentExePath = current.MainModule?.FileName;
        Assert.False(string.IsNullOrWhiteSpace(currentExePath));
        Assert.Contains(current.ProcessName,
            await ProcessService.FindRunningGameProcessesAsync(new RunningGameQuery([current.ProcessName], Path.GetDirectoryName(currentExePath)!)),
            StringComparer.OrdinalIgnoreCase);

        using var otherDir = TestDirectory.Create();
        Assert.Empty(await ProcessService.FindRunningGameProcessesAsync(new RunningGameQuery([current.ProcessName], otherDir.Path)));
    }

    [Fact]
    public void KillResultBuildersAndExceptionClassifiers_MatchContract()
    {
        using var unstarted = new Process();
        var fromProcess = ProcessService.KillProcess(unstarted);
        var fromMissingPid = ProcessService.KillProcessById(int.MaxValue);
        Assert.Equal((true, (string?)null, true, (string?)null),
            (fromProcess.Succeeded, fromProcess.FailureReason, fromMissingPid.Succeeded, fromMissingPid.FailureReason));

        var notRunning = ProcessService.BuildTerminationResult(0, 0, [], [], []);
        var terminated = ProcessService.BuildTerminationResult(2, 0, ["BlueArchive"], [], []);
        var failed = ProcessService.BuildTerminationResult(0, 2, [], ["BlueArchive"], ["BlueArchive: Denied"]);
        var partial = ProcessService.BuildTerminationResult(1, 1, ["BlueArchive"], ["xxd-0.xem"], ["xxd-0.xem: EPERM", "helper: Denied"]);
        Assert.Equal((GameProcessTerminationStatus.NotRunning, (string?)null), (notRunning.Status, notRunning.DiagnosticDetail));
        Assert.Equal((GameProcessTerminationStatus.Terminated, (string?)null), (terminated.Status, terminated.DiagnosticDetail));
        Assert.Equal((GameProcessTerminationStatus.Failed, (string?)"BlueArchive: Denied"), (failed.Status, failed.DiagnosticDetail));
        Assert.Equal((GameProcessTerminationStatus.PartiallyTerminated, (string?)"xxd-0.xem: EPERM; helper: Denied"), (partial.Status, partial.DiagnosticDetail));

        foreach (var ex in new Exception[] { new InvalidOperationException(), new Win32Exception(5), new ObjectDisposedException("process") })
        {
            Assert.True(ProcessService.IsProcessUnavailable(ex));
        }

        foreach (var ex in new Exception[] { new ArgumentException("bad"), new NotSupportedException("unsupported") })
        {
            Assert.False(ProcessService.IsProcessUnavailable(ex));
        }

        foreach (var ex in new Exception[] { new InvalidOperationException(), new Win32Exception(5), new IOException("io"), new UnauthorizedAccessException("denied") })
        {
            Assert.True(ProcessService.IsEnumerationFailure(ex));
        }

        foreach (var ex in new Exception[] { new OperationCanceledException(), new ArgumentException("bad") })
        {
            Assert.False(ProcessService.IsEnumerationFailure(ex));
        }
    }

    private static void AssertTermination(GameProcessTerminationResult r, GameProcessTerminationStatus status, string[] terminated, string[] failed, string? detailContains = null, bool expectNullDetail = false)
    {
        Assert.Equal(status, r.Status);
        Assert.Equal(terminated, r.TerminatedProcessNames);
        Assert.Equal(failed, r.FailedProcessNames);
        if (detailContains is not null)
        {
            Assert.Contains(detailContains, r.DiagnosticDetail, StringComparison.Ordinal);
        }

        if (expectNullDetail)
        {
            Assert.Null(r.DiagnosticDetail);
        }
    }

    private static ProcessImagePathProbe CreateProbe(string kind, string path) => kind switch
    {
        "outside" => ProcessImagePathProbe.Found(path),
        "exited" => ProcessImagePathProbe.ProcessExited(),
        _ => ProcessImagePathProbe.Unreadable()
    };

    private static GameProcessTerminationResult TerminateLinux(TestDirectory proc, Func<int, ProcessKillOutcome> kill, int currentPid = 999) =>
        ProcessService.TerminateByLinuxScan(new RunningGameQuery(["BlueArchive"]), proc.Path, kill, currentPid, CancellationToken.None);

    private static void WriteOwnedProc(TestDirectory proc, int pid, string name) =>
        WriteProc(proc, pid, name, $"{name}\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");

    private static void WriteProc(TestDirectory proc, int pid, string comm, string cmdline, string environ)
    {
        var dir = proc.Sub(pid.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "comm"), comm);
        File.WriteAllText(Path.Combine(dir, "cmdline"), cmdline);
        File.WriteAllText(Path.Combine(dir, "environ"), environ);
    }
}
