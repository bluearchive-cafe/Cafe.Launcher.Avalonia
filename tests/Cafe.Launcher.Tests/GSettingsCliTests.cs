using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class GSettingsCliTests
{
    [Fact]
    public void ReadFromExecutable_WhenExecutableDoesNotExist_ReturnsNull()
    {
        var output = GSettingsCli.ReadFromExecutable(
            $"cafe-nonexistent-gsettings-{Guid.NewGuid():N}",
            ["get", "org.gnome.desktop.interface", "enable-animations"],
            timeoutMilliseconds: 500);

        Assert.Null(output);
    }

    [Fact]
    public void ReadFromExecutable_WhenCommandSucceeds_ReturnsCapturedStandardOutput()
    {
        var (fileName, arguments) = OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/c", "echo true" })
            : ("/bin/sh", new[] { "-c", "printf 'true\n'" });

        var output = GSettingsCli.ReadFromExecutable(fileName, arguments, timeoutMilliseconds: 5000);

        Assert.NotNull(output);
        Assert.Equal("true", output.Trim());
    }

    [Fact]
    public void ReadFromExecutable_WhenCommandTimesOut_KillsProcessAndReturnsNull()
    {
        var (fileName, arguments) = OperatingSystem.IsWindows()
            ? (Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/c", "ping -n 6 127.0.0.1 >nul" })
            : ("/bin/sh", new[] { "-c", "sleep 5" });

        var output = GSettingsCli.ReadFromExecutable(fileName, arguments, timeoutMilliseconds: 100);

        Assert.Null(output);
    }
}
