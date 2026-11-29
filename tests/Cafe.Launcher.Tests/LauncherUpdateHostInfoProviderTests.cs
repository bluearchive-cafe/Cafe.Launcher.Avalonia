using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class LauncherUpdateHostInfoProviderTests
{
    [Fact]
    public void GetHostInfo_OnNonWindowsHost_ReportsNonWindowsAndNotInstaller()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The installed-vs-portable marker only applies to Windows.");

        var info = new LauncherUpdateHostInfoProvider().GetHostInfo();

        Assert.False(info.IsWindows);
        Assert.False(info.IsInstallerInstall);
    }

    [Fact]
    public void ResolveAppImagePath_UsesTheImageOnlyForThePackagedLauncher()
    {
        using var root = TestDirectory.Create();
        var image = root.Sub("Custom launcher name.AppImage");
        File.WriteAllBytes(image, "\u007fELF\u0000\u0000\u0000\u0000AI\u0002"u8.ToArray());
        var appDir = root.Sub("mount");
        var packagedBin = Path.Combine(appDir, "usr", "bin") + Path.DirectorySeparatorChar;

        Assert.Equal(image, LauncherUpdateHostInfoProvider.ResolveAppImagePath(image, appDir, packagedBin));
        Assert.Null(LauncherUpdateHostInfoProvider.ResolveAppImagePath(image, appDir, root.Sub("elsewhere")));
        Assert.Null(LauncherUpdateHostInfoProvider.ResolveAppImagePath("relative.AppImage", appDir, packagedBin));
        File.WriteAllText(image, "not an AppImage");
        Assert.Null(LauncherUpdateHostInfoProvider.ResolveAppImagePath(image, appDir, packagedBin));
    }
}
