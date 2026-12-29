using System;
using System.Diagnostics.CodeAnalysis;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 启动器自更新包后缀与目标分类的唯一出处：包选择、Linux 系统包安装、更新应用器与发布信任校验共用。
/// </summary>
internal static class LauncherUpdatePackages
{
    /// <summary>Suffix of the Inno installer asset for the installer build.</summary>
    internal const string WindowsInstallerSuffix = "_setup.exe";

    /// <summary>Suffix of the portable archive for the unpacked build.</summary>
    internal const string WindowsPortableSuffix = "_win-x64.zip";

    /// <summary>Suffix of the Linux x64 AppImage asset.</summary>
    internal const string LinuxAppImageSuffix = "_linux-x64.AppImage";

    /// <summary>Suffix of the Debian/Ubuntu Linux x64 package asset.</summary>
    internal const string LinuxDebSuffix = "_linux-x64.deb";

    /// <summary>Suffix of the Fedora/RHEL Linux x64 package asset.</summary>
    internal const string LinuxRpmSuffix = "_linux-x64.rpm";

    /// <summary>Suffix of the Arch Linux x64 package asset.</summary>
    internal const string LinuxArchSuffix = "_linux-x64.pkg.tar.zst";

    private static readonly string[] InAppPackageAssetSuffixes =
    [
        WindowsInstallerSuffix,
        WindowsPortableSuffix,
        ".AppImage",
        ".deb",
        ".rpm",
        ".pkg.tar.zst"
    ];

    /// <summary>
    /// Resolves the release asset suffix for <paramref name="target"/>, or returns <see langword="false"/>
    /// for <see cref="LauncherUpdateTarget.ExternalDownload"/> and unknown targets.
    /// </summary>
    internal static bool TryGetSuffix(
        LauncherUpdateTarget target,
        [NotNullWhen(true)] out string? suffix)
    {
        suffix = target switch
        {
            LauncherUpdateTarget.WindowsInstaller => WindowsInstallerSuffix,
            LauncherUpdateTarget.WindowsPortable => WindowsPortableSuffix,
            LauncherUpdateTarget.LinuxAppImage => LinuxAppImageSuffix,
            LauncherUpdateTarget.LinuxDeb => LinuxDebSuffix,
            LauncherUpdateTarget.LinuxRpm => LinuxRpmSuffix,
            LauncherUpdateTarget.LinuxArch => LinuxArchSuffix,
            _ => null
        };
        return suffix is not null;
    }

    /// <summary>
    /// Whether <paramref name="target"/> is installed through the distribution's package manager
    /// rather than the standalone update helper.
    /// </summary>
    internal static bool IsLinuxPackageManagerTarget(LauncherUpdateTarget target) => target is
        LauncherUpdateTarget.LinuxDeb
        or LauncherUpdateTarget.LinuxRpm
        or LauncherUpdateTarget.LinuxArch;

    /// <summary>
    /// Assets that Windows or Linux self-update can stage and apply in-app. Their names
    /// are bound to the declared version and restricted to a single file name segment:
    /// SHA256SUMS has no version segment by design, and other assets are only handed to
    /// the browser.
    /// </summary>
    internal static bool IsInAppUpdatePackageAsset(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        foreach (var suffix in InAppPackageAssetSuffixes)
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
