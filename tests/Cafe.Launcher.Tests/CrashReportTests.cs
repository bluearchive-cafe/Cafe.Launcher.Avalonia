using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class CrashReportTests : IDisposable
{
    private readonly TestDirectory tempDirectory = TestDirectory.Create();

    [Fact]
    public void Create_SanitizesUserProfileAndFallsBackWhenPrimaryDirectoryIsBlocked()
    {
        var store = new CrashReportStore(TestDataRoot.ForDirectory(tempDirectory), buildIdentity: Constants.BuildInfo.Identity);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var report = store.Create(CrashOrigin.Main, new InvalidOperationException(Path.Combine(userProfile, "private", "file.txt")));
        var restored = CrashReportStore.TryRead(report.SnapshotPath);
        var persistedText = File.ReadAllText(report.SnapshotPath, Encoding.UTF8);

        Assert.NotNull(restored);
        Assert.Equal(report.Id, restored!.Id);
        Assert.Equal("Main", restored.Source);
        Assert.Equal(Constants.BuildInfo.CommitSha, restored.BuildSha);
        Assert.Equal(report.SnapshotPath, restored.SnapshotPath);
        Assert.Contains($"Commit: {Constants.BuildInfo.CommitSha}", restored.TechnicalDetails, StringComparison.Ordinal);
        Assert.Contains("%USERPROFILE%", restored.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain(userProfile, restored.TechnicalDetails, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(userProfile, persistedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(userProfile.Replace("\\", "\\\\", StringComparison.Ordinal), persistedText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(nameof(CrashReport.SnapshotPath), persistedText, StringComparison.Ordinal);

        var fallbackPath = Path.Combine(tempDirectory, "fallback");
        var fallbackReport = new CrashReportStore(TestDataRoot.ForDirectory(WriteBlocker("blocked")), fallbackPath)
            .Create(CrashOrigin.DiagnosticsInitialization, new IOException("primary unavailable"));
        Assert.StartsWith(fallbackPath, fallbackReport.SnapshotPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(fallbackReport.SnapshotPath));
    }

    [Theory]
    [InlineData(CrashOrigin.Main, "Main")]
    [InlineData(CrashOrigin.AppDomainUnhandledException, "AppDomain.UnhandledException")]
    [InlineData(CrashOrigin.DispatcherUnhandledException, "Dispatcher.UnhandledException")]
    [InlineData(CrashOrigin.DiagnosticsInitialization, "DiagnosticsInitialization")]
    [InlineData(CrashOrigin.DebugSimulation, "DebugPanel")]
    public void CrashOrigin_ToSourceLabel_UsesStableSnapshotLabels(CrashOrigin origin, string expected) =>
        Assert.Equal(expected, origin.ToSourceLabel());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanupOldReports_WhenCountExceedsLimit_RetainsNewestTen(bool useFallback)
    {
        var primary = useFallback ? Path.Combine(tempDirectory, "primary") : (string)tempDirectory;
        var fallback = useFallback ? Path.Combine(tempDirectory, "fallback") : null;
        var targetDir = useFallback ? fallback! : Path.Combine(tempDirectory, LauncherDataRoot.CrashReportsFolderName);
        Directory.CreateDirectory(primary);
        Directory.CreateDirectory(targetDir);

        var now = DateTimeOffset.Now;
        for (var i = 0; i < 12; i++)
        {
            var path = Path.Combine(targetDir, $"report-{i:D2}.json");
            File.WriteAllText(path, "{}");
            File.SetLastWriteTimeUtc(path, now.AddDays(-i).UtcDateTime);
        }

        var store = useFallback
            ? new CrashReportStore(TestDataRoot.ForDirectory(primary), fallback)
            : new CrashReportStore(TestDataRoot.ForDirectory(primary), buildIdentity: Constants.BuildInfo.Identity);
        store.CleanupOldReports(now);

        var retained = Directory.EnumerateFiles(targetDir, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal);
        Assert.Equal(Enumerable.Range(0, CrashReportStore.RetainedReportCount).Select(i => $"report-{i:D2}.json"), retained);
        Assert.False(File.Exists(Path.Combine(targetDir, "report-11.json")));
    }

    [Fact]
    public void FatalCrashService_HandlesRepeatedFailuresSubscriberIsolationAndBlockedDirectories()
    {
        using var logger = new UnifiedLogger(tempDirectory);

        var reportDir = Path.Combine(tempDirectory, "reports-repeat");
        var reportsDir = Path.Combine(reportDir, LauncherDataRoot.CrashReportsFolderName);
        var repeatService = CreateFatalService(logger, out var repeatLauncher, new CrashReportStore(TestDataRoot.ForDirectory(reportDir)));
        repeatService.HandleUnhandledCrash(CrashOrigin.Main, new InvalidOperationException("first"));
        repeatService.HandleUnhandledCrash(CrashOrigin.AppDomainUnhandledException, new IOException("second"));
        Assert.Single(repeatLauncher.Paths);
        Assert.Single(Directory.EnumerateFiles(reportsDir, "*.json"));
        Assert.Contains("second", File.ReadAllText(Assert.Single(Directory.EnumerateFiles(reportsDir, "*.additional.log"))), StringComparison.Ordinal);

        var fatalService = CreateFatalService(logger, out var fatalLauncher);
        var requested = new List<CrashReport>();
        fatalService.FatalCrashRequested += requested.Add;
        fatalService.HandleFatalCrash(CrashOrigin.DebugSimulation, new InvalidOperationException("fatal"));
        fatalService.HandleFatalCrash(CrashOrigin.DebugSimulation, new InvalidOperationException("duplicate"));
        Assert.Equal("DebugPanel", Assert.Single(requested).Source);
        Assert.Empty(fatalLauncher.Paths);

        var isolatedService = CreateFatalService(logger, out var isolatedLauncher);
        isolatedService.FatalCrashRequested += _ => throw new InvalidOperationException("The isolated path must not raise the in-process request.");
        isolatedService.HandleUnhandledCrash(CrashOrigin.DispatcherUnhandledException, new InvalidOperationException("boom"));
        Assert.Single(isolatedLauncher.Paths);

        var blockedPrimary = WriteBlocker("primary-file");
        var blockedFallback = WriteBlocker("fallback-file");
        CreateFatalService(logger, out var bareLauncher, new CrashReportStore(TestDataRoot.ForDirectory(blockedPrimary), blockedFallback))
            .HandleUnhandledCrash(CrashOrigin.AppDomainUnhandledException, new InvalidOperationException("no disk"));
        Assert.Equal([string.Empty], bareLauncher.Paths);

        var fallbackDir = Path.Combine(tempDirectory, "fallback");
        CreateFatalService(logger, out var fallbackLauncher, new CrashReportStore(TestDataRoot.ForDirectory(blockedPrimary), fallbackDir))
            .HandleUnhandledCrash(CrashOrigin.Main, new InvalidOperationException("fallback only"));
        var snapshotPath = Assert.Single(fallbackLauncher.Paths);
        Assert.StartsWith(fallbackDir, snapshotPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(snapshotPath));
    }

    [Fact]
    public void ProgramCrashEntryPointsAndReporterApp_MatchContract()
    {
        foreach (var (arg, path, expected) in new[] { ("--crash-report", "report.json", true), ("--CRASH-REPORT", "report.json", false), ("--crash-report", "", false) })
        {
            var matched = Program.TryGetCrashReportPath([arg, path], out var resolved);
            Assert.Equal((expected, expected), (matched, resolved is not null));
        }

        Assert.True(Program.TryGetCrashReportPath([Program.CrashReportArgument], out var unavailablePath));
        Assert.Null(unavailablePath);

        Assert.Equal(1, Program.RunCrashReporter(() => 0));
        Assert.Equal(1, Program.RunCrashReporter(() => throw new InvalidOperationException("reporter unavailable")));

        foreach (var (requested, expectedCode) in new[] { (true, 1), (false, 0) })
        {
            Program.FatalCrashExitRequested = requested;
            try { Assert.Equal(expectedCode, Program.ResolveSessionExitCode()); }
            finally { Program.FatalCrashExitRequested = false; }
        }

        Assert.Contains("materialIcons:MaterialIcon", File.ReadAllText(TestRepository.FromPresentationRoot("Views/CrashReportWindow.axaml")), StringComparison.Ordinal);
        Assert.Contains("materialIcons:MaterialIconStyles", File.ReadAllText(TestRepository.FromHostRoot("CrashReportApp.axaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionSources_PassBuildIdentityIntoEveryCrashReportSeam()
    {
        string[] excludedFiles = [Path.Combine("Core", "Composition", "LauncherCoreServiceCollectionExtensions.cs"), Path.Combine("UI", "LauncherPresentationSession.cs")];
        var seamPattern = new Regex(@"new CrashReportStore\s*\(|new FatalCrashService\s*\(|CrashReportBootstrap\.Resolve\s*\(", RegexOptions.None);
        var offenders = new List<string>();

        var sources = new[] { TestRepository.HostPath, TestRepository.CorePath, TestRepository.PresentationPath }
            .SelectMany(root => Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !excludedFiles.Any(excluded => p.EndsWith(excluded, StringComparison.Ordinal)));

        foreach (var source in sources)
        {
            var text = File.ReadAllText(source);
            foreach (Match match in seamPattern.Matches(text))
            {
                var args = ReadBalancedArguments(text, match.Index + match.Length - 1);
                if (!args.Contains("buildIdentity", StringComparison.Ordinal) && !args.Contains("BuildInfo.Identity", StringComparison.Ordinal))
                {
                    var line = text[..match.Index].Count(c => c == '\n') + 1;
                    offenders.Add($"{Path.GetRelativePath(TestRepository.Root, source)}:{line}: {Regex.Replace(args, @"\s+", " ").Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "以下崩溃报告装配点没有传入构建身份，用户回报的快照会带着空的 Version/Commit：\n" + string.Join("\n", offenders));
    }

    private string WriteBlocker(string name)
    {
        var path = Path.Combine(tempDirectory, name);
        File.WriteAllText(path, "not a directory");
        return path;
    }

    private FatalCrashService CreateFatalService(UnifiedLogger logger, out RecordingCrashReporterLauncher launcher, CrashReportStore? store = null)
    {
        launcher = new RecordingCrashReporterLauncher();
        return new FatalCrashService(logger, store ?? new CrashReportStore(TestDataRoot.ForDirectory(Path.Combine(tempDirectory, "reports"))), launcher);
    }

    private static string ReadBalancedArguments(string text, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(': depth++; break;
                case ')': if (--depth == 0) { return text[(openIndex + 1)..i]; } break;
                case '"':
                    for (i++; i < text.Length && text[i] != '"'; i++)
                    {
                        if (text[i] == '\\') { i++; }
                    }

                    break;
            }
        }

        return text[(openIndex + 1)..];
    }

    public void Dispose() => tempDirectory.Dispose();

    private sealed class RecordingCrashReporterLauncher : ICrashReporterLauncher
    {
        public List<string> Paths { get; } = [];
        public bool TryLaunch(string snapshotPath) { Paths.Add(snapshotPath); return true; }
    }
}
