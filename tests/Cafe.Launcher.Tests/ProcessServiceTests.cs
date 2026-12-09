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

    private static void WriteProc(TestDirectory proc, int pid, string comm, string cmdline, string environ)
    {
        var dir = proc.Sub(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "comm"), comm);
        File.WriteAllText(Path.Combine(dir, "cmdline"), cmdline);
        File.WriteAllText(Path.Combine(dir, "environ"), environ);
    }
}
