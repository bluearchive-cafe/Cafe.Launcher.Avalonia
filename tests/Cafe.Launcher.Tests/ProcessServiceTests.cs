using System.ComponentModel;
using System.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class ProcessServiceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindRunningExeNamesBySnapshot_WhenEnumerationFails_PropagatesTheFailure(bool accessDenied)
    {
        Exception failure = accessDenied ? new Win32Exception(5) : new InvalidOperationException("snapshot failed");

        var actual = Assert.ThrowsAny<Exception>(() => ProcessService.FindRunningExeNamesBySnapshot(
            ["BlueArchive"], () => throw failure, CancellationToken.None));

        Assert.Same(failure, actual);
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_WhenOneProcessIsUnavailable_StillFindsOtherProcesses()
    {
        using var current = Process.GetCurrentProcess();
        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName], () => [new Process(), Process.GetCurrentProcess()], CancellationToken.None);

        Assert.Equal([current.ProcessName], names);
    }

    [Fact]
    public void MatchesInstallDirectory_DistinguishesOwnedForeignSiblingAndProtectedPaths()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var siblingDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP_Global");
        var steamDir = Path.Combine(root.Path, "Steam", "steamapps", "common", "BlueArchive");

        Assert.True(ProcessService.MatchesInstallDirectory(Path.Combine(installDir, "BlueArchive.exe"), installDir));
        Assert.True(ProcessService.MatchesInstallDirectory(Path.Combine(installDir, "Sub", "xldr_BlueArchiveOnline_JP.exe"), installDir));
        Assert.True(ProcessService.MatchesInstallDirectory(null, installDir));
        Assert.True(ProcessService.MatchesInstallDirectory("", installDir));
        Assert.True(ProcessService.MatchesInstallDirectory(Path.Combine(steamDir, "BlueArchive.exe"), null));

        Assert.False(ProcessService.MatchesInstallDirectory(Path.Combine(steamDir, "BlueArchive.exe"), installDir));
        Assert.False(ProcessService.MatchesInstallDirectory(Path.Combine(siblingDir, "BlueArchive.exe"), installDir));
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_WhenImagePathIsOutsideInstallDirectory_ExcludesForeignProcess()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var steamExe = Path.Combine(root.Path, "Steam", "BlueArchive", "BlueArchive.exe");
        using var current = Process.GetCurrentProcess();

        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => steamExe,
            CancellationToken.None);

        Assert.Empty(names);
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_WhenImagePathIsUnreadable_FallsBackToNameFamily()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        using var current = Process.GetCurrentProcess();

        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => null,
            CancellationToken.None);

        Assert.Equal([current.ProcessName], names);
    }

    [Fact]
    public void TerminateBySnapshot_ExcludesForeignProcessAndKillsOwnedOrProtectedProcesses()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        var ownedExe = Path.Combine(installDir, "BlueArchive.exe");
        var steamExe = Path.Combine(root.Path, "Steam", "BlueArchive", "BlueArchive.exe");
        using var current = Process.GetCurrentProcess();
        var paths = new Queue<string?>([steamExe, ownedExe, null]);
        var killedIndices = new List<int>();
        var callIndex = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess(), Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ =>
            {
                callIndex++;
                return paths.Dequeue();
            },
            _ =>
            {
                killedIndices.Add(callIndex);
                return ProcessKillOutcome.Terminated();
            },
            currentProcessId: -1,
            CancellationToken.None);

        // 第 1 个进程路径落在 Steam 目录应跳过；第 2 个归属安装目录、第 3 个受保护路径不可读应终止。
        Assert.Equal([2, 3], killedIndices);
        Assert.Equal(GameProcessTerminationStatus.Terminated, result.Status);
        Assert.Equal([current.ProcessName], result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_WhenProcessIsDeadZombie_ExcludesIt()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        using var current = Process.GetCurrentProcess();

        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => null,
            _ => true,
            CancellationToken.None);

        Assert.Empty(names);
    }

    [Fact]
    public void TerminateBySnapshot_WhenProcessIsDeadZombie_SkipsItAndReturnsNotRunning()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        using var current = Process.GetCurrentProcess();
        var killCalls = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => null,
            _ => true,
            _ =>
            {
                killCalls++;
                return ProcessKillOutcome.Terminated();
            },
            currentProcessId: -1,
            CancellationToken.None);

        Assert.Equal(0, killCalls);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_WhenImagePathProbeReportsProcessExited_ExcludesIt()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        using var current = Process.GetCurrentProcess();

        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => ProcessImagePathProbe.ProcessExited(),
            _ => false,
            CancellationToken.None);

        Assert.Empty(names);
    }

    [Fact]
    public void TerminateBySnapshot_WhenImagePathProbeReportsProcessExited_SkipsItAndReturnsNotRunning()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        using var current = Process.GetCurrentProcess();
        var killCalls = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            installDir,
            () => [Process.GetCurrentProcess()],
            _ => ProcessImagePathProbe.ProcessExited(),
            _ => false,
            _ =>
            {
                killCalls++;
                return ProcessKillOutcome.Terminated();
            },
            currentProcessId: -1,
            CancellationToken.None);

        Assert.Equal(0, killCalls);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
    }

    [Fact]
    public void TryMapNtDevicePath_MapsVolumeUncAndDosPrefixPathsWithBoundaryChecks()
    {
        var mappings = new (string Drive, string DevicePrefix)[]
        {
            ("C:", @"\Device\HarddiskVolume3"),
            ("D:", @"\Device\HarddiskVolume30")
        };

        Assert.Equal(
            @"C:\Steam\BlueArchive\BlueArchive.exe",
            ProcessService.TryMapNtDevicePath(@"\Device\HarddiskVolume3\Steam\BlueArchive\BlueArchive.exe", mappings));
        Assert.Equal(
            @"D:\Games\BlueArchive_JP\BlueArchive.exe",
            ProcessService.TryMapNtDevicePath(@"\Device\HarddiskVolume30\Games\BlueArchive_JP\BlueArchive.exe", mappings));
        Assert.Equal(
            @"\\server\share\BlueArchive.exe",
            ProcessService.TryMapNtDevicePath(@"\Device\Mup\server\share\BlueArchive.exe", mappings));
        Assert.Equal(
            @"E:\Games\BlueArchive.exe",
            ProcessService.TryMapNtDevicePath(@"\??\E:\Games\BlueArchive.exe", mappings));
        Assert.Null(ProcessService.TryMapNtDevicePath(@"\Device\HarddiskVolume99\BlueArchive.exe", mappings));
    }

    [Fact]
    public void TerminateBySnapshot_WhenKnownNamesEmpty_ReturnsNotRunningWithoutEnumerating()
    {
        var enumerated = false;
        var result = ProcessService.TerminateBySnapshot(
            [],
            () =>
            {
                enumerated = true;
                return [];
            },
            _ => ProcessKillOutcome.Terminated(),
            Environment.ProcessId,
            CancellationToken.None);

        Assert.False(enumerated);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
    }

    [Fact]
    public void TerminateBySnapshot_NeverKillsCurrentProcess()
    {
        using var current = Process.GetCurrentProcess();
        var killCalls = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            () => [Process.GetCurrentProcess()],
            _ =>
            {
                killCalls++;
                return ProcessKillOutcome.Terminated();
            },
            current.Id,
            CancellationToken.None);

        Assert.Equal(0, killCalls);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
    }

    [Fact]
    public void TerminateBySnapshot_WhenAllMatchesSucceed_ReturnsTerminated()
    {
        using var current = Process.GetCurrentProcess();
        var killCalls = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            () => [new Process(), Process.GetCurrentProcess()],
            _ =>
            {
                killCalls++;
                return ProcessKillOutcome.Terminated();
            },
            currentProcessId: -1,
            CancellationToken.None);

        Assert.Equal(1, killCalls);
        Assert.Equal(GameProcessTerminationStatus.Terminated, result.Status);
        Assert.Equal([current.ProcessName], result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
    }

    [Fact]
    public void TerminateBySnapshot_WhenSomeMatchesFail_ReturnsPartiallyTerminatedWithDetails()
    {
        using var current = Process.GetCurrentProcess();
        var call = 0;

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ => ++call == 1 ? ProcessKillOutcome.Terminated() : ProcessKillOutcome.Failed("Access denied"),
            currentProcessId: -1,
            CancellationToken.None);

        Assert.Equal(GameProcessTerminationStatus.PartiallyTerminated, result.Status);
        Assert.Equal([current.ProcessName], result.TerminatedProcessNames);
        Assert.Equal([current.ProcessName], result.FailedProcessNames);
        Assert.Contains("Access denied", result.DiagnosticDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void TerminateByLinuxScan_ExcludesCurrentProcessAndKillsMatchedPids()
    {
        using var proc = TestDirectory.Create();
        WriteProc(proc, 100, "BlueArchive.exe", "BlueArchive.exe\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");
        WriteProc(proc, 200, "xxd-0.xem", "xxd-0.xem\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");
        WriteProc(proc, 300, "BlueArchive.exe", "BlueArchive.exe\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");
        WriteProc(proc, 400, "bash", "bash\0", "");

        var killedPids = new List<int>();
        var result = ProcessService.TerminateByLinuxScan(
            new RunningGameQuery(["BlueArchive"]),
            proc.Path,
            pid =>
            {
                killedPids.Add(pid);
                return pid == 200 ? ProcessKillOutcome.Failed("EPERM") : ProcessKillOutcome.Terminated();
            },
            currentProcessId: 300,
            CancellationToken.None);

        Assert.Equal([100, 200], killedPids.Order().ToArray());
        Assert.Equal(GameProcessTerminationStatus.PartiallyTerminated, result.Status);
        Assert.Equal(["BlueArchive"], result.TerminatedProcessNames);
        Assert.Equal(["xxd-0.xem"], result.FailedProcessNames);
        Assert.Contains("EPERM", result.DiagnosticDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void TerminateByLinuxScan_WhenNoProcessesMatch_ReturnsNotRunning()
    {
        using var proc = TestDirectory.Create();
        WriteProc(proc, 100, "bash", "bash\0", "");

        var result = ProcessService.TerminateByLinuxScan(
            new RunningGameQuery(["BlueArchive"]),
            proc.Path,
            _ => ProcessKillOutcome.Terminated(),
            currentProcessId: 999,
            CancellationToken.None);

        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
        Assert.Null(result.DiagnosticDetail);
    }

    [Fact]
    public void TerminateByLinuxScan_WhenOnlyStrongOwnershipProcessesMatch_ReportsStrongNamesAndHandlesAllFailed()
    {
        using var proc = TestDirectory.Create();
        WriteProc(proc, 101, "wine64-preloader", "wine64-preloader\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");
        WriteProc(proc, 102, "wine64-preloader", "wine64-preloader\0", $"{UnixGameProcessMatcher.OwnershipMarkerKey}=blue-archive-jp\0");

        var terminated = ProcessService.TerminateByLinuxScan(
            new RunningGameQuery(["BlueArchive"]),
            proc.Path,
            _ => ProcessKillOutcome.Terminated(),
            currentProcessId: 999,
            CancellationToken.None);

        Assert.Equal(GameProcessTerminationStatus.Terminated, terminated.Status);
        Assert.Equal(["wine64-preloader"], terminated.TerminatedProcessNames);
        Assert.Empty(terminated.FailedProcessNames);

        var failed = ProcessService.TerminateByLinuxScan(
            new RunningGameQuery(["BlueArchive"]),
            proc.Path,
            _ => ProcessKillOutcome.Failed("   "),
            currentProcessId: 999,
            CancellationToken.None);

        Assert.Equal(GameProcessTerminationStatus.Failed, failed.Status);
        Assert.Empty(failed.TerminatedProcessNames);
        Assert.Equal(["wine64-preloader"], failed.FailedProcessNames);
        Assert.Null(failed.DiagnosticDetail);
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_ValidatesArgumentsCancellationAndEmptyNames()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            ProcessService.FindRunningGameProcessesAsync(null!));

        Assert.Empty(await ProcessService.FindRunningExeNamesAsync([]));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ProcessService.FindRunningExeNamesAsync(["BlueArchive"], cts.Token));

        Assert.Empty(await ProcessService.FindRunningExeNamesAsync(
            ["DefinitelyNotRunning_CafeTest_9f8e7d6c"]));
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_OnWindows_ProbesCurrentProcessImagePathAgainstInstallDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows image path probing test.");

        using var current = Process.GetCurrentProcess();
        var currentExePath = current.MainModule?.FileName;
        Assert.False(string.IsNullOrWhiteSpace(currentExePath));
        var currentDir = Path.GetDirectoryName(currentExePath)!;

        var matched = await ProcessService.FindRunningGameProcessesAsync(
            new RunningGameQuery([current.ProcessName], currentDir));
        Assert.Contains(current.ProcessName, matched, StringComparer.OrdinalIgnoreCase);

        using var otherDir = TestDirectory.Create();
        var excluded = await ProcessService.FindRunningGameProcessesAsync(
            new RunningGameQuery([current.ProcessName], otherDir.Path));
        Assert.Empty(excluded);
    }

    [Fact]
    public async Task TerminateGameProcessesAsync_ValidatesArgumentsCancellationAndReturnsNotRunningForAbsentProcess()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            ProcessService.TerminateGameProcessesAsync(null!));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ProcessService.TerminateGameProcessesAsync(new RunningGameQuery(["BlueArchive"]), cts.Token));

        var emptyResult = await ProcessService.TerminateGameProcessesAsync(new RunningGameQuery([]));
        Assert.Equal(GameProcessTerminationStatus.NotRunning, emptyResult.Status);

        var absentResult = await ProcessService.TerminateGameProcessesAsync(
            new RunningGameQuery(["DefinitelyNotRunning_CafeTest_9f8e7d6c"]));
        Assert.Equal(GameProcessTerminationStatus.NotRunning, absentResult.Status);
    }

    [Fact]
    public void KillProcess_AndKillProcessById_TreatAlreadyExitedOrAbsentProcessAsTerminated()
    {
        using var unstarted = new Process();
        var fromProcess = ProcessService.KillProcess(unstarted);
        Assert.True(fromProcess.Succeeded);
        Assert.Null(fromProcess.FailureReason);

        var fromMissingPid = ProcessService.KillProcessById(int.MaxValue);
        Assert.True(fromMissingPid.Succeeded);
        Assert.Null(fromMissingPid.FailureReason);
    }

    [Fact]
    public void BuildTerminationResult_MapsAllStatusCombinationsAndDiagnostics()
    {
        var notRunning = ProcessService.BuildTerminationResult(0, 0, [], [], []);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, notRunning.Status);
        Assert.Null(notRunning.DiagnosticDetail);

        var terminated = ProcessService.BuildTerminationResult(2, 0, ["BlueArchive"], [], []);
        Assert.Equal(GameProcessTerminationStatus.Terminated, terminated.Status);
        Assert.Null(terminated.DiagnosticDetail);

        var failed = ProcessService.BuildTerminationResult(0, 2, [], ["BlueArchive"], ["BlueArchive: Denied"]);
        Assert.Equal(GameProcessTerminationStatus.Failed, failed.Status);
        Assert.Equal("BlueArchive: Denied", failed.DiagnosticDetail);

        var partial = ProcessService.BuildTerminationResult(
            1, 1, ["BlueArchive"], ["xxd-0.xem"], ["xxd-0.xem: EPERM", "helper: Denied"]);
        Assert.Equal(GameProcessTerminationStatus.PartiallyTerminated, partial.Status);
        Assert.Equal("xxd-0.xem: EPERM; helper: Denied", partial.DiagnosticDetail);
    }

    [Fact]
    public void ExceptionClassifiers_RecognizeUnavailableAndEnumerationFailures()
    {
        Assert.True(ProcessService.IsProcessUnavailable(new InvalidOperationException()));
        Assert.True(ProcessService.IsProcessUnavailable(new Win32Exception(5)));
        Assert.True(ProcessService.IsProcessUnavailable(new ObjectDisposedException("process")));
        Assert.False(ProcessService.IsProcessUnavailable(new ArgumentException("bad")));
        Assert.False(ProcessService.IsProcessUnavailable(new NotSupportedException("unsupported")));

        Assert.True(ProcessService.IsEnumerationFailure(new InvalidOperationException()));
        Assert.True(ProcessService.IsEnumerationFailure(new Win32Exception(5)));
        Assert.True(ProcessService.IsEnumerationFailure(new IOException("io")));
        Assert.True(ProcessService.IsEnumerationFailure(new UnauthorizedAccessException("denied")));
        Assert.False(ProcessService.IsEnumerationFailure(new OperationCanceledException()));
        Assert.False(ProcessService.IsEnumerationFailure(new ArgumentException("bad")));
    }

    [Fact]
    public void MatchesInstallDirectory_HandlesExistingDirectoryExtendedPrefixesUncAndInvalidPaths()
    {
        using var root = TestDirectory.Create();
        var installDir = Path.Combine(root.Path, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(installDir);
        var exePath = Path.Combine(installDir, "BlueArchive.exe");

        Assert.True(ProcessService.MatchesInstallDirectory(exePath, installDir));
        Assert.False(ProcessService.MatchesInstallDirectory(installDir, installDir));

        if (OperatingSystem.IsWindows())
        {
            Assert.True(ProcessService.MatchesInstallDirectory(@"\\?\" + exePath, installDir));
            // 仅将 UNC 扩展前缀放在 processImagePath 上，避免 Directory.Exists 触发 SMB 网络探测。
            Assert.False(ProcessService.MatchesInstallDirectory(
                @"\\?\UNC\fileserver.invalid\share\BlueArchive_JP\BlueArchive.exe",
                installDir));
        }
        else
        {
            Assert.True(ProcessService.MatchesInstallDirectory(exePath, "/"));
        }

        // 非法路径回退放行，不抛异常。
        Assert.True(ProcessService.MatchesInstallDirectory(exePath, "\0"));
        Assert.True(ProcessService.MatchesInstallDirectory("\0", installDir));
    }

    [Fact]
    public void TryMapNtDevicePath_HandlesBlankInputsBlankMappingsAndExactDevicePrefixMatch()
    {
        var mappings = new (string Drive, string DevicePrefix)[]
        {
            ("", @"\Device\HarddiskVolume1"),
            ("B:", "   "),
            ("C:", @"\Device\HarddiskVolume3")
        };

        Assert.Null(ProcessService.TryMapNtDevicePath(null, mappings));
        Assert.Null(ProcessService.TryMapNtDevicePath("   ", mappings));
        Assert.Equal("C:", ProcessService.TryMapNtDevicePath(@"\Device\HarddiskVolume3", mappings));
    }

    [Fact]
    public void FindRunningExeNamesBySnapshot_DeduplicatesMatchesAndHonorsCancellation()
    {
        using var current = Process.GetCurrentProcess();
        var names = ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            CancellationToken.None);

        Assert.Equal([current.ProcessName], names);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => ProcessService.FindRunningExeNamesBySnapshot(
            [current.ProcessName],
            () => [Process.GetCurrentProcess()],
            cts.Token));
    }

    [Fact]
    public void TerminateBySnapshot_WhenAllMatchesFailWithoutReason_ReturnsFailedWithNullDetail()
    {
        using var current = Process.GetCurrentProcess();

        var result = ProcessService.TerminateBySnapshot(
            [current.ProcessName],
            () => [Process.GetCurrentProcess(), Process.GetCurrentProcess()],
            _ => ProcessKillOutcome.Failed(null),
            currentProcessId: -1,
            CancellationToken.None);

        Assert.Equal(GameProcessTerminationStatus.Failed, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
        Assert.Equal([current.ProcessName], result.FailedProcessNames);
        Assert.Null(result.DiagnosticDetail);
    }

    private static void WriteProc(TestDirectory proc, int pid, string comm, string cmdline, string environ)
    {
        var dir = proc.Sub(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "comm"), comm);
        File.WriteAllText(Path.Combine(dir, "cmdline"), cmdline);
        File.WriteAllText(Path.Combine(dir, "environ"), environ);
    }
}
