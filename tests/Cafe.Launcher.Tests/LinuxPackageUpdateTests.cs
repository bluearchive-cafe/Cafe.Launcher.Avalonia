using System.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class LinuxPackageUpdateTests
{
    [Theory]
    [InlineData("deb", "/opt/cafe-launcher/", LauncherUpdateTarget.LinuxDeb)]
    [InlineData("rpm", "/opt/cafe-launcher", LauncherUpdateTarget.LinuxRpm)]
    [InlineData("pacman", "/usr/lib/cafe-launcher/", LauncherUpdateTarget.LinuxArch)]
    [InlineData("pacman", "/opt/cafe-launcher/", LauncherUpdateTarget.ExternalDownload)]
    [InlineData("deb", "/home/user/portable", LauncherUpdateTarget.ExternalDownload)]
    [InlineData(null, "/opt/cafe-launcher", LauncherUpdateTarget.ExternalDownload)]
    public void ResolveTarget_RequiresTheInstalledWrapperAndDirectory(
        string? format, string directory, LauncherUpdateTarget expected) =>
        Assert.Equal(expected, LinuxPackageUpdate.ResolveTarget(format, directory));

    [Theory]
    [InlineData(LauncherUpdateTarget.LinuxDeb, ".deb", "/usr/bin/apt-get", "install", "/usr/bin/gnome-terminal", "--")]
    [InlineData(LauncherUpdateTarget.LinuxRpm, ".rpm", "/usr/bin/dnf", "install", "/usr/bin/konsole", "-e")]
    [InlineData(LauncherUpdateTarget.LinuxArch, ".pkg.tar.zst", "/usr/bin/pacman", "-U", "/usr/bin/xfce4-terminal", "--execute")]
    public void CreateStartInfo_PassesTheVerifiedLocalPathAsDataAndLeavesSudoInteractive(
        LauncherUpdateTarget target, string extension, string manager, string action, string terminal, string flag)
    {
        using var root = TestDirectory.Create();
        var package = root.Sub("Cafe's Launcher $HOME_linux-x64" + extension);
        var digest = new string('A', 64);
        string[] installed = [manager, terminal, "/usr/bin/sudo", "/usr/bin/cafe-launcher", package];

        var start = LinuxPackageUpdate.CreateStartInfo(
            LauncherSelfUpdatePreparation.Ready(target, package, digest), 42, installed.Contains);

        Assert.NotNull(start);
        Assert.Equal(terminal, start.FileName);
        Assert.False(start.UseShellExecute);
        Assert.False(start.RedirectStandardInput);
        Assert.Equal([flag, "/bin/sh", "-c", LinuxPackageUpdate.TerminalScript, "cafe-launcher-update",
            "42", package, digest.ToLowerInvariant(), manager, action, "/usr/bin/cafe-launcher"], start.ArgumentList);
        Assert.Contains("/usr/bin/sudo -k -- \"$manager\" \"$action\" -- \"$staged\"", LinuxPackageUpdate.TerminalScript);
    }

    [Theory]
    [InlineData("/usr/bin/apt-get")]
    [InlineData("/usr/bin/sudo")]
    [InlineData("/usr/bin/cafe-launcher")]
    [InlineData("/usr/bin/xterm")]
    [InlineData("package")]
    public void CreateStartInfo_WhenARequiredToolOrPackageIsAbsent_ReturnsNull(string missing)
    {
        using var root = TestDirectory.Create();
        var package = root.Sub("Cafe.Launcher_linux-x64.deb");
        string[] installed = ["/usr/bin/apt-get", "/usr/bin/sudo", "/usr/bin/cafe-launcher", "/usr/bin/xterm", package];
        Assert.Null(LinuxPackageUpdate.CreateStartInfo(
            LauncherSelfUpdatePreparation.Ready(LauncherUpdateTarget.LinuxDeb, package, new string('a', 64)), 42,
            path => installed.Contains(path) && path != (missing == "package" ? package : missing)));
    }

    [Fact]
    public async Task TerminalScript_WhenStagedPackageHasChanged_ReportsMismatchBeforeSudo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Requires Linux system shell utilities.");
        using var root = TestDirectory.Create();
        var package = root.Sub("Cafe x64's update_linux-x64.deb");
        File.WriteAllText(package, "tampered package");
        var start = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-c", LinuxPackageUpdate.TerminalScript, "test", "2147483647",
            package, new string('0', 64), "/invalid/manager", "install", "/invalid/launcher" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.Equal(1, process.ExitCode);
        Assert.Contains("SHA-256 verification failed", error, StringComparison.Ordinal);
        Assert.Equal("tampered package", File.ReadAllText(package));
    }

    [Theory]
    [InlineData("relative_linux-x64.deb", true)]
    [InlineData("wrong_linux-x64.rpm", true)]
    [InlineData("valid_linux-x64.deb", false)]
    public void CreateStartInfo_RejectsUnverifiedOrMismatchedInput(string name, bool validHash)
    {
        using var root = TestDirectory.Create();
        var package = name.StartsWith("relative", StringComparison.Ordinal) ? name : root.Sub(name);
        Assert.Null(LinuxPackageUpdate.CreateStartInfo(LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.LinuxDeb, package, validHash ? new string('a', 64) : "bad hash"), 42, _ => true));
    }
}
