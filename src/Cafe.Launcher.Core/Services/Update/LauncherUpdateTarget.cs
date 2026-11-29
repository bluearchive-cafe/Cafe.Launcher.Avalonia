namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// How a launcher update should be delivered on the current host.
/// </summary>
public enum LauncherUpdateTarget
{
    /// <summary>No in-app apply path: hand the download page to the browser.</summary>
    ExternalDownload,

    /// <summary>Run the Inno installer silently through the detached helper.</summary>
    WindowsInstaller,

    /// <summary>Replace the portable installation directory from the release zip.</summary>
    WindowsPortable,

    /// <summary>Replace the running Linux AppImage file from the release AppImage.</summary>
    LinuxAppImage,

    /// <summary>Install the verified release package with APT.</summary>
    LinuxDeb,

    /// <summary>Install the verified release package with DNF.</summary>
    LinuxRpm,

    /// <summary>Install the verified release package with pacman.</summary>
    LinuxArch
}
