using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class LauncherUpdateApplierTests
{
    [Fact]
    public void TryStartApply_WhenPreparationIsNotReady_ReturnsFalse()
    {
        using var directory = TestDirectory.Create();
        var applier = CreateApplier(directory);

        Assert.False(applier.TryStartApply(LauncherSelfUpdatePreparation.External()));
        Assert.False(applier.TryStartApply(LauncherSelfUpdatePreparation.Failed(
            "verification failed",
            LauncherSelfUpdateFailureKind.Verification)));
    }

    [Fact]
    public void TryStartApply_WhenHelperExecutableIsMissing_ReturnsFalse()
    {
        using var directory = TestDirectory.Create();
        var applier = CreateApplier(directory);
        var preparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            Path.Combine(directory, "pkg.zip"),
            new string('a', 64));

        Assert.False(applier.TryStartApply(preparation));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryStartApply_WhenHelperIsNotExecutable_KeepsCurrentInstallation(bool appImage)
    {
        using var root = TestDirectory.Create();
        var install = root.Sub("app");
        Directory.CreateDirectory(install);
        var image = root.Sub("custom.AppImage");
        File.WriteAllText(image, "current image");
        var helper = Path.Combine(install, appImage
            ? UpdateHelperCommand.LinuxHelperExecutableName
            : UpdateHelperCommand.HelperExecutableName);
        File.WriteAllText(helper, "invalid executable");
        var applier = new LauncherUpdateApplier(root.DataRoot, new LocalDiagnostics(), root.Sub("temp"), install, () => image);
        var preparation = LauncherSelfUpdatePreparation.Ready(appImage
            ? LauncherUpdateTarget.LinuxAppImage
            : LauncherUpdateTarget.WindowsPortable, root.Sub("download"), new string('a', 64));

        Assert.False(applier.TryStartApply(preparation));
        Assert.Equal("invalid executable", File.ReadAllText(helper));
        Assert.Equal("current image", File.ReadAllText(image));
    }

    [Fact]
    public void TryStartApply_WhenAppImagePathCannotBeResolved_RefusesUpdate()
    {
        using var root = TestDirectory.Create();
        var applier = new LauncherUpdateApplier(root.DataRoot, new LocalDiagnostics(), root.Sub("temp"), root.Path, () => null);

        Assert.False(applier.TryStartApply(LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.LinuxAppImage, root.Sub("download"), new string('a', 64))));
        Assert.False(Directory.Exists(root.Sub("temp")));
    }

    [Fact]
    public void IsAvailable_WhenTheInstallationShipsTheHelper_IsTrue()
    {
        using var directory = TestDirectory.Create();
        var installDirectory = directory.Sub("app");
        Directory.CreateDirectory(installDirectory);
        var helperName = OperatingSystem.IsLinux()
            ? UpdateHelperCommand.LinuxHelperExecutableName
            : UpdateHelperCommand.HelperExecutableName;
        File.WriteAllText(Path.Combine(installDirectory, helperName), "helper");
        var applier = CreateApplier(directory, installDirectory);

        Assert.True(applier.IsAvailable);
    }

    [Fact]
    public void IsAvailable_WhenTheInstallationHasNoHelper_IsFalse()
    {
        using var directory = TestDirectory.Create();
        var installDirectory = directory.Sub("app");
        Directory.CreateDirectory(installDirectory);
        var applier = CreateApplier(directory, installDirectory);

        Assert.False(applier.IsAvailable);
    }

    [Fact]
    public void CleanupAbandonedHelperDirectories_RemovesOnlyGuidNamedSubdirectories()
    {
        using var directory = TestDirectory.Create();
        var tempRoot = Path.Combine(directory.Path, "temp");
        var abandoned = Path.Combine(tempRoot, "CafeLauncherUpdate", Guid.NewGuid().ToString("N"));
        var abandonedToo = Path.Combine(tempRoot, "CafeLauncherUpdate", Guid.NewGuid().ToString("N"));
        var foreign = Path.Combine(tempRoot, "CafeLauncherUpdate", "keep-me");
        Directory.CreateDirectory(abandoned);
        Directory.CreateDirectory(abandonedToo);
        Directory.CreateDirectory(foreign);
        File.WriteAllText(
            Path.Combine(abandoned, UpdateHelperCommand.HelperExecutableName),
            "stale helper copy");
        var applier = new LauncherUpdateApplier(directory.DataRoot, new LocalDiagnostics(), tempRoot, directory.Path);

        applier.CleanupAbandonedHelperDirectories();

        Assert.False(Directory.Exists(abandoned));
        Assert.False(Directory.Exists(abandonedToo));
        Assert.True(Directory.Exists(foreign));
    }

    [Fact]
    public void CleanupAbandonedHelperDirectories_WhenTempRootDoesNotExist_DoesNothing()
    {
        using var directory = TestDirectory.Create();
        var applier = new LauncherUpdateApplier(
            directory.DataRoot,
            new LocalDiagnostics(),
            Path.Combine(directory.Path, "absent"),
            directory.Path);

        applier.CleanupAbandonedHelperDirectories();
    }

    /// <summary>
    /// Points both seams at test-owned directories: the temp root the helper copies live under,
    /// and the installation directory the helper ships in (never the test host's own output
    /// directory, whose contents differ between machines).
    /// </summary>
    private static LauncherUpdateApplier CreateApplier(
        TestDirectory directory,
        string? installDirectory = null) =>
        new(
            directory.DataRoot,
            new LocalDiagnostics(),
            Path.Combine(directory.Path, "temp"),
            installDirectory ?? directory.Sub("app"));
}
