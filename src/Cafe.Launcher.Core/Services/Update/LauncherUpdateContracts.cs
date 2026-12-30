using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>启动器更新包的下载进度。</summary>
public readonly record struct LauncherUpdateProgress(
    long DownloadedBytes,
    long? TotalBytes,
    long BytesPerSecond = 0)
{
    public double Fraction => TotalBytes is > 0
        ? Math.Clamp((double)DownloadedBytes / TotalBytes.Value, 0d, 1d)
        : 0d;
}

/// <summary>包选择器用于匹配发布资产的当前宿主环境信息。</summary>
internal sealed record LauncherUpdateHostInfo(
    bool IsWindows,
    bool IsX64,
    bool IsInstallerInstall,
    bool IsLinuxAppImage = false,
    LauncherUpdateTarget LinuxPackageTarget = LauncherUpdateTarget.ExternalDownload);

/// <summary>将发布资产列表与当前宿主匹配后的选择结果。</summary>
internal sealed record LauncherUpdateSelection(
    LauncherUpdateTarget Target,
    ReleaseFile? Package,
    ReleaseFile? ChecksumManifest,
    LauncherUpdateInAppAvailability Availability)
{
    public static LauncherUpdateSelection External(LauncherUpdateInAppAvailability reason) =>
        new(LauncherUpdateTarget.ExternalDownload, Package: null, ChecksumManifest: null, reason);
}

/// <summary>应用内自更新准备阶段失败的原因分类。</summary>
public enum LauncherSelfUpdateFailureKind
{
    None = 0,
    Network,
    Io,
    Verification,
    UrlRejected
}

/// <summary>当前宿主采用的启动器更新交付方式。</summary>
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

/// <summary>当前宿主能否直接应用指定启动器发布版本及其原因。</summary>
public enum LauncherUpdateInAppAvailability
{
    Available,
    PlatformUnsupported,
    PackageUnverifiable,
    HelperMissing
}
