using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Tests;

/// <summary>
/// Real-directory integration coverage for the helper's portable swap and rollback flows.
/// </summary>
public sealed class UpdateApplierPortableApplyTests
{
    private const string LauncherExeName = "Cafe.Launcher.exe";
    private const string LegacyLauncherExeName = "Cafe.Launcher.Avalonia.exe";

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenTheNewVersionStarts_ReplacesDirectoryAndCleansUp()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The relaunch outcome of a placeholder executable is only deterministic under Windows ShellExecute.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName, withOldMarker: true);
        const string startableExeName = "cafe-update-launch-test.exe";
        var content = Path.Combine(dir.Path, "content");
        Directory.CreateDirectory(content);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(content, startableExeName));
        File.WriteAllText(Path.Combine(content, "new-marker.txt"), "new");
        var (package, sha256) = await PackAsync(dir.Path, content);

        var parentPid = StartExitedParentProcess();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, startableExeName, parentPid, sha256);
        var exitCode = await UpdateApplier.ApplyAsync(args, CancellationToken.None);
        KillLeftoverProcesses(startableExeName);

        Assert.Equal(UpdaterExitCode.Success, exitCode);
        Assert.True(File.Exists(Path.Combine(install, "new-marker.txt")));
        Assert.False(File.Exists(Path.Combine(install, "old-marker.txt")));
        AssertNoTempDirs(install, parentPid);
        var log = await File.ReadAllTextAsync(logPath);
        Assert.Contains("Apply started (mode=Portable", log);
        Assert.Contains("Apply completed (mode=Portable, elapsed=", log);
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenTheNewVersionFailsToStart_RestoresThePreviousVersion()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The relaunch outcome of a placeholder executable is only deterministic under Windows ShellExecute.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName, withOldMarker: true);
        var (package, sha256) = await CreateContentZipAsync(dir.Path, (LauncherExeName, "not a real executable"), ("new-marker.txt", "new"));

        var parentPid = StartExitedParentProcess();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, LauncherExeName, parentPid, sha256);
        var exitCode = await UpdateApplier.ApplyAsync(args, CancellationToken.None);

        Assert.Equal(UpdaterExitCode.PreviousVersionRestored, exitCode);
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
        Assert.True(File.Exists(Path.Combine(install, "old-marker.txt")));
        Assert.False(File.Exists(Path.Combine(install, "new-marker.txt")));
        AssertNoTempDirs(install, parentPid);
        var log = await File.ReadAllTextAsync(logPath);
        Assert.Contains("The new version did not start; restoring the previous version.", log);
        Assert.Contains("Restored the previous version.", log);
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenThePackageLacksTheExecutable_KeepsTheInstallationIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The relaunch outcome of a placeholder executable is only deterministic under Windows ShellExecute.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName, withOldMarker: true);
        var (package, sha256) = await CreateContentZipAsync(dir.Path, ("new-marker.txt", "new"));

        var parentPid = StartExitedParentProcess();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, LauncherExeName, parentPid, sha256);
        var exitCode = await UpdateApplier.ApplyAsync(args, CancellationToken.None);

        Assert.Equal(UpdaterExitCode.PackageLayoutInvalid, exitCode);
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
        Assert.True(File.Exists(Path.Combine(install, "old-marker.txt")));
        AssertNoTempDirs(install, parentPid);
        Assert.Contains($"The package contains neither '{LauncherExeName}' nor '{UpdateApplyPlan.LauncherExecutableName}'", await File.ReadAllTextAsync(logPath));
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenThePackageRenamedTheLauncher_AcceptsTheProductTokenName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The relaunch outcome of a placeholder executable is only deterministic under Windows ShellExecute.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LegacyLauncherExeName, withOldMarker: true);
        var (package, sha256) = await CreateContentZipAsync(dir.Path, (LauncherExeName, "not a real executable"), ("new-marker.txt", "new"));

        var parentPid = StartExitedParentProcess();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, LegacyLauncherExeName, parentPid, sha256);
        var exitCode = await UpdateApplier.ApplyAsync(args, CancellationToken.None);

        Assert.Equal(UpdaterExitCode.PreviousVersionRestored, exitCode);
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LegacyLauncherExeName)));
        Assert.True(File.Exists(Path.Combine(install, "old-marker.txt")));
        Assert.False(File.Exists(Path.Combine(install, "new-marker.txt")));
        Assert.Contains($"Starting the launcher: {Path.Combine(install, LauncherExeName)}", await File.ReadAllTextAsync(logPath));
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenTheSwapIsBlocked_KeepsThePreviousVersionInPlace()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory-move sharing violations are only deterministic under Windows.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName, withOldMarker: true);
        var (package, sha256) = await CreateContentZipAsync(dir.Path, (LauncherExeName, "new launcher"));
        var parentPid = StartExitedParentProcess();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, LauncherExeName, parentPid, sha256);

        using (new FileStream(Path.Combine(install, "old-marker.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(UpdaterExitCode.BackupMoveFailure, await UpdateApplier.ApplyAsync(args, CancellationToken.None));

        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
        Assert.True(File.Exists(Path.Combine(install, "old-marker.txt")));
        AssertNoTempDirs(install, parentPid);
        Assert.Contains("Failed to move the current installation aside:", await File.ReadAllTextAsync(logPath));
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenPackageExtractionFails_CleansUpStagingDirectory()
    {
        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName);
        var corrupt = Path.Combine(dir.Path, "corrupt.zip");
        await File.WriteAllTextAsync(corrupt, "not a valid zip archive");
        var sha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(corrupt)));
        var (args, _) = MakeArgs(dir.Path, UpdateApplyMode.Portable, corrupt, install, LauncherExeName, int.MaxValue, sha256);

        Assert.Equal(UpdaterExitCode.PackageExtractionFailure, await UpdateApplier.ApplyAsync(args, CancellationToken.None));
        Assert.False(Directory.Exists(UpdateApplyPlan.StagingDirectory(install, int.MaxValue)));
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
    }

    [Fact]
    public async Task RestorePreviousVersion_WhenBackupDirectoryIsMissing_ReturnsFalse()
    {
        using var dir = TestDirectory.Create();
        var install = Path.Combine(dir.Path, "install");
        Directory.CreateDirectory(install);
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, Path.Combine(dir.Path, "pkg.zip"), install, LauncherExeName, 99999, new string('a', 64));

        Assert.False(UpdateApplier.RestorePreviousVersion(args, UpdateApplyPlan.StagingDirectory(install, 99999), UpdateApplyPlan.BackupDirectory(install, 99999)));
        Assert.Contains("No backup directory exists to restore", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyAsync_WhenArgumentsIsNull_ThrowsArgumentNullException() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => UpdateApplier.ApplyAsync(null!, CancellationToken.None));

    [Fact]
    public async Task ApplyAsync_WhenAppImageModeOnNonLinux_ReturnsUsage()
    {
        Assert.SkipUnless(!OperatingSystem.IsLinux(), "Non-Linux guard only applies outside Linux.");
        using var dir = TestDirectory.Create();
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.AppImage, Path.Combine(dir.Path, "Cafe.Launcher.AppImage"), Path.Combine(dir.Path, "install"), LauncherExeName, int.MaxValue, new string('a', 64));

        Assert.Equal(UpdaterExitCode.Usage, await UpdateApplier.ApplyAsync(args, CancellationToken.None));
        Assert.Contains("AppImage updates are Linux-only.", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyAsync_WhenPackageSha256DoesNotMatch_ReturnsPackageIntegrityFailure()
    {
        using var dir = TestDirectory.Create();
        var pkg = Path.Combine(dir.Path, "package.zip");
        await File.WriteAllTextAsync(pkg, "payload");
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, pkg, Path.Combine(dir.Path, "install"), LauncherExeName, int.MaxValue, new string('0', 64));

        Assert.Equal(UpdaterExitCode.PackageIntegrityFailure, await UpdateApplier.ApplyAsync(args, CancellationToken.None));
        Assert.Contains("Package SHA-256 verification failed; aborting.", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyAsync_WhenInstallerCannotStart_ReturnsInstallerStartFailure()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "ShellExecute runas start failure without a UAC prompt is deterministic on Windows with an unassociated extension.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var pkg = Path.Combine(dir.Path, "setup.cafe-invalid-installer");
        await File.WriteAllTextAsync(pkg, "not an installer");
        var sha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(pkg)));
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Installer, pkg, Path.Combine(dir.Path, "install"), LauncherExeName, int.MaxValue, sha256);

        Assert.Equal(UpdaterExitCode.InstallerStartFailure, await UpdateApplier.ApplyAsync(args, CancellationToken.None));
        Assert.Contains("Failed to start the installer:", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApplyAsync_WhenParentProcessIsRunning_WaitsForExitBeforeContinuing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses cmd.exe as a controlled short-lived parent process.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var pkg = Path.Combine(dir.Path, "package.zip");
        await File.WriteAllTextAsync(pkg, "payload");
        using var parent = StartBlockingParentProcess();
        try
        {
            var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, pkg, Path.Combine(dir.Path, "install"), LauncherExeName, parent.Id, new string('0', 64));
            var applyTask = UpdateApplier.ApplyAsync(args, CancellationToken.None);

            await TestWait.UntilAsync(
                () => File.Exists(logPath) && File.ReadAllText(logPath).Contains("Apply started", StringComparison.Ordinal),
                TimeSpan.FromSeconds(5),
                "Updater did not enter the parent-exit wait.");
            Assert.False(applyTask.IsCompleted);

            parent.StandardInput.Close();
            var exitCode = await applyTask;

            Assert.True(parent.HasExited);
            Assert.Equal(UpdaterExitCode.PackageIntegrityFailure, exitCode);
        }
        finally { EnsureProcessExited(parent); }
    }

    [Fact]
    public async Task ApplyAsync_WhenCancelledWhileWaitingForParentExit_PropagatesCancellation()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses cmd.exe as a controlled blocking parent process.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        using var parent = StartBlockingParentProcess();
        try
        {
            var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, Path.Combine(dir.Path, "package.zip"), Path.Combine(dir.Path, "install"), LauncherExeName, parent.Id, new string('0', 64));
            using var cts = new CancellationTokenSource();
            var applyTask = UpdateApplier.ApplyAsync(args, cts.Token);

            await TestWait.UntilAsync(
                () => File.Exists(logPath) && File.ReadAllText(logPath).Contains("Apply started", StringComparison.Ordinal),
                TimeSpan.FromSeconds(5),
                "Updater did not enter the parent-exit wait.");
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => applyTask);
        }
        finally { EnsureProcessExited(parent); }
    }

    [Fact]
    public async Task ApplyAsync_PortableSwap_WhenStaleStagingAndBackupExist_ReplacesThemCleanly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The relaunch outcome of a placeholder executable is only deterministic under Windows ShellExecute.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName);
        var (package, sha256) = await CreateContentZipAsync(dir.Path, (LauncherExeName, "not a real executable"));

        var parentPid = StartExitedParentProcess();
        var staleStaging = UpdateApplyPlan.StagingDirectory(install, parentPid);
        var staleBackup = UpdateApplyPlan.BackupDirectory(install, parentPid);
        Directory.CreateDirectory(staleStaging);
        File.WriteAllText(Path.Combine(staleStaging, "stale-staging.txt"), "stale");
        Directory.CreateDirectory(staleBackup);
        File.WriteAllText(Path.Combine(staleBackup, "stale-backup.txt"), "stale");

        var (args, _) = MakeArgs(dir.Path, UpdateApplyMode.Portable, package, install, LauncherExeName, parentPid, sha256);
        Assert.Equal(UpdaterExitCode.PreviousVersionRestored, await UpdateApplier.ApplyAsync(args, CancellationToken.None));
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
        AssertNoTempDirs(install, parentPid);
    }

    [Fact]
    public async Task RestorePreviousVersion_WhenStagingExistsAndIsLocked_DeletesNewVersionAndRestoresBackup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Locked-file directory delete errors are only deterministic under Windows.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = CreateInstall(dir.Path, LauncherExeName, exeContent: "new broken launcher");
        var backup = UpdateApplyPlan.BackupDirectory(install, 42424);
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, LauncherExeName), "old launcher");
        var staging = UpdateApplyPlan.StagingDirectory(install, 42424);
        Directory.CreateDirectory(staging);
        var locked = Path.Combine(staging, "locked.tmp");
        File.WriteAllText(locked, "locked");
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, Path.Combine(dir.Path, "pkg.zip"), install, LauncherExeName, 42424, new string('a', 64));

        bool restored;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            restored = UpdateApplier.RestorePreviousVersion(args, staging, backup);

        Assert.True(restored);
        Assert.Equal("old launcher", await File.ReadAllTextAsync(Path.Combine(install, LauncherExeName)));
        Assert.False(Directory.Exists(backup));
        var log = await File.ReadAllTextAsync(logPath);
        Assert.Contains("Could not move the new version aside", log, StringComparison.Ordinal);
        Assert.Contains("Restored the previous version.", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestorePreviousVersion_WhenInstallIsMissingAndBackupHasNoLauncher_RestoresAndLogsManualStart()
    {
        using var dir = TestDirectory.Create();
        var install = Path.Combine(dir.Path, "install");
        var staging = UpdateApplyPlan.StagingDirectory(install, 51515);
        var backup = UpdateApplyPlan.BackupDirectory(install, 51515);
        Directory.CreateDirectory(backup);
        File.WriteAllText(Path.Combine(backup, "old-marker.txt"), "old");
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, Path.Combine(dir.Path, "pkg.zip"), install, LauncherExeName, 51515, new string('a', 64));

        Assert.True(UpdateApplier.RestorePreviousVersion(args, staging, backup));
        Assert.True(File.Exists(Path.Combine(install, "old-marker.txt")));
        Assert.False(Directory.Exists(backup));
        var log = await File.ReadAllTextAsync(logPath);
        Assert.Contains("Restored the previous version.", log, StringComparison.Ordinal);
        Assert.Contains("The previous version did not start either", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RestorePreviousVersion_WhenBackupCannotBeMoved_ReturnsFalseAndKeepsBackup()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory-move sharing violations are only deterministic under Windows.");
        if (!OperatingSystem.IsWindows()) return;

        using var dir = TestDirectory.Create();
        var install = Path.Combine(dir.Path, "install");
        var staging = UpdateApplyPlan.StagingDirectory(install, 61616);
        var backup = UpdateApplyPlan.BackupDirectory(install, 61616);
        Directory.CreateDirectory(backup);
        var locked = Path.Combine(backup, "locked.txt");
        File.WriteAllText(locked, "old");
        var (args, logPath) = MakeArgs(dir.Path, UpdateApplyMode.Portable, Path.Combine(dir.Path, "pkg.zip"), install, LauncherExeName, 61616, new string('a', 64));

        bool restored;
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            restored = UpdateApplier.RestorePreviousVersion(args, staging, backup);

        Assert.False(restored);
        Assert.True(Directory.Exists(backup));
        Assert.Contains("Restoring the previous version failed:", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    private static string CreateInstall(string root, string exeName, bool withOldMarker = false, string exeContent = "old launcher")
    {
        var install = Path.Combine(root, "install");
        Directory.CreateDirectory(install);
        File.WriteAllText(Path.Combine(install, exeName), exeContent);
        if (withOldMarker) File.WriteAllText(Path.Combine(install, "old-marker.txt"), "old");
        return install;
    }

    private static async Task<(string PackagePath, string Sha256)> CreateContentZipAsync(string root, params (string Name, string Content)[] files)
    {
        var content = Path.Combine(root, "content");
        Directory.CreateDirectory(content);
        foreach (var (name, text) in files) File.WriteAllText(Path.Combine(content, name), text);
        return await PackAsync(root, content);
    }

    private static (UpdaterArguments Args, string LogPath) MakeArgs(
        string root, UpdateApplyMode mode, string package, string install, string exeName, int parentPid, string sha256)
    {
        var logPath = Path.Combine(root, "update-apply.log");
        return (new UpdaterArguments(mode, package, install, exeName, parentPid, sha256, logPath), logPath);
    }

    private static void AssertNoTempDirs(string install, int parentPid)
    {
        Assert.False(Directory.Exists(UpdateApplyPlan.StagingDirectory(install, parentPid)));
        Assert.False(Directory.Exists(UpdateApplyPlan.BackupDirectory(install, parentPid)));
    }

    private static Process StartBlockingParentProcess()
    {
        var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c set /p x=")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true
        });
        Assert.NotNull(p);
        return p;
    }

    private static void EnsureProcessExited(Process process)
    {
        if (process.HasExited) return;
        try { process.Kill(entireProcessTree: true); process.WaitForExit(TimeSpan.FromSeconds(5)); }
        catch (InvalidOperationException) { }
    }

    private static async Task<(string PackagePath, string Sha256)> PackAsync(string directoryPath, string contentDirectory)
    {
        var package = Path.Combine(directoryPath, "package.zip");
        ZipFile.CreateFromDirectory(contentDirectory, package);
        return (package, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(package))));
    }

    private static int StartExitedParentProcess()
    {
        using var parent = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true });
        Assert.NotNull(parent);
        parent.WaitForExit();
        return parent.Id;
    }

    private static void KillLeftoverProcesses(string executableName)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executableName)))
            using (p)
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
    }
}
