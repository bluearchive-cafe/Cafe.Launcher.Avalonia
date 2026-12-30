using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class DiagnosticsServicesTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task UnifiedLogger_WritesTemplateLiteralBracesRespectsMinimumLevelsAndRoundTripsAllSeverities()
    {
        Assert.Contains("[TestTitle]", await WriteAndReadAsync(l => l.LogAsync(LogEntrySeverity.Info, "TestTitle", "TestMessage"), subDir: "template"), StringComparison.Ordinal);

        const string payload = """{"key":"value"} {0} {LogTitle} {unclosed""";
        var record = Assert.Single(LogEntryReader.Read(await WriteAndReadLinesAsync(l => l.LogAsync(LogEntrySeverity.Warn, "BraceTitle", payload), subDir: "braces")));
        Assert.Equal("WRN", record.SeverityCode);
        Assert.Equal("BraceTitle", record.Title);
        Assert.Equal(payload, record.FirstLineMessage);
        Assert.DoesNotContain("] BraceTitle", string.Join("\n", record.Lines), StringComparison.Ordinal);

        Assert.Contains("[DebugTest]", await WriteAndReadAsync(l => l.LogAsync(LogEntrySeverity.Debug, "DebugTest"), Serilog.Events.LogEventLevel.Verbose, "verbose"), StringComparison.Ordinal);

        var infoText = await WriteAndReadAsync(async l => { await l.LogAsync(LogEntrySeverity.Info, "SeedEvent"); await l.LogAsync(LogEntrySeverity.Debug, "ShouldNotAppear"); }, Serilog.Events.LogEventLevel.Information, "info");
        Assert.Contains("[SeedEvent]", infoText, StringComparison.Ordinal);
        Assert.DoesNotContain("[ShouldNotAppear]", infoText, StringComparison.Ordinal);

        Assert.Contains("[FatalTest]", await WriteAndReadAsync(l => l.LogAsync(LogEntrySeverity.Fatal, "FatalTest", exception: new InvalidOperationException("boom")), Serilog.Events.LogEventLevel.Fatal, "fatal"), StringComparison.Ordinal);

        var severities = Enum.GetValues<LogEntrySeverity>();
        var records = LogEntryReader.Read(await WriteAndReadLinesAsync(async l =>
        {
            foreach (var s in severities)
            {
                await l.LogAsync(s, $"Severity-{s}");
            }
        }, Serilog.Events.LogEventLevel.Verbose, "all-severities")).ToList();
        Assert.Equal(severities.Length, records.Count);
        for (var i = 0; i < severities.Length; i++)
        {
            Assert.Equal($"Severity-{severities[i]}", records[i].Title);
        }

        Assert.All(records, r => Assert.NotNull(r.Timestamp));
        Assert.Equal(severities.Length, records.Select(r => r.SeverityCode).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task LocalDiagnostics_FacadesDirectLoggingAndMinimumLevel_WorkAsExpected()
    {
        var defaultDiag = new LocalDiagnostics();
        Assert.StartsWith(Path.GetTempPath(), defaultDiag.LogFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(LauncherDataRoot.ForCurrentProcess(LauncherProfiles.Cafe.ProductName).Root, defaultDiag.LogFilePath, StringComparison.OrdinalIgnoreCase);

        var lines = await WriteAndReadLinesAsync(async l =>
        {
            var diagnostics = new LocalDiagnostics(l);
            foreach (var severity in Enum.GetValues<LogEntrySeverity>())
            {
                diagnostics.SetMinimumLevel(severity);
                Assert.Equal(severity, diagnostics.MinimumLevel);
            }

            diagnostics.SetMinimumLevel((LogEntrySeverity)999);
            Assert.Equal(LogEntrySeverity.Info, diagnostics.MinimumLevel);
            l.SetMinimumLevel(Serilog.Events.LogEventLevel.Verbose);

            await diagnostics.DebugAsync("DebugFacade", "debug msg");
            await diagnostics.VerboseAsync("VerboseFacade", "verbose msg");
            await diagnostics.MessageAsync("MessageFacade", "message msg");
            await diagnostics.WarningAsync("WarningFacade", "warning msg");
            await diagnostics.ErrorAsync("ErrorFacade", "error msg", new InvalidOperationException("boom"));
            await diagnostics.FatalAsync("FatalFacade", new InvalidOperationException("fatal"));
            await diagnostics.ErrorAsync("ErrorOnlyTitle", new InvalidOperationException("inner failure"));
        }, subDir: "facades");

        foreach (var (code, title) in new[] { ("DBG", "DebugFacade"), ("VRB", "VerboseFacade"), ("INF", "MessageFacade"), ("WRN", "WarningFacade"), ("ERR", "ErrorFacade"), ("FTL", "FatalFacade") })
        {
            Assert.Contains($"[{code}]", Assert.Single(lines, c => c.Contains($"[{title}]", StringComparison.Ordinal)), StringComparison.Ordinal);
        }

        var fullText = string.Join('\n', lines);
        Assert.Contains("[ERR] [ErrorOnlyTitle]", fullText, StringComparison.Ordinal);
        Assert.Contains("inner failure", fullText, StringComparison.Ordinal);

        WithSharedLogger(null, () =>
        {
            var text = WriteAndRead(l => new LocalDiagnostics(l).LogMessage(LogEntrySeverity.Warn, "InstanceSync", "direct payload"), "instance-sync");
            Assert.Contains("[WRN] [InstanceSync]", text, StringComparison.Ordinal);
            Assert.Contains("direct payload", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void RunSession_LogsLifecycleAndRethrowsOnCrash()
    {
        var ran = false;
        var okText = WriteAndRead(l => Program.RunSession(l, () => ran = true), "session-ok");
        Assert.True(ran);
        Assert.Contains("Session started", okText, StringComparison.Ordinal);
        Assert.Contains("Session ended", okText, StringComparison.Ordinal);

        InvalidOperationException? thrown = null;
        var crashText = WriteAndRead(l => thrown = Assert.Throws<InvalidOperationException>(() => Program.RunSession(l, () => throw new InvalidOperationException("fatal"))), "session-crash");
        Assert.Equal("fatal", thrown!.Message);
        Assert.Contains("Session started", crashText, StringComparison.Ordinal);
        Assert.DoesNotContain("Session ended", crashText, StringComparison.Ordinal);
        Assert.Contains("[Main]", crashText, StringComparison.Ordinal);
        Assert.Contains("fatal", crashText, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveActiveLogFile_AndExistingLogFiles_HandleRotationAndNonLogSiblings()
    {
        Assert.Null(UnifiedLogger.ResolveActiveLogFile(Path.Combine(tempDir, "empty", "unified.log")));
        Assert.Null(UnifiedLogger.ResolveActiveLogFile(""));

        var d1 = CreateSubDir("rot-only");
        var stem1 = Path.Combine(d1, "unified.log");
        var rot1 = WriteFile(d1, "unified_001.log", "rotated content");
        Assert.False(File.Exists(stem1));
        Assert.Equal(rot1, UnifiedLogger.ResolveActiveLogFile(stem1));

        var d2 = CreateSubDir("stem-only");
        var stem2 = WriteFile(d2, "unified.log", "current content");
        Assert.Equal(stem2, UnifiedLogger.ResolveActiveLogFile(stem2));

        var d3 = CreateSubDir("stem-older");
        var stem3 = WriteFile(d3, "unified.log", "before", TimeSpan.FromHours(-2));
        Assert.Equal(WriteFile(d3, "unified_001.log", "after", TimeSpan.Zero), UnifiedLogger.ResolveActiveLogFile(stem3));

        // 序号是权威信号，即使更高序号的 mtime 更旧也应胜出。
        var d4 = CreateSubDir("multi-rot");
        var stem4 = WriteFile(d4, "unified.log", "gen0", TimeSpan.Zero);
        WriteFile(d4, "unified_001.log", "gen1", TimeSpan.FromMinutes(-3));
        Assert.Equal(WriteFile(d4, "unified_003.log", "gen3", TimeSpan.FromMinutes(-10)), UnifiedLogger.ResolveActiveLogFile(stem4));

        var d5 = CreateSubDir("siblings");
        var stem5 = WriteFile(d5, "unified.log", "current");
        WriteFile(d5, "unified_001.log", "rotated");
        WriteFile(d5, "unified.log.bak", "backup");
        WriteFile(d5, "unified_notes.log", "notes");
        var files = UnifiedLogger.ExistingLogFiles(stem5);
        Assert.Equal(2, files.Count);
        Assert.Contains(files, p => string.Equals(Path.GetFileName(p), "unified.log", StringComparison.Ordinal));
        Assert.Contains(files, p => string.Equals(Path.GetFileName(p), "unified_001.log", StringComparison.Ordinal));
    }

    [Fact]
    public void DefaultAndDetachedDiagnostics_OwnTheirCreatedLoggers()
    {
        using (var defaultDiagnostics = new LocalDiagnostics())
        {
            Assert.True(defaultDiagnostics.OwnsLoggerForTests);
        }

        var detached = LauncherLog.CreateDetached();
        var local = Assert.IsType<LocalDiagnostics>(detached);
        Assert.True(local.OwnsLoggerForTests);
        Assert.IsAssignableFrom<IDisposable>(detached).Dispose();
    }

    [Fact]
    public void LocalDiagnostics_OwnershipDisposalAndSingleFallbackCallSiteContract()
    {
        var ownedDisposed = false;
        LocalDiagnostics.Owning(new UnifiedLogger(Path.Combine(tempDir, "fallback-owned"), buildIdentity: null, onDisposed: () => ownedDisposed = true)).Dispose();
        Assert.True(ownedDisposed, "兜底日志器没有随门面一起释放，这条 Serilog 管道会永久泄漏。");

        var injectedDisposed = false;
        using var injected = new UnifiedLogger(Path.Combine(tempDir, "fallback-injected"), buildIdentity: null, onDisposed: () => injectedDisposed = true);
        new LocalDiagnostics(injected).Dispose();
        Assert.False(injectedDisposed, "门面释放了注入进来的日志器：它的所有者是进程，不是门面。");

        Assert.Throws<ArgumentNullException>(() => LocalDiagnostics.Owning(null!));

        var callSites = new[] { TestRepository.CorePath, TestRepository.HostPath, TestRepository.PresentationPath }
            .SelectMany(root => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && File.ReadAllText(p).Contains("LocalDiagnostics.Owning(", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(TestRepository.Root, p))
            .ToArray();
        Assert.Equal([Path.Combine("src", "Cafe.Launcher.Core", "Composition", "LauncherCoreServiceCollectionExtensions.cs")], callSites);
    }

    [Fact]
    public async Task LocalDiagnostics_SharedLogger_RegistersFirstAndRoutesSyncAndAsyncLogs()
    {
        LocalDiagnostics.LogSync(LogEntrySeverity.Debug, "SyncDebug", "sync msg");
        LocalDiagnostics.LogSync("SyncInfo", "info msg");

        WithSharedLogger(null, () =>
        {
            using var first = new UnifiedLogger(Path.Combine(tempDir, "shared-first"));
            using var second = new UnifiedLogger(Path.Combine(tempDir, "shared-second"));
            Assert.True(LocalDiagnostics.RegisterSharedLogger(first));
            Assert.Same(first, LocalDiagnostics.SharedLoggerForTests);
            Assert.False(LocalDiagnostics.RegisterSharedLogger(second));
            Assert.Same(first, LocalDiagnostics.SharedLoggerForTests);
        });

        await WithSharedLoggerAsync(null, async () =>
        {
            await LocalDiagnostics.LogAsync(LogEntrySeverity.Info, "FallbackAsync", "no shared logger");
            var text = await WriteAndReadAsync(l => { LocalDiagnostics.SharedLoggerForTests = l; return LocalDiagnostics.LogAsync(LogEntrySeverity.Warn, "SharedAsync", "shared async payload"); }, subDir: "shared-async");
            Assert.Contains("[WRN] [SharedAsync]", text, StringComparison.Ordinal);
            Assert.Contains("shared async payload", text, StringComparison.Ordinal);
        });

        WithSharedLogger(null, () =>
        {
            var text = WriteAndRead(l =>
            {
                LocalDiagnostics.SharedLoggerForTests = l;
                LocalDiagnostics.LogSync("SharedSyncInfo", "sync info payload");
                LocalDiagnostics.LogSync(LogEntrySeverity.Error, "SharedSyncError", "sync error payload");
            }, "shared-sync");
            Assert.Contains("[INF] [SharedSyncInfo]", text, StringComparison.Ordinal);
            Assert.Contains("sync info payload", text, StringComparison.Ordinal);
            Assert.Contains("[ERR] [SharedSyncError]", text, StringComparison.Ordinal);
            Assert.Contains("sync error payload", text, StringComparison.Ordinal);
        });
    }

    private string CreateSubDir(string name)
    {
        var dir = Path.Combine(tempDir, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string WriteFile(string dir, string name, string content, TimeSpan? ageOffset = null)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        if (ageOffset is { } offset)
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.Add(offset));
        }

        return path;
    }

    [Fact]
    public void UnifiedLogger_Dispose_IsIdempotentAndThreadSafe()
    {
        var callbacks = 0;
        var logger = new UnifiedLogger(tempDir, buildIdentity: null, onDisposed: () => Interlocked.Increment(ref callbacks));

        Parallel.For(0, 32, _ => logger.Dispose());

        Assert.Equal(1, callbacks);
    }

    [Fact]
    public void LogEntryReader_ReadsBracketedHeaderWithMessage_AndLegacyLines()
    {
        var records = LogEntryReader.Read(
            [
                "2026-06-22T00:27:57.0000000+08:00 [INF] [GameLaunch] Game launched",
                "second line",
                "2026-06-22T00:28:00.0000000+08:00 [INF] [Session] Session ended",
                "2026-06-22T00:29:00.0000000+08:00 [ERR] Legacy title"
            ]).ToArray();

        Assert.Equal(3, records.Length);
        Assert.Equal("GameLaunch", records[0].Title);
        Assert.Equal("Game launched", records[0].FirstLineMessage);
        Assert.Equal("Session", records[1].Title);
        Assert.Equal("Session ended", records[1].FirstLineMessage);
        Assert.Equal("Legacy title", records[2].Title);
        Assert.Equal("", records[2].FirstLineMessage);
    }

    private string WriteAndRead(Action<UnifiedLogger> write, string? subDir = null)
    {
        using var logger = new UnifiedLogger(subDir is null ? tempDir : Path.Combine(tempDir, subDir));
        write(logger);
        logger.Dispose();
        return File.ReadAllText(logger.LogFilePath);
    }

    private async Task<string> WriteAndReadAsync(Func<UnifiedLogger, Task> write, Serilog.Events.LogEventLevel? minLevel = null, string? subDir = null) =>
        string.Join('\n', await WriteAndReadLinesAsync(write, minLevel, subDir));

    private async Task<string[]> WriteAndReadLinesAsync(Func<UnifiedLogger, Task> write, Serilog.Events.LogEventLevel? minLevel = null, string? subDir = null)
    {
        using var logger = new UnifiedLogger(subDir is null ? tempDir : Path.Combine(tempDir, subDir));
        if (minLevel is { } level)
        {
            logger.SetMinimumLevel(level);
        }

        await write(logger);
        logger.Dispose();
        return File.ReadAllLines(logger.LogFilePath);
    }

    private static void WithSharedLogger(UnifiedLogger? replacement, Action body)
    {
        var saved = LocalDiagnostics.SharedLoggerForTests;
        try { LocalDiagnostics.SharedLoggerForTests = replacement; body(); }
        finally { LocalDiagnostics.SharedLoggerForTests = saved; }
    }

    private static async Task WithSharedLoggerAsync(UnifiedLogger? replacement, Func<Task> body)
    {
        var saved = LocalDiagnostics.SharedLoggerForTests;
        try { LocalDiagnostics.SharedLoggerForTests = replacement; await body(); }
        finally { LocalDiagnostics.SharedLoggerForTests = saved; }
    }

    public void Dispose() => tempDir.Dispose();
}
