using System;
using System.IO;
using System.Runtime.InteropServices;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// Reads the current host facts. Installed-vs-portable is decided by the ownership
/// marker the Inno installer writes next to the executable (see the <c>.iss</c>);
/// its literal is mirrored here and kept in sync by a contract test.
/// </summary>
internal sealed class LauncherUpdateHostInfoProvider : ILauncherUpdateHostInfoProvider
{
    /// <summary>Must match the marker written by <c>installer/windows/Cafe.Launcher.iss</c>.</summary>
    internal const string InstallMarkerFileName = ".cafe-launcher-install";

    /// <inheritdoc />
    public LauncherUpdateHostInfo GetHostInfo()
    {
        var isWindows = OperatingSystem.IsWindows();
        return new LauncherUpdateHostInfo(
            IsWindows: isWindows,
            IsX64: RuntimeInformation.ProcessArchitecture == Architecture.X64,
            IsInstallerInstall: isWindows
                && File.Exists(Path.Combine(AppContext.BaseDirectory, InstallMarkerFileName)),
            IsLinuxAppImage: TryGetAppImagePath() is not null,
            LinuxPackageTarget: LinuxPackageUpdate.InstalledTarget(AppContext.BaseDirectory));
    }

    internal static string? TryGetAppImagePath() => OperatingSystem.IsLinux()
        ? ResolveAppImagePath(
            Environment.GetEnvironmentVariable("APPIMAGE"),
            Environment.GetEnvironmentVariable("APPDIR"),
            AppContext.BaseDirectory)
        : null;

    internal static string? ResolveAppImagePath(string? image, string? appDir, string baseDirectory)
    {
        if (string.IsNullOrEmpty(image) || !Path.IsPathFullyQualified(image)
            || string.IsNullOrEmpty(appDir) || !Path.IsPathFullyQualified(appDir)
            || !string.Equals(Path.TrimEndingDirectorySeparator(baseDirectory),
                Path.Combine(appDir, "usr", "bin"), StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            if (!AppImageUpdate.IsType2Image(image))
            {
                return null;
            }

            // The apply step needs to create sibling files and rename the image, not write into it.
            var probe = Path.Combine(Path.GetDirectoryName(image)!, $".cafe-update-probe-{Guid.NewGuid():N}");
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose);
            return image;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
