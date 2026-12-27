using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameUninstallServiceTests : IDisposable
{
    private const string LoaderExecutableName = "xldr_BlueArchiveOnline_JP_loader_x64";
    private const string GameExecutableName = "BlueArchive";
    private const string AntiCheatSiblingName = "xldr_BlueArchiveOnline_JP";
    private static readonly string[] LaunchParameters = ["BlueArchive.exe"];

    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose() => tempDir.Dispose();

    [Fact]
    public void IsSystemProtectPath_WhenUserProfileIsFilesystemRoot_DoesNotThrowOrProtectSiblings()
    {
        var sibling = tempDir.Sub("sibling");
        Directory.CreateDirectory(sibling);
        var userHome = tempDir.Sub("home/user");
        Directory.CreateDirectory(userHome);

        Assert.False(GameUninstallService.IsSystemProtectPath(sibling, "/"));
        Assert.False(GameUninstallService.IsSystemProtectPath(sibling, ""));
        Assert.True(GameUninstallService.IsSystemProtectPath(tempDir.Sub("home"), userHome));
    }

    private async Task<(string GamePath, LocalInstallationStateStore Store, LauncherStatusSnapshot Snapshot)> SetupInstalledGameAsync(
        params string[] managedFiles)
    {
        var files = managedFiles.Length > 0 ? managedFiles : ["data/managed.bin"];
        var gamePath = CreateGameDirectory();
        foreach (var f in files) await WriteGameFileAsync(gamePath, f);
        var store = await CreateCommittedStoreAsync(gamePath, files);
        return (gamePath, store, Snapshot(await store.ReadAsync(gamePath)));
    }

    [Fact]
    public async Task UninstallAsync_WhenCheckpointLocked_WarnsAndPreventsReinstallationOnResume()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows sharing rules.");
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var diagnostics = new RecordingDiagnostics();
        var shortcut = new TestGameShortcutService();
        var service = CreateService(store, shortcut, diagnostics: diagnostics);
        await new DownloadCheckpointStore(tempDir.DataRoot).SaveAsync(new DownloadTaskState { GamePath = gamePath });

        using (File.Open(tempDir.DataRoot.DownloadStatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });
            Assert.True(result.Success);
            Assert.False(Directory.Exists(gamePath));
            Assert.Equal(1, shortcut.DeleteCallCount);
            Assert.Contains(diagnostics.Warnings, message => message.Contains("resume marker", StringComparison.Ordinal));
        }

        Assert.Null(await new DownloadCheckpointStore(tempDir.DataRoot).LoadAsync());
    }

    [Fact]
    public async Task UninstallAsync_WhenDeletingUnmanagedResources_ReportsProgressAndFinishesAfterShortcutCleanup()
    {
        var gamePath = CreateGameDirectory();
        await WriteGameFileAsync(gamePath, "managed.bin");
        for (var i = 0; i < 200; i++) await WriteGameFileAsync(gamePath, $"resources/{i}.bin");
        var store = await CreateCommittedStoreAsync(gamePath, "managed.bin");
        var shortcut = new TestGameShortcutService();
        var updates = new List<UninstallProgress>();
        var sawPartialDeletion = false;

        var result = await CreateService(store, shortcutService: shortcut).UninstallAsync(Snapshot(await store.ReadAsync(gamePath)), UninstallScope.GameDirectory, u =>
        {
            updates.Add(u);
            if (u.Progress == 100)
            {
                Assert.False(Directory.Exists(gamePath));
                Assert.Equal(1, shortcut.DeleteCallCount);
            }
            else if (u.Stage == UninstallStage.Deleting && u.Progress > 0 && Directory.Exists(gamePath))
            {
                var remaining = Directory.EnumerateFiles(gamePath, "*", SearchOption.AllDirectories).Count();
                sawPartialDeletion |= remaining > 0 && remaining < 203;
            }
        });

        Assert.True(result.Success);
        Assert.True(sawPartialDeletion);
        Assert.Equal(UninstallStage.Scanning, updates[0].Stage);
        Assert.Equal(100, updates[^1].Progress);
        Assert.Equal(205, updates[^1].TotalEntryCount);
        Assert.Equal(205, updates[^1].ProcessedEntryCount);
        var removal = Assert.IsType<GameUninstallResult.Completed>(result).Removal;
        Assert.Equal(203, removal.RemovedFiles);
        Assert.InRange(updates.Count, 4, 99);
        Assert.Equal(UninstallStage.Cleanup, updates[^1].Stage);
        Assert.Empty(removal.Leftovers);
        Assert.Equal(updates.Select(u => u.Progress).Order(), updates.Select(u => u.Progress));
        Assert.All(updates.Skip(1).SkipLast(1), u => Assert.InRange(u.Progress, 0, 95));
    }

    [Fact]
    public async Task UninstallAsync_WhenGameStartsDuringScanning_RefusesBeforeDeletingAnything()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync("managed.bin");
        var keep = Path.Combine(gamePath, "managed.bin");
        var gameStarted = false;
        var service = CreateService(store, processTracker: new GameProcessTracker((_, _) => Task.FromResult<IReadOnlyList<string>>(gameStarted ? ["BlueArchive"] : [])));

        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, u => { if (u.Stage == UninstallStage.Scanning) gameStarted = true; });

        Assert.False(result.Success);
        Assert.Equal("BlueArchive", Assert.Single(RunningNames(result)));
        Assert.True(File.Exists(keep));
        Assert.Equal(LocalInstallationStateKind.Valid, (await store.ReadAsync(gamePath)).Kind);
    }

    [Fact]
    public async Task UninstallAsync_WhenAManifestFileIsReadOnly_RemovesItInsteadOfFailing()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync("data/readonly.bin", "data/after.bin");
        var readOnlyPath = Path.Combine(gamePath, "data", "readonly.bin");
        var afterPath = Path.Combine(gamePath, "data", "after.bin");
        File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);
        var shortcut = new TestGameShortcutService();

        var result = await CreateService(store, shortcutService: shortcut).UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.False(File.Exists(readOnlyPath));
        Assert.False(File.Exists(afterPath));
        Assert.Equal(1, shortcut.DeleteCallCount);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.RemoteUnavailable)]
    [InlineData(LauncherRuntimeState.BelowLowestVersion)]
    [InlineData(LauncherRuntimeState.UpdateAvailable)]
    [InlineData(LauncherRuntimeState.Corrupted)]
    [InlineData(LauncherRuntimeState.IoFailure)]
    public async Task UninstallAsync_WhenSnapshotDoesNotAllowLaunchButMetadataIsValid_RemovesLocalInstallation(LauncherRuntimeState runtimeState)
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        snapshot.RuntimeState = runtimeState;

        var result = await CreateService(store).UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.ReadAsync(gamePath)).Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninstallAsync_WhenMetadataIsCorrupted_DeletesTheWholeDirectoryByDefault(bool corruptConfig)
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        await File.WriteAllTextAsync(Path.Combine(gamePath, corruptConfig ? LauncherPaths.GameConfigFileName : LauncherPaths.ManifestFileName), "invalid JSON");
        var snapshot = Snapshot(await store.ReadAsync(gamePath));
        snapshot.RuntimeState = LauncherRuntimeState.Corrupted;
        var service = CreateService(store);
        Assert.True((await service.ValidateAsync(gamePath)).Success);
        var progress = new List<UninstallProgress>();

        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, progress.Add);

        Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.False(Directory.Exists(gamePath));
        Assert.Equal(UninstallStage.Scanning, progress[0].Stage);
        Assert.Equal(100, progress[^1].Progress);
    }

    [Fact]
    public async Task UninstallAsync_WhenMetadataBreaksAfterConfirmation_StillDeletesTheConfirmedDirectory()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var service = CreateService(store);
        Assert.True((await service.ValidateAsync(gamePath)).Success);
        await File.WriteAllTextAsync(Path.Combine(gamePath, LauncherPaths.ManifestFileName), "invalid JSON");

        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.False(Directory.Exists(gamePath));
    }

    [Theory]
    [InlineData(LoaderExecutableName)]
    [InlineData(GameExecutableName)]
    [InlineData(AntiCheatSiblingName)]
    public async Task UninstallAsync_WhenMetadataIsCorruptedAndAProcessIsRunning_RefusesEvenWithoutRemoteConfig(string runningName)
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        await File.WriteAllTextAsync(Path.Combine(gamePath, LauncherPaths.GameConfigFileName), "invalid JSON");
        var snapshot = Snapshot(await store.ReadAsync(gamePath));
        snapshot.RuntimeState = LauncherRuntimeState.Corrupted;
        var scans = 0;
        var service = CreateService(store, processTracker: new GameProcessTracker((query, _) =>
        {
            scans++;
            Assert.True(GameProcessNames.BelongsToFamily(runningName, query.KnownExeNames));
            return Task.FromResult<IReadOnlyList<string>>([runningName]);
        }));

        var validation = await service.ValidateAsync(gamePath);
        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.False(validation.Success);
        Assert.Equal(runningName, Assert.Single(RunningNames(validation)));
        Assert.False(result.Success);
        Assert.Equal(runningName, Assert.Single(RunningNames(result)));
        Assert.Equal(2, scans);
        Assert.True(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
    }

    [Fact]
    public async Task UninstallAsync_WhenMetadataCannotBeRead_DoesNotTreatItAsCorrupted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "共享冲突导致的读取失败只能在 Windows 上复现。");
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        snapshot.RuntimeState = LauncherRuntimeState.IoFailure;
        using var handle = File.Open(Path.Combine(gamePath, LauncherPaths.GameConfigFileName), FileMode.Open, FileAccess.Read, FileShare.None);
        var service = CreateService(store);

        var validation = await service.ValidateAsync(gamePath);
        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.False(validation.Success);
        Assert.IsType<GameUninstallResult.StateReadFailed>(validation);
        Assert.False(result.Success);
        Assert.IsType<GameUninstallResult.StateReadFailed>(result);
        Assert.True(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
    }

    [Fact]
    public async Task UninstallAsync_WhenAFileIsLocked_RemovesTheOtherFilesAndReportsTheLeftover()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "共享冲突导致的删除失败只能在 Windows 上复现。");
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync("data/before.bin", "data/locked.bin", "data/after.bin");
        var lockedPath = Path.Combine(gamePath, "data", "locked.bin");
        var shortcut = new TestGameShortcutService();
        var progress = new List<UninstallProgress>();
        using var handle = File.Open(lockedPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        var result = await CreateService(store, shortcutService: shortcut).UninstallAsync(snapshot, UninstallScope.GameDirectory, progress.Add);

        Assert.Contains(lockedPath, Assert.IsType<GameUninstallResult.Completed>(result).Removal.Leftovers);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "before.bin")));
        Assert.True(File.Exists(lockedPath));
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "after.bin")));
        Assert.Equal(1, shortcut.DeleteCallCount);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.ReadAsync(gamePath)).Kind);
        Assert.Equal(100, progress[^1].Progress);
        Assert.Equal(progress[^1].TotalEntryCount, progress[^1].ProcessedEntryCount);
    }

    [Fact]
    public async Task UninstallAsync_WhenGameDirectoryDoesNotExist_ReturnsGuardFailureWithoutSideEffects()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        var progressInvoked = false;

        var result = await CreateService(new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan))
            .UninstallAsync(Snapshot(new LocalInstallationState { GamePath = gamePath }), UninstallScope.GameDirectory, _ => progressInvoked = true);

        Assert.False(result.Success);
        Assert.Equal(new GameUninstallResult.PathMissing(gamePath), result);
        Assert.False(progressInvoked);
    }

    [Fact]
    public async Task UninstallAsync_WhenUsingTheDefaultScope_RemovesUnmanagedResourcesAndTheDirectory()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        await WriteGameFileAsync(gamePath, "StreamingAssets/game-downloaded.bin");
        await WriteGameFileAsync(gamePath, "user-notes.txt");
        await WriteGameFileAsync(gamePath, "download.tmp");
        Directory.CreateDirectory(Path.Combine(gamePath, "empty-folder"));

        var result = await CreateService(store).UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.Empty(Assert.IsType<GameUninstallResult.Completed>(result).Removal.Leftovers);
        Assert.False(Directory.Exists(gamePath));
    }

    [Fact]
    public async Task UninstallAsync_WhenThorough_DoesNotClaimTheFolderWasRetained()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var result = await CreateService(store).UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });
        Assert.Null(Assert.IsType<GameUninstallResult.Completed>(result).KeptPrefixPath);
        Assert.False(Directory.Exists(gamePath));
    }

    [Fact]
    public async Task UninstallAsync_LogsTheActualDirectoryDeletionCountsAndBytes()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        await WriteGameFileAsync(gamePath, "untracked.bin");
        var expectedBytes = Directory.EnumerateFiles(gamePath, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
        var diagnostics = new RecordingDiagnostics();

        var result = await CreateService(store, diagnostics: diagnostics).UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        var removal = Assert.IsType<GameUninstallResult.Completed>(result).Removal;
        Assert.Equal(4, removal.RemovedFiles);
        Assert.Equal(expectedBytes, removal.RemovedBytes);
        var completion = Assert.Single(diagnostics.Messages, m => m.Contains("Game uninstall completed", StringComparison.Ordinal));
        Assert.Contains("scope: GameDirectory", completion, StringComparison.Ordinal);
        Assert.Contains($"files removed: 4 ({expectedBytes} bytes)", completion, StringComparison.Ordinal);
        Assert.Contains("leftovers: 0", completion, StringComparison.Ordinal);
        Assert.DoesNotContain("manifest files:", completion, StringComparison.Ordinal);
        Assert.DoesNotContain("directory retained:", completion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ValidateAsync_WhenMetadataIsReadable_DoesNotDeleteOrRequireManifestStatistics()
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        var validation = await CreateService(store).ValidateAsync(gamePath);
        Assert.IsType<GameUninstallResult.Validated>(validation);
        Assert.True(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
        Assert.True(File.Exists(Path.Combine(gamePath, LauncherPaths.GameConfigFileName)));
    }

    [Fact]
    public async Task UninstallAsync_WhenCalledTwice_SecondCallFailsAsGuardedIdempotentOperation()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var unknownPath = await WriteGameFileAsync(gamePath, "unknown.bin");
        var service = CreateService(store);

        var first = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });
        var second = await service.UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal(new GameUninstallResult.PathMissing(gamePath), second);
        Assert.False(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
        Assert.False(File.Exists(unknownPath));
        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.ReadAsync(gamePath)).Kind);
    }

    [Fact]
    public async Task UninstallAsync_WhenUsingTheDefaultScope_RemovesTheDesktopShortcutAndDirectory()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var unknownPath = await WriteGameFileAsync(gamePath, "unknown.bin");
        var shortcut = new TestGameShortcutService();

        var result = await CreateService(store, shortcutService: shortcut).UninstallAsync(snapshot, UninstallScope.GameDirectory, _ => { });

        Assert.True(result.Success);
        Assert.Equal(1, shortcut.DeleteCallCount);
        Assert.False(File.Exists(unknownPath));
        Assert.False(Directory.Exists(gamePath));
    }

    [Fact]
    public async Task UninstallAsync_WhenScopeIsThorough_RemovesTheWholeInstallDirectory()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        await WriteGameFileAsync(gamePath, "user-notes.txt");
        await WriteGameFileAsync(gamePath, "data/patch.bin.tmp");
        Directory.CreateDirectory(Path.Combine(gamePath, "empty-folder"));
        var diagnostics = new RecordingDiagnostics();

        var result = await CreateService(store, diagnostics: diagnostics).UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.True(result.Success);
        Assert.False(Directory.Exists(gamePath));
        var completion = Assert.Single(diagnostics.Messages, m => m.Contains("Game uninstall completed", StringComparison.Ordinal));
        Assert.Contains("scope: GameDirectoryAndManagedCompatibility", completion, StringComparison.Ordinal);
        Assert.Contains("leftovers: 0", completion, StringComparison.Ordinal);
        Assert.DoesNotContain("directory retained", completion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UninstallAsync_WithManagedCompatibilityOption_DeletesPrefixOnlyWhenSelected(bool cleanCompatibility)
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var managedPrefixRoot = new GameCompatibilityPaths(tempDir.DataRoot).GetDefaultGameCompatibilityRoot(LauncherProfiles.BlueArchiveJapan.RuntimeId);
        var prefixMarker = Path.Combine(managedPrefixRoot, "wine", "prefix", "drive_c", "marker.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(prefixMarker)!);
        await File.WriteAllTextAsync(prefixMarker, "prefix");

        try
        {
            var result = await CreateService(store).UninstallAsync(snapshot,
                cleanCompatibility ? UninstallScope.GameDirectoryAndManagedCompatibility : UninstallScope.GameDirectory, _ => { });
            Assert.True(result.Success);
            Assert.False(Directory.Exists(gamePath));
            Assert.Equal(!cleanCompatibility, File.Exists(prefixMarker));
            Assert.Equal(!cleanCompatibility, Directory.Exists(managedPrefixRoot));
        }
        finally { if (Directory.Exists(managedPrefixRoot)) Directory.Delete(managedPrefixRoot, recursive: true); }
    }

    [Fact]
    public async Task UninstallAsync_WhenCustomPrefixIsOutsideTheManagedRoot_KeepsItAndSaysSo()
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        var customPrefix = Directory.CreateDirectory(Path.Combine(tempDir, "shared-wine-prefix")).FullName;
        await File.WriteAllTextAsync(Path.Combine(customPrefix, "user.reg"), "reg");

        var result = await CreateService(store).UninstallAsync(
            Snapshot(await store.ReadAsync(gamePath), customPrefix), UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.True(result.Success);
        Assert.True(Directory.Exists(customPrefix));
        Assert.Equal(customPrefix, Assert.IsType<GameUninstallResult.Completed>(result).KeptPrefixPath);
    }

    [Fact]
    public async Task UninstallAsync_WhenPrefixLivesInsideTheInstallDirectory_DoesNotClaimItWasKept()
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        var embeddedPrefix = Directory.CreateDirectory(Path.Combine(gamePath, "wine-prefix")).FullName;
        await File.WriteAllTextAsync(Path.Combine(embeddedPrefix, "user.reg"), "reg");

        var result = await CreateService(store).UninstallAsync(
            Snapshot(await store.ReadAsync(gamePath), embeddedPrefix), UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.True(result.Success);
        Assert.False(Directory.Exists(gamePath));
        var completed = Assert.IsType<GameUninstallResult.Completed>(result);
        Assert.Null(completed.KeptPrefixPath);
        Assert.Empty(completed.Removal.Leftovers);
    }

    [Fact]
    public async Task UninstallAsync_WhenThoroughCleanupCannotRemoveSomething_StillSucceedsAndNamesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "删不掉的文件条目只能在 Windows 上用打开的句柄复现：POSIX 允许 unlink 已打开的文件。");
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var lockedPath = Path.Combine(gamePath, "data", "locked.bin");
        await File.WriteAllTextAsync(lockedPath, "x");
        using var handle = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        var result = await CreateService(store).UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.True(result.Success);
        Assert.Contains(lockedPath, Assert.IsType<GameUninstallResult.Completed>(result).Removal.Leftovers);
        Assert.True(File.Exists(lockedPath));
    }

    [Fact]
    public async Task UninstallAsync_WhenOnlyTheAntiCheatHostIsStillRunning_RefusesAndNamesIt()
    {
        var gamePath = CreateGameDirectory();
        await WriteGameFileAsync(gamePath, "data/managed.bin");
        var store = await CreateCommittedStoreAsync(gamePath, LoaderExecutableName, LaunchParameters, "data/managed.bin");
        var asked = new List<IReadOnlyList<string>>();
        var service = CreateService(store, processTracker: new GameProcessTracker((names, _) =>
        {
            asked.Add(names.KnownExeNames);
            return Task.FromResult<IReadOnlyList<string>>(
                names.KnownExeNames.Contains(LoaderExecutableName, StringComparer.OrdinalIgnoreCase) ? [AntiCheatSiblingName] : []);
        }));

        var result = await service.UninstallAsync(Snapshot(await store.ReadAsync(gamePath)), UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.False(result.Success);
        Assert.Equal(AntiCheatSiblingName, Assert.Single(RunningNames(result)));
        Assert.True(Directory.Exists(gamePath));
        Assert.NotEmpty(asked);
        Assert.All(asked, names =>
        {
            Assert.Contains(LoaderExecutableName, names, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(GameExecutableName, names, StringComparer.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task UninstallAsync_WhenTheGameStartedAfterThePrecheck_RefusesAndDeletesNothing()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        var gameStarted = false;
        var shortcut = new TestGameShortcutService();
        var service = CreateService(store, shortcutService: shortcut,
            processTracker: new GameProcessTracker((_, _) => Task.FromResult<IReadOnlyList<string>>(gameStarted ? ["BlueArchive"] : [])));

        Assert.True((await service.ValidateAsync(gamePath)).Success);
        gameStarted = true;
        var result = await service.UninstallAsync(snapshot, UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.False(result.Success);
        Assert.Equal("BlueArchive", Assert.Single(RunningNames(result)));
        Assert.True(File.Exists(Path.Combine(gamePath, "data", "managed.bin")));
        Assert.True(Directory.Exists(gamePath));
        Assert.Equal(LocalInstallationStateKind.Valid, (await store.ReadAsync(gamePath)).Kind);
        Assert.Equal(0, shortcut.DeleteCallCount);
    }

    [Fact]
    public async Task MeasureFootprintAsync_WhenTargetsExist_ReportsBothTreeSizes()
    {
        var (gamePath, store, snapshot) = await SetupInstalledGameAsync();
        await WriteGameFileAsync(gamePath, "unknown.bin");
        var managedPrefixRoot = new GameCompatibilityPaths(tempDir.DataRoot).GetDefaultGameCompatibilityRoot(LauncherProfiles.BlueArchiveJapan.RuntimeId);
        var prefixMarker = Path.Combine(managedPrefixRoot, "wine", "prefix", "marker.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(prefixMarker)!);
        await File.WriteAllTextAsync(prefixMarker, "0123456789");
        var expectedInstallBytes = Directory.EnumerateFiles(gamePath, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);

        try
        {
            var footprint = await CreateService(store).MeasureFootprintAsync(snapshot);
            Assert.Equal(expectedInstallBytes, footprint.InstallDirectoryBytes);
            Assert.Equal(10, footprint.PrefixBytes);
        }
        finally { if (Directory.Exists(managedPrefixRoot)) Directory.Delete(managedPrefixRoot, recursive: true); }
    }

    [Fact]
    public async Task UninstallAsync_WhenGameRootIsAReparsePoint_ReportsFailureInsteadOfThrowing()
    {
        var realGamePath = Directory.CreateDirectory(Path.Combine(tempDir, "real", "YostarGames", "BlueArchive_JP")).FullName;
        var managedPath = await WriteGameFileAsync(realGamePath, "data/managed.bin");
        var store = await CreateCommittedStoreAsync(realGamePath, "data/managed.bin");
        var localGame = await store.ReadAsync(realGamePath);
        Assert.Equal(LocalInstallationStateKind.Valid, localGame.Kind);

        var linkedGamePath = Path.Combine(tempDir, "linked", "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(Path.GetDirectoryName(linkedGamePath)!);
        TestSymlinks.CreateDirectorySymbolicLinkOrSkip(linkedGamePath, realGamePath);
        var linkedGame = new LocalInstallationState
        {
            Kind = localGame.Kind, GamePath = linkedGamePath, ConfigPath = localGame.ConfigPath,
            ManifestPath = localGame.ManifestPath, GameConfig = localGame.GameConfig, Manifest = localGame.Manifest
        };

        var result = await CreateService(store).UninstallAsync(Snapshot(linkedGame), UninstallScope.GameDirectoryAndManagedCompatibility, _ => { });

        Assert.False(result.Success);
        Assert.Equal(new GameUninstallResult.PathGuardRefused(linkedGamePath), result);
        Assert.True(File.Exists(managedPath));
        Assert.True(File.Exists(Path.Combine(realGamePath, "manifest.json")));
        Assert.True(Directory.Exists(linkedGamePath));
    }

    [Fact]
    public async Task UninstallAsync_WhenInstallationStateCannotBeRead_ReturnsLocalizedReasonInsteadOfTheRawIoText()
    {
        var (gamePath, store, _) = await SetupInstalledGameAsync();
        string message;
        await using (new FileStream(Path.Combine(gamePath, LauncherPaths.ManifestFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = await CreateService(store).UninstallAsync(Snapshot(new LocalInstallationState { GamePath = gamePath }), UninstallScope.GameDirectory, _ => { });
            Assert.False(result.Success);
            Assert.IsType<GameUninstallResult.StateReadFailed>(result);
            message = new GameUninstallResultFormatter(new LocalizationService()).Format(result).Message;
        }

        Assert.Equal(new LocalizationService().T(LocalizationKeys.GameInstallationStateReadFailed), message);
        Assert.DoesNotContain("used by another process", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System.IO", message, StringComparison.Ordinal);
    }

    private static LauncherStatusSnapshot Snapshot(LocalInstallationState localGame, string? prefixPath = null) => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = localGame,
        Settings = new LauncherSettings { GameRuntime = new GameRuntimeSettings { PrefixPath = prefixPath } }
    };

    private string CreateGameDirectory() => Directory.CreateDirectory(Path.Combine(tempDir, "YostarGames", "BlueArchive_JP")).FullName;

    private static async Task<string> WriteGameFileAsync(string gamePath, string relativePath)
    {
        var fullPath = Path.Combine(gamePath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, $"content:{relativePath}");
        return fullPath;
    }

    private static Task<LocalInstallationStateStore> CreateCommittedStoreAsync(string gamePath, params string[] manifestPaths) =>
        CreateCommittedStoreAsync(gamePath, $"CafeLauncherTest{Guid.NewGuid():N}", [], manifestPaths);

    private static async Task<LocalInstallationStateStore> CreateCommittedStoreAsync(
        string gamePath, string executableName, IReadOnlyList<string> launchParameters, params string[] manifestPaths)
    {
        var store = new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan);
        var committed = await store.CommitAsync(gamePath, new LocalInstallationStateCommit(
            "1.0.0", "manifest.json", executableName, launchParameters,
            [.. manifestPaths.Select(p => new LocalInstallationFile(p, new FileInfo(Path.Combine(gamePath, p.Replace('/', Path.DirectorySeparatorChar))).Length, "0"))]));
        Assert.Equal(LocalInstallationStateKind.Valid, committed.Kind);
        return store;
    }

    private static IReadOnlyList<string> RunningNames(GameUninstallResult result)
    {
        var blocked = Assert.IsType<GameUninstallResult.ProcessBlocked>(result);
        return Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names;
    }

    private GameUninstallService CreateService(
        LocalInstallationStateStore store,
        TestGameShortcutService? shortcutService = null,
        IGameProcessTracker? processTracker = null,
        ILauncherDiagnostics? diagnostics = null) => new(
        LauncherProfiles.BlueArchiveJapan, store,
        diagnostics ?? new LocalDiagnostics(),
        new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
        new DownloadCheckpointStore(tempDir.DataRoot),
        processTracker ?? TestGameProcessTracker.None(),
        new GameCompatibilityPaths(tempDir.DataRoot),
        shortcutService ?? new TestGameShortcutService());
}
