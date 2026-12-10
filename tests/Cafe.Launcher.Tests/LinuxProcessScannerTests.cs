using System;
using System.Collections.Generic;
using System.Threading;
using Cafe.Launcher.UI.Services.GameRuntime;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class LinuxProcessScannerTests
{
    private static readonly IReadOnlyList<string> Family = GameProcessNames.FromLaunchConfiguration(
        "xldr_BlueArchiveOnline_JP_loader_x64",
        ["BlueArchive.exe"]);

    private static readonly RunningGameQuery Query = new(Family);

    [Fact]
    public void Scan_WhenProcEnumerationFails_PropagatesTheFailure()
    {
        using var directory = TestDirectory.Create();

        Assert.Throws<DirectoryNotFoundException>(() =>
            LinuxProcessScanner.Scan(Query, directory.Sub("missing-proc"), CancellationToken.None));
    }

    [Fact]
    public void Scan_WhenOneProcessDisappears_StillFindsTheFamily()
    {
        using var directory = TestDirectory.Create();
        Directory.CreateDirectory(directory.Sub("123"));
        Directory.CreateDirectory(directory.Sub("456"));
        File.WriteAllText(Path.Combine(directory.Sub("456"), "comm"), "BlueArchive.exe");

        Assert.Equal(["BlueArchive"], LinuxProcessScanner.Scan(Query, directory.Path, CancellationToken.None));
    }

    [Theory]
    [InlineData("xxd-0.xem", true, false, "xxd-0.xem")]
    [InlineData("wine64-preloader", false, true, "BlueArchive")]
    [InlineData("unrelated", false, false, null)]
    public void Scan_WhenProcessHasNoExeArgument_UsesOwnershipAndMappings(
        string comm, bool marked, bool mapped, string? expected)
    {
        using var directory = TestDirectory.Create();
        var process = directory.Sub("123");
        Directory.CreateDirectory(process);
        File.WriteAllText(Path.Combine(process, "comm"), comm);
        File.WriteAllText(Path.Combine(process, "cmdline"), comm + "\0");
        File.WriteAllText(Path.Combine(process, "environ"), marked
            ? UnixGameProcessMatcher.OwnershipMarkerKey + "=blue-archive-jp\0"
            : "");
        File.WriteAllText(Path.Combine(process, "maps"), mapped
            ? "1000-2000 r-xp 00000000 00:00 123 /games/BlueArchive/BlueArchive.exe\n"
            : "");

        var running = LinuxProcessScanner.Scan(
            new RunningGameQuery(Family, "/games/BlueArchive"), directory.Path, CancellationToken.None);

        if (expected is null)
        {
            Assert.Empty(running);
        }
        else
        {
            Assert.Equal([expected], running);
        }
    }

    [Fact]
    public void Scan_WhenMapsContainsEscapedInstallPath_MatchesViaStreamingReader()
    {
        using var directory = TestDirectory.Create();
        var process = directory.Sub("789");
        Directory.CreateDirectory(process);
        File.WriteAllText(Path.Combine(process, "comm"), "wine64-preloader");
        File.WriteAllText(Path.Combine(process, "cmdline"), "wine64-preloader\0");
        File.WriteAllText(Path.Combine(process, "environ"), "");
        File.WriteAllText(
            Path.Combine(process, "maps"),
            "00400000-00401000 r-xp 00000000 00:00 0\n"
            + "7fff0000-7fff1000 rw-p 00000000 00:00 0 [heap]\n"
            + "7f000000-7f001000 r-xp 00000000 08:01 100 /usr/lib/libc.so.6\n"
            + "1000-2000 r-xp 00000000 00:00 123 /games/Blue\\040Archive/BlueArchive.exe\n");

        var running = LinuxProcessScanner.Scan(
            new RunningGameQuery(Family, "/games/Blue Archive"),
            directory.Path,
            CancellationToken.None);

        Assert.Equal(["BlueArchive"], running);
    }

    [Fact]
    public void SelectRunning_PrefersFamilyNamesWhenBothMarkerAndFamilyMatch()
    {
        var helper = Record(
            "winedevice.exe",
            ["winedevice.exe"],
            environment: [(UnixGameProcessMatcher.OwnershipMarkerKey, "blue-archive-jp")]);
        var game = Record(
            "BlueArchive.exe",
            ["wine64-preloader", "S:\\YostarGames\\BlueArchive_JP\\BlueArchive.exe"]);

        var running = LinuxProcessScanner.SelectRunning([helper, game], Query);

        Assert.Equal(["BlueArchive"], running);
    }

    [Theory]
    [InlineData("umu-run")]
    [InlineData("wine")]
    [InlineData("wine64")]
    [InlineData("python3")]
    [InlineData("srt-bwrap")]
    public void SelectRunning_WhenMarkedRunnerOnlyMentionsGameArguments_ReportsRunnerName(string runner)
    {
        var process = Record(runner,
            ["/usr/bin/" + runner, "/games/xldr_BlueArchiveOnline_JP_loader_x64.exe", "BlueArchive.exe"],
            environment: [(UnixGameProcessMatcher.OwnershipMarkerKey, "blue-archive-jp")]);

        Assert.Equal([runner], LinuxProcessScanner.SelectRunning([process], Query));
    }

    [Theory]
    [InlineData("wine-preloader")]
    [InlineData("wine64-preloader")]
    public void SelectRunning_WhenPreloaderExecutesGame_ReportsGameName(string preloader)
    {
        var process = Record(preloader, ["/usr/bin/" + preloader, "/games/BlueArchive.exe"],
            environment: [(UnixGameProcessMatcher.OwnershipMarkerKey, "blue-archive-jp")]);

        Assert.Equal(["BlueArchive"], LinuxProcessScanner.SelectRunning([process], Query));
    }

    [Fact]
    public void SelectRunning_WhenOnlyTheOwnershipMarkerIsPresent_ReportsThatProcess()
    {
        var game = Record(
            "mysuperlonggam",
            ["mysuperlonggamename"],
            environment: [(UnixGameProcessMatcher.OwnershipMarkerKey, "blue-archive-jp")]);

        var running = LinuxProcessScanner.SelectRunning([game], Query);

        Assert.Equal(["mysuperlonggam"], running);
    }

    [Fact]
    public void SelectRunning_WhenAProcessMapsTheInstallDirectory_Matches()
    {
        var game = Record(
            "wine64-preloader",
            ["wine64-preloader"],
            mappedFiles: ["/usr/lib/libc.so.6", "/games/BlueArchive/BlueArchive.exe"]);

        var running = LinuxProcessScanner.SelectRunning(
            [game],
            new RunningGameQuery(Family, InstallDirectory: "/games/BlueArchive"));

        Assert.Equal(["BlueArchive"], running);
    }

    [Fact]
    public void SelectRunning_WhenAProcessMapsASiblingDirectory_ReturnsEmpty()
    {
        var unrelated = Record(
            "wine64-preloader",
            ["wine64-preloader"],
            mappedFiles: ["/games/BlueArchiveBackup/BlueArchive.exe"]);

        Assert.Empty(LinuxProcessScanner.SelectRunning(
            [unrelated],
            new RunningGameQuery(Family, InstallDirectory: "/games/BlueArchive")));
    }

    [Fact]
    public void SelectRunning_WhenForeignSteamProcessMatchesComm_ExcludesByMappedFilesAndArguments()
    {
        var steamByMaps = Record(
            "BlueArchive.exe",
            ["BlueArchive.exe"],
            mappedFiles: ["/home/u/.local/share/Steam/steamapps/common/BlueArchive/BlueArchive.exe"]);
        var steamByWineArg = Record(
            "BlueArchive.exe",
            ["wine64-preloader", @"Z:\home\u\.local\share\Steam\steamapps\common\BlueArchive\BlueArchive.exe"]);
        var query = new RunningGameQuery(Family, InstallDirectory: "/games/BlueArchive_JP");

        Assert.Empty(LinuxProcessScanner.SelectRunning([steamByMaps, steamByWineArg], query));
        Assert.Empty(LinuxProcessScanner.SelectMatchingProcesses([steamByMaps, steamByWineArg], query, excludedProcessId: null));
    }

    [Fact]
    public void SelectRunning_WhenNothingIdentifiesAProcess_ReturnsEmpty()
    {
        var unrelated = Record("vim", ["vim", "/games/BlueArchive/BlueArchive.exe"]);

        Assert.Empty(LinuxProcessScanner.SelectRunning([unrelated], Query));
    }

    [Fact]
    public void SelectMatchingProcesses_ExcludesSpecifiedProcessIdAndKeepsMatchedPids()
    {
        var self = new UnixProcessRecord(
            42, 0, "BlueArchive.exe", ["BlueArchive.exe"], [],
            new Dictionary<string, string>(StringComparer.Ordinal) { [UnixGameProcessMatcher.OwnershipMarkerKey] = "blue-archive-jp" });
        var game = new UnixProcessRecord(
            101, 0, "BlueArchive.exe", ["BlueArchive.exe"], [],
            new Dictionary<string, string>(StringComparer.Ordinal) { [UnixGameProcessMatcher.OwnershipMarkerKey] = "blue-archive-jp" });
        var helper = new UnixProcessRecord(
            102, 0, "xxd-0.xem", ["xxd-0.xem"], [],
            new Dictionary<string, string>(StringComparer.Ordinal) { [UnixGameProcessMatcher.OwnershipMarkerKey] = "blue-archive-jp" });

        var matches = LinuxProcessScanner.SelectMatchingProcesses([self, game, helper], Query, excludedProcessId: 42);

        Assert.Equal(2, matches.Count);
        Assert.Equal(101, matches[0].ProcessId);
        Assert.True(matches[0].IsFamilyName);
        Assert.Equal(102, matches[1].ProcessId);
        Assert.False(matches[1].IsFamilyName);
    }

    [Fact]
    public void SelectRunningProtonBuild_ReturnsTheBuildDeclaredByAMarkedProcess()
    {
        var unmarked = Record("wine", ["wine"], environment: [("PROTONPATH", "/other/proton")]);
        var marked = Record(
            "umu.exe",
            ["umu.exe"],
            environment:
            [
                (UnixGameProcessMatcher.OwnershipMarkerKey, "blue-archive-jp"),
                ("PROTONPATH", "/home/u/.local/share/Steam/compatibilitytools.d/UMU-Proton-10.0-4")
            ]);

        Assert.Equal(
            "/home/u/.local/share/Steam/compatibilitytools.d/UMU-Proton-10.0-4",
            LinuxProcessScanner.SelectRunningProtonBuild([unmarked, marked]));
    }

    [Fact]
    public void Scan_OnLinux_RunsWithoutThrowing()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The scanner reads /proc.");

        _ = LinuxProcessScanner.Scan(Query, CancellationToken.None);
    }

    private static UnixProcessRecord Record(
        string comm,
        string[] arguments,
        string[]? mappedFiles = null,
        (string Key, string Value)[]? environment = null) =>
        new(
            ProcessId: 1,
            ParentProcessId: 0,
            Comm: comm,
            Arguments: arguments,
            MappedFiles: mappedFiles ?? [],
            Environment: environment?.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal)
                ?? new Dictionary<string, string>(StringComparer.Ordinal));
}
