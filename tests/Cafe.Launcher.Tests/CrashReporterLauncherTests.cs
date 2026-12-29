using System.ComponentModel;
using System.Diagnostics;
using Cafe.Launcher.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class CrashReporterLauncherTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryLaunch_WhenProcessPathIsMissing_ReturnsFalseWithoutStarting(string? processPath)
    {
        var started = false;
        var launcher = new CrashReporterLauncher(
            () => processPath,
            _ =>
            {
                started = true;
                return null;
            });

        Assert.False(launcher.TryLaunch("crash.json"));
        Assert.False(started);
    }

    [Fact]
    public void TryLaunch_WhenSnapshotPathProvided_PassesCrashReportFlagAndSnapshotPath()
    {
        ProcessStartInfo? captured = null;
        var launcher = new CrashReporterLauncher(
            () => "/app/Cafe.Launcher",
            startInfo =>
            {
                captured = startInfo;
                return new Process();
            });

        var launched = launcher.TryLaunch("/tmp/crash-snapshot.json");

        Assert.True(launched);
        Assert.NotNull(captured);
        Assert.Equal("/app/Cafe.Launcher", captured.FileName);
        Assert.False(captured.UseShellExecute);
        Assert.Equal([Program.CrashReportArgument, "/tmp/crash-snapshot.json"], captured.ArgumentList);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryLaunch_WhenSnapshotPathIsBlank_OmitsSnapshotArgument(string snapshotPath)
    {
        ProcessStartInfo? captured = null;
        var launcher = new CrashReporterLauncher(
            () => "/app/Cafe.Launcher",
            startInfo =>
            {
                captured = startInfo;
                return new Process();
            });

        Assert.True(launcher.TryLaunch(snapshotPath));
        Assert.NotNull(captured);
        Assert.Equal([Program.CrashReportArgument], captured.ArgumentList);
    }

    [Fact]
    public void TryLaunch_WhenProcessStarterReturnsNull_ReturnsFalse()
    {
        var launcher = new CrashReporterLauncher(
            () => "/app/Cafe.Launcher",
            _ => null);

        Assert.False(launcher.TryLaunch("crash.json"));
    }

    [Theory]
    [InlineData(typeof(Win32Exception))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NotSupportedException))]
    public void TryLaunch_WhenProcessStartThrowsExpectedFailure_ReturnsFalse(Type exceptionType)
    {
        var launcher = new CrashReporterLauncher(
            () => "/app/Cafe.Launcher",
            _ => throw (Exception)Activator.CreateInstance(exceptionType)!);

        Assert.False(launcher.TryLaunch("crash.json"));
    }

    [Fact]
    public void TryLaunch_WhenProcessStartThrowsUnexpectedException_Propagates()
    {
        var launcher = new CrashReporterLauncher(
            () => "/app/Cafe.Launcher",
            _ => throw new ArgumentException("unexpected"));

        Assert.Throws<ArgumentException>(() => launcher.TryLaunch("crash.json"));
    }
}
