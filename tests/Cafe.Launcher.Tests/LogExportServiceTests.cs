using System.IO.Compression;
using System.Text.Json;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class LogExportServiceTests : IDisposable
{
    private const string SampleLogLine = "2026-09-09T10:00:00.0000000+08:00 [INF] [Test] Entry\n";
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task ExportAsync_WritesArchiveToSpecifiedDirectory()
    {
        var exportDir = Path.Combine(tempDir, "selected");
        using var logger = new UnifiedLogger(Path.Combine(tempDir, "source"));
        await logger.LogAsync(LogEntrySeverity.Info, "Test log");
        logger.Dispose();

        var zipPath = await CreateService(logger).ExportAsync(exportDir, LogExportOptions.Default);

        Assert.Equal(exportDir, Path.GetDirectoryName(zipPath));
        Assert.StartsWith("cafe-launcher-logs-", Path.GetFileName(zipPath), StringComparison.Ordinal);
        Assert.True(File.Exists(zipPath));
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == "logs/launcher.log");
        Assert.Contains(zip.Entries, e => e.FullName == "system-info.json");
    }

    [Fact]
    public async Task ExportAsync_OnLinux_AddsTheLinuxProcessSnapshotEntry()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The /proc snapshot is Linux-only.");
        var logger = WriteDeterministicLog("snapshot-source", $"{DateTimeOffset.Now:O} [INF] [Test] Entry\n");
        var zipPath = await CreateService(logger).ExportAsync(Path.Combine(tempDir, "snapshot-selected"), LogExportOptions.Default);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == LinuxProcessSnapshot.EntryName);
    }

    [Theory]
    [InlineData("logs", LauncherPaths.RunnerOutputFileName, "[out] prefix initialized\n", "[out] prefix initialized\n")]
    [InlineData("logs", LauncherPaths.UpdateApplyLogFileName, "Apply completed\n", "Apply completed")]
    [InlineData("diagnostics", LauncherPaths.CompatibilityEnvironmentFileName, "{\"schemaVersion\":1,\"prefixPath\":\"/home/u/pfx\",\"findings\":[]}", "prefixPath")]
    [InlineData("diagnostics", LauncherPaths.PrefixMetadataFileName, "{\"schemaVersion\":1,\"prefixPath\":\"/home/u/pfx\",\"launchCount\":1}", "launchCount")]
    public async Task ExportAsync_WithOptionalDiagnosticArtifact_IncludesIt(string folder, string fileName, string content, string expectedSubstring)
    {
        var dataRootPath = Path.Combine(tempDir, $"artifact-{Path.GetFileNameWithoutExtension(fileName)}");
        var targetDir = Path.Combine(dataRootPath, folder);
        Directory.CreateDirectory(targetDir);
        File.WriteAllText(Path.Combine(targetDir, fileName), content);
        var logger = WriteDeterministicLog($"source-{fileName}", SampleLogLine);

        var zipPath = await CreateService(logger, TestDataRoot.ForDirectory(dataRootPath))
            .ExportAsync(Path.Combine(tempDir, $"out-{fileName}"), LogExportOptions.Default);
        Assert.Contains(expectedSubstring, ReadEntry(zipPath, $"{folder}/{fileName}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_WithProtonBuildDiscovery_RecordsTheDiscoveredBuilds()
    {
        var dataRoot = Path.Combine(tempDir, "proton-data");
        var tools = Path.Combine(tempDir, "compatibilitytools.d");
        var build = Path.Combine(tools, "GE-Proton9-1");
        Directory.CreateDirectory(dataRoot);
        Directory.CreateDirectory(build);
        File.WriteAllText(Path.Combine(build, "proton"), "#!/bin/sh\n");
        var logger = WriteDeterministicLog("proton-source", SampleLogLine);

        var zipPath = await CreateService(logger, TestDataRoot.ForDirectory(dataRoot), proton: new ProtonBuildDiscovery([tools]))
            .ExportAsync(Path.Combine(tempDir, "proton-selected"), LogExportOptions.Default);

        using var doc = JsonDocument.Parse(ReadEntry(zipPath, "system-info.json"));
        Assert.Equal("GE-Proton9-1", doc.RootElement.GetProperty("protonBuilds")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void DefaultExportDirectory_UsesProductDataExportFolder()
    {
        var dataRoot = tempDir.DataRoot;
        using var logger = new UnifiedLogger(Path.Combine(tempDir, "directory-probe"));
        Assert.Equal(Path.Combine(dataRoot.Root, LauncherDataRoot.DiagnosticsFolderName, LauncherDataRoot.LogExportsFolderName), dataRoot.LogExportDirectory);
        Assert.EndsWith("log-exports", dataRoot.LogExportDirectory, StringComparison.Ordinal);
        Assert.Equal(dataRoot.LogExportDirectory, CreateService(logger, dataRoot, new CrashReportStore(dataRoot)).DefaultExportDirectory);
    }

    [Fact]
    public async Task ExportAsync_WithOnlyARotatedLog_UsesTheRotatedFileAsTheCurrentLog()
    {
        var logDir = Path.Combine(tempDir, "rotated-only");
        using var logger = new UnifiedLogger(logDir);
        Directory.CreateDirectory(logDir);
        File.WriteAllText(Path.Combine(logDir, "launcher_001.log"), $"{DateTimeOffset.Now.AddMinutes(-1):O} [INF] [Test] Rotated entry\n");

        var zipPath = await CreateService(logger).ExportAsync(Path.Combine(tempDir, "rotated-only-selected"), LogExportOptions.Default);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains("Rotated entry", ReadEntry(zipPath, "logs/launcher.log"), StringComparison.Ordinal);
        Assert.DoesNotContain(zip.Entries, e => e.FullName == "logs/launcher_001.log");
    }

    [Fact]
    public async Task ExportAsync_WhenCurrentLogIsMissing_Throws()
    {
        using var logger = new UnifiedLogger(Path.Combine(tempDir, "missing-source"));
        var dest = Path.Combine(tempDir, "selected");
        await Assert.ThrowsAsync<FileNotFoundException>(() => CreateService(logger).ExportAsync(dest, LogExportOptions.Default));
        Assert.Empty(Directory.GetFiles(dest));
    }

    [Fact]
    public async Task ExportAsync_WhenCancellationIsRequested_LeavesNoArchive()
    {
        var logger = WriteDeterministicLog("cancelled-source", $"{DateTimeOffset.Now:O} [INF] [Test] Entry\n");
        var dest = Path.Combine(tempDir, "cancelled-selected");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateService(logger).ExportAsync(dest, LogExportOptions.Default, cts.Token));
        Assert.Empty(Directory.GetFiles(dest));
    }

    [Fact]
    public async Task ExportAsync_WithoutRange_CopiesLogVerbatim()
    {
        const string content = "2026-09-01T10:00:00.0000000+08:00 [INF] [Test] Old entry\n";
        var zipPath = await CreateService(WriteDeterministicLog("verbatim-source", content))
            .ExportAsync(Path.Combine(tempDir, "verbatim-selected"), LogExportOptions.Default);
        Assert.Equal(content, ReadEntry(zipPath, "logs/launcher.log"));
    }

    [Fact]
    public async Task ExportAsync_WithPresetRange_KeepsOnlyEntriesInsideTheWindow()
    {
        var now = DateTimeOffset.Now;
        var content =
            $"{now.AddHours(-2):O} [INF] [Test] Old entry\n" +
            $"{now.AddHours(-2).AddSeconds(1):O} [ERR] [Test] Old failure\nold stack line\n" +
            $"{now.AddMinutes(-5):O} [INF] [Test] Recent entry\nrecent detail line\n" +
            $"{now.AddMinutes(-4):O} [WRN] [Test] Recent warning\n" +
            $"{now.AddHours(1):O} [INF] [Test] Future entry\n";
        var zipPath = await CreateService(WriteDeterministicLog("range-source", content))
            .ExportAsync(Path.Combine(tempDir, "range-selected"), new LogExportOptions { Range = LogExportRangePreset.LastHour });

        var filtered = ReadEntry(zipPath, "logs/launcher.log");
        Assert.Contains("Recent entry", filtered, StringComparison.Ordinal);
        Assert.Contains("recent detail line", filtered, StringComparison.Ordinal);
        Assert.Contains("Recent warning", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("Old entry", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("old stack line", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("Future entry", filtered, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_WithRangeMatchingNothing_KeepsTheLogEntry()
    {
        var zipPath = await CreateService(WriteDeterministicLog("empty-range-source", "2026-09-01T10:00:00.0000000+08:00 [INF] [Test] Old entry\n"))
            .ExportAsync(Path.Combine(tempDir, "empty-range-selected"), new LogExportOptions { Range = LogExportRangePreset.LastHour });
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == "logs/launcher.log");
        Assert.Contains(zip.Entries, e => e.FullName == "system-info.json");
        Assert.Equal("", ReadEntry(zipPath, "logs/launcher.log"));
    }

    [Fact]
    public async Task ExportAsync_WhenTheRotatedGenerationIsOutsideTheWindow_KeepsOnlyTheCurrentLog()
    {
        var now = DateTimeOffset.Now;
        var logger = WriteDeterministicLog("rotated-source", $"{now.AddHours(-2):O} [INF] [Test] Old entry\n");
        File.WriteAllText(Path.Combine(tempDir, "rotated-source", "launcher_001.log"), $"{now.AddMinutes(-5):O} [INF] [Test] Recent entry\n");

        var zipPath = await CreateService(logger).ExportAsync(Path.Combine(tempDir, "rotated-selected"), new LogExportOptions { Range = LogExportRangePreset.LastHour });
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == "logs/launcher.log");
        Assert.DoesNotContain(zip.Entries, e => e.FullName == "logs/launcher_000.log");
        Assert.Contains("Recent entry", ReadEntry(zipPath, "logs/launcher.log"), StringComparison.Ordinal);
        Assert.DoesNotContain("Old entry", ReadEntry(zipPath, "logs/launcher.log"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_WhenTheStemIsTheOlderGeneration_KeepsItAsGenerationZero()
    {
        var logger = WriteDeterministicLog("base-then-rotated", "Older generation\n");
        File.WriteAllText(Path.Combine(tempDir, "base-then-rotated", "launcher_001.log"), "Current entry\n");

        var zipPath = await CreateService(logger).ExportAsync(Path.Combine(tempDir, "base-then-rotated-selected"), LogExportOptions.Default);
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Single(zip.Entries, e => e.FullName == "logs/launcher.log");
        Assert.Equal("Current entry\n", ReadEntry(zipPath, "logs/launcher.log"));
        Assert.Equal("Older generation\n", ReadEntry(zipPath, "logs/launcher_000.log"));
    }

    [Fact]
    public async Task ExportAsync_WithCrashReports_AddsArtifactsInsideTheWindow()
    {
        var dataRoot = TestDataRoot.ForDirectory(Path.Combine(tempDir, "crash-data"));
        var crashDir = dataRoot.CrashReportsDirectory;
        Directory.CreateDirectory(crashDir);
        var recent = Path.Combine(crashDir, "CR-20260909-120000-ABCD.json");
        var recentAdd = Path.ChangeExtension(recent, ".additional.log");
        var old = Path.Combine(crashDir, "CR-20260901-120000-ABCD.json");
        File.WriteAllText(recent, "{}");
        File.WriteAllText(old, "{}");
        File.WriteAllText(recentAdd, "secondary failure");
        var stamp = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(recent, stamp);
        File.SetLastWriteTimeUtc(recentAdd, stamp);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        var logger = WriteDeterministicLog("crash-source", $"{DateTimeOffset.Now.AddMinutes(-5):O} [INF] [Test] Entry\n");
        var zipPath = await CreateService(logger, dataRoot).ExportAsync(
            Path.Combine(tempDir, "crash-selected"),
            new LogExportOptions { Range = LogExportRangePreset.Last24Hours, IncludeCrashReports = true });

        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == "diagnostics/crash-reports/CR-20260909-120000-ABCD.json");
        Assert.Contains(zip.Entries, e => e.FullName == "diagnostics/crash-reports/CR-20260909-120000-ABCD.additional.log");
        Assert.DoesNotContain(zip.Entries, e => e.FullName == "diagnostics/crash-reports/CR-20260901-120000-ABCD.json");
    }

    [Fact]
    public void GetCrashReportDirectories_WithCustomRoot_ReturnsPrimaryUnderDiagnosticsAndTempFallback()
    {
        var customRoot = Path.Combine(tempDir, "root");
        var dirs = new CrashReportStore(tempDir.DataRoot).GetCrashReportDirectories(customRoot).ToList();
        Assert.Equal([new LauncherDataRoot(customRoot).CrashReportsDirectory, CrashReportStore.DefaultFallbackDirectory], dirs);
    }

    [Fact]
    public async Task ExportAsync_WhenLocatorSuppliesCustomDirectory_CollectsCrashReportsFromIt()
    {
        var customDir = Path.Combine(tempDir, "custom-crash-location");
        Directory.CreateDirectory(customDir);
        var report = Path.Combine(customDir, "CR-20260909-120000-ABCD.json");
        File.WriteAllText(report, "{}");
        File.SetLastWriteTimeUtc(report, DateTime.UtcNow.AddHours(-1));
        var logger = WriteDeterministicLog("locator-source", $"{DateTimeOffset.Now.AddMinutes(-5):O} [INF] [Test] Entry\n");

        var zipPath = await CreateService(logger, locator: new StubCrashReportLocator(customDir)).ExportAsync(
            Path.Combine(tempDir, "locator-selected"),
            new LogExportOptions { Range = LogExportRangePreset.Last24Hours, IncludeCrashReports = true });
        using var zip = ZipFile.OpenRead(zipPath);
        Assert.Contains(zip.Entries, e => e.FullName == "diagnostics/crash-reports/CR-20260909-120000-ABCD.json");
    }

    [Fact]
    public async Task ExportAsync_WithUserData_BundlesLauncherAndGameStateFilesOnly()
    {
        var dataRoot = TestDataRoot.ForDirectory(Path.Combine(tempDir, "user-data-root"));
        Directory.CreateDirectory(dataRoot.Root);
        Directory.CreateDirectory(dataRoot.GameDataDirectory);
        File.WriteAllText(dataRoot.SettingsPath, "{\"schemaVersion\":1}");
        File.WriteAllText(dataRoot.GameSettingsPath, "{\"schemaVersion\":1}");
        File.WriteAllText(dataRoot.DownloadStatePath, "{\"schemaVersion\":1}");
        File.WriteAllText(dataRoot.NoticeStatePath, "{\"schemaVersion\":1,\"hashes\":[]}");
        string[] excluded = ["cache", "compatibility", "diagnostics"];
        foreach (var ex in excluded)
        {
            var dir = Path.Combine(dataRoot.Root, ex);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "payload.bin"), "binary");
        }

        var zipPath = await CreateService(WriteDeterministicLog("user-data-source", SampleLogLine), dataRoot)
            .ExportAsync(Path.Combine(tempDir, "user-data-selected"), new LogExportOptions { IncludeUserData = true });

        using var zip = ZipFile.OpenRead(zipPath);
        var gamePrefix = $"user-data/games/{dataRoot.GameId}";
        Assert.Contains(zip.Entries, e => e.FullName == "user-data/settings.json");
        Assert.Contains(zip.Entries, e => e.FullName == $"{gamePrefix}/settings.json");
        Assert.Contains(zip.Entries, e => e.FullName == $"{gamePrefix}/download-state.json");
        Assert.Contains(zip.Entries, e => e.FullName == $"{gamePrefix}/shown-notices.json");
        foreach (var ex in excluded)
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith($"user-data/{ex}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExportAsync_WhenARequestedCrashReportCannotBeRead_RecordsItAsSkipped()
    {
        var dataRoot = TestDataRoot.ForDirectory(Path.Combine(tempDir, "skipped-data"));
        var crashDir = dataRoot.CrashReportsDirectory;
        Directory.CreateDirectory(crashDir);
        const string lockedName = "CR-20260909-120000-ABCD.json", readableName = "CR-20260909-130000-ABCD.json";
        var lockedReport = Path.Combine(crashDir, lockedName);
        File.WriteAllText(lockedReport, "{}");
        File.WriteAllText(Path.Combine(crashDir, readableName), "{}");

        var logDir = Path.Combine(tempDir, "skipped-source");
        Directory.CreateDirectory(logDir);
        var logPath = Path.Combine(logDir, LauncherPaths.UnifiedLogFileName);
        File.WriteAllText(logPath, SampleLogLine);
        using var logger = new UnifiedLogger(logDir);
        var service = CreateService(logger, dataRoot);

        string zipPath;
        using (File.Open(lockedReport, FileMode.Open, FileAccess.Read, FileShare.None))
            zipPath = await service.ExportAsync(Path.Combine(tempDir, "skipped-selected"), new LogExportOptions { IncludeCrashReports = true });

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(lockedName, StringComparison.Ordinal));
            Assert.Contains(zip.Entries, e => e.FullName.EndsWith(readableName, StringComparison.Ordinal));
        }

        using var doc = JsonDocument.Parse(ReadEntry(zipPath, "system-info.json"));
        var entry = Assert.Single(doc.RootElement.GetProperty("export").GetProperty("skipped").EnumerateArray().ToArray(),
            item => item.GetProperty("entry").GetString() == $"diagnostics/crash-reports/{lockedName}");
        Assert.Equal("IOException", entry.GetProperty("reason").GetString());

        logger.Dispose();
        var diagnostics = File.ReadAllText(logPath);
        Assert.Contains("[LogExport]", diagnostics, StringComparison.Ordinal);
        Assert.Contains($"Skipped diagnostics/crash-reports/{lockedName}", diagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_WritesExportMetadataIntoSystemInfo()
    {
        var dataRoot = TestDataRoot.ForDirectory(Path.Combine(tempDir, "metadata-data"));
        Directory.CreateDirectory(dataRoot.Root);
        File.WriteAllText(dataRoot.SettingsPath, "{}");
        var zipPath = await CreateService(WriteDeterministicLog("metadata-source", SampleLogLine), dataRoot)
            .ExportAsync(Path.Combine(tempDir, "metadata-selected"), new LogExportOptions { Range = LogExportRangePreset.Last7Days, IncludeUserData = true });

        using var doc = JsonDocument.Parse(ReadEntry(zipPath, "system-info.json"));
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(TimeSpan.Zero, DateTimeOffset.Parse(doc.RootElement.GetProperty("timestamp").GetString()!, CultureInfo.InvariantCulture).Offset);
        var export = doc.RootElement.GetProperty("export");
        Assert.Equal(TimeSpan.Zero, DateTimeOffset.Parse(export.GetProperty("from").GetString()!, CultureInfo.InvariantCulture).Offset);
        Assert.Equal(TimeSpan.Zero, DateTimeOffset.Parse(export.GetProperty("to").GetString()!, CultureInfo.InvariantCulture).Offset);
        Assert.Equal("Last7Days", export.GetProperty("range").GetString());
        Assert.False(export.GetProperty("includeCrashReports").GetBoolean());
        Assert.True(export.GetProperty("includeUserData").GetBoolean());
        var entries = export.GetProperty("entries").EnumerateArray().Select(i => i.GetString()).ToArray();
        Assert.Contains("logs/launcher.log", entries);
        Assert.Contains("user-data/settings.json", entries);
    }

    [Fact]
    public async Task ExportAsync_WithPresetRange_FiltersUpdateApplyLogToWindow()
    {
        var now = DateTimeOffset.UtcNow;
        var dataRoot = TestDataRoot.ForDirectory(Path.Combine(tempDir, "update-window-data"));
        Directory.CreateDirectory(dataRoot.LogDirectory);
        File.WriteAllText(
            dataRoot.UpdateApplyLogPath,
            $"{now.AddDays(-10):O} Old update entry\n{now.AddMinutes(-5):O} Recent update entry\n");
        var logger = WriteDeterministicLog("update-window-source", $"{now.AddMinutes(-5):O} [INF] [Test] Entry\n");

        var zipPath = await CreateService(logger, dataRoot).ExportAsync(
            Path.Combine(tempDir, "update-window-selected"),
            new LogExportOptions { Range = LogExportRangePreset.LastHour });

        var exported = ReadEntry(zipPath, "logs/update-apply.log");
        Assert.Contains("Recent update entry", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("Old update entry", exported, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportAsync_RecordsTheDesktopSessionInSystemInfo()
    {
        const string variable = "XDG_SESSION_TYPE";
        var original = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, "wayland");
        try
        {
            var dataRoot = Path.Combine(tempDir, "session-data");
            Directory.CreateDirectory(dataRoot);
            var zipPath = await CreateService(WriteDeterministicLog("session-source", SampleLogLine), TestDataRoot.ForDirectory(dataRoot))
                .ExportAsync(Path.Combine(tempDir, "session-selected"), LogExportOptions.Default);

            using var doc = JsonDocument.Parse(ReadEntry(zipPath, "system-info.json"));
            Assert.Equal("wayland", doc.RootElement.GetProperty("session").GetProperty("type").GetString());
        }
        finally { Environment.SetEnvironmentVariable(variable, original); }
    }

    [Fact]
    public async Task ExportAsync_WithAGraphicsProbe_RecordsTheGpuAndOpenGlLines()
    {
        var dataRoot = Path.Combine(tempDir, "graphics-data");
        Directory.CreateDirectory(dataRoot);
        var probe = new GraphicsInfoProbe((tool, _, _) => tool == "vulkaninfo" ? "GPU0:\n\tdeviceName = Test GPU\n" : "OpenGL renderer string: Test Renderer\n");
        var zipPath = await CreateService(WriteDeterministicLog("graphics-source", SampleLogLine), TestDataRoot.ForDirectory(dataRoot), graphics: probe)
            .ExportAsync(Path.Combine(tempDir, "graphics-selected"), LogExportOptions.Default);

        using var doc = JsonDocument.Parse(ReadEntry(zipPath, "system-info.json"));
        var graphics = doc.RootElement.GetProperty("graphics");
        Assert.Contains("deviceName = Test GPU", graphics.GetProperty("vulkan").GetString(), StringComparison.Ordinal);
        Assert.Contains("Test Renderer", graphics.GetProperty("opengl").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HasLogEntriesAsync_RespectsRangeWindowAndMissingOrEmptyFiles()
    {
        var now = DateTimeOffset.Now;
        var lastHour = new LogExportOptions { Range = LogExportRangePreset.LastHour };

        Assert.True(await CreateService(WriteDeterministicLog("probe-in",
            $"{now.AddHours(-2):O} [INF] [Test] Old\n{now.AddMinutes(-5):O} [INF] [Test] Recent\n")).HasLogEntriesAsync(lastHour));
        Assert.False(await CreateService(WriteDeterministicLog("probe-out",
            $"{now.AddHours(-2):O} [INF] [Test] Old\n")).HasLogEntriesAsync(lastHour));
        Assert.True(await CreateService(WriteDeterministicLog("probe-unbounded",
            "2026-09-01T10:00:00.0000000+08:00 [INF] [Test] Old\n")).HasLogEntriesAsync(LogExportOptions.Default));
        Assert.False(await CreateService(WriteDeterministicLog("probe-empty", "")).HasLogEntriesAsync(LogExportOptions.Default));

        using var missing = new UnifiedLogger(Path.Combine(tempDir, "probe-missing"));
        Assert.False(await CreateService(missing).HasLogEntriesAsync(lastHour));
    }

    private LogExportService CreateService(
        UnifiedLogger logger,
        LauncherDataRoot? dataRoot = null,
        ICrashReportLocator? locator = null,
        GraphicsInfoProbe? graphics = null,
        ProtonBuildDiscovery? proton = null)
    {
        var resolvedDataRoot = dataRoot ?? tempDir.DataRoot;
        return new(new LocalDiagnostics(logger), resolvedDataRoot,
            locator ?? new CrashReportStore(resolvedDataRoot), graphics, proton);
    }

    private UnifiedLogger WriteDeterministicLog(string directoryName, string content)
    {
        var logDir = Path.Combine(tempDir, directoryName);
        Directory.CreateDirectory(logDir);
        var logger = new UnifiedLogger(logDir);
        logger.Dispose();
        File.WriteAllText(logger.LogFilePath, content);
        return logger;
    }

    private static string ReadEntry(string zipPath, string entryName)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        using var reader = new StreamReader(zip.Entries.Single(i => i.FullName == entryName).Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public void Dispose() => tempDir.Dispose();

    private sealed class StubCrashReportLocator(params string[] directories) : ICrashReportLocator
    {
        public IEnumerable<string> GetCrashReportDirectories(string userDataRoot) => directories;
    }
}
