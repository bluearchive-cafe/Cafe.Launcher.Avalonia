using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>Progress of a launcher update package download.</summary>
public readonly record struct LauncherUpdateProgress(
    long DownloadedBytes,
    long? TotalBytes,
    long BytesPerSecond = 0)
{
    public double Fraction => TotalBytes is > 0
        ? Math.Clamp((double)DownloadedBytes / TotalBytes.Value, 0d, 1d)
        : 0d;
}

/// <summary>The host facts the package selector answers from.</summary>
internal sealed record LauncherUpdateHostInfo(
    bool IsWindows,
    bool IsX64,
    bool IsInstallerInstall,
    bool IsLinuxAppImage = false,
    LauncherUpdateTarget LinuxPackageTarget = LauncherUpdateTarget.ExternalDownload);

/// <summary>Result of matching a release against the current host.</summary>
internal sealed record LauncherUpdateSelection(
    LauncherUpdateTarget Target,
    ReleaseFile? Package,
    ReleaseFile? ChecksumManifest,
    LauncherUpdateInAppAvailability Availability)
{
    public static LauncherUpdateSelection External(LauncherUpdateInAppAvailability reason) =>
        new(LauncherUpdateTarget.ExternalDownload, Package: null, ChecksumManifest: null, reason);
}

/// <summary>Why an in-app self-update preparation failed.</summary>
public enum LauncherSelfUpdateFailureKind
{
    None = 0,
    Network,
    Io,
    Verification,
    UrlRejected
}

/// <summary>How a launcher update should be delivered on the current host.</summary>
public enum LauncherUpdateTarget
{
    ExternalDownload,
    WindowsInstaller,
    WindowsPortable,
    LinuxAppImage,
    LinuxDeb,
    LinuxRpm,
    LinuxArch
}

/// <summary>Why this host can or cannot apply an offered launcher release itself (ADR-027).</summary>
public enum LauncherUpdateInAppAvailability
{
    Available,
    PlatformUnsupported,
    PackageUnverifiable,
    HelperMissing
}
