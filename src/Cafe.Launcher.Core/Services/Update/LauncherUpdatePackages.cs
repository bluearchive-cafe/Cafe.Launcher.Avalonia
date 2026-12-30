using System;
using System.Diagnostics.CodeAnalysis;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 启动器自更新包后缀与目标分类的唯一出处：包选择、Linux 系统包安装、更新应用器与发布信任校验共用。
/// </summary>
internal static class LauncherUpdatePackages
{
    /// <summary>Windows 安装版（Inno 安装程序）资产后缀。</summary>
    internal const string WindowsInstallerSuffix = "_setup.exe";

    /// <summary>Windows 便携版压缩包资产后缀。</summary>
    internal const string WindowsPortableSuffix = "_win-x64.zip";

    /// <summary>Linux x64 AppImage 资产后缀。</summary>
    internal const string LinuxAppImageSuffix = "_linux-x64.AppImage";

    /// <summary>Debian/Ubuntu Linux x64 系统包资产后缀。</summary>
    internal const string LinuxDebSuffix = "_linux-x64.deb";

    /// <summary>Fedora/RHEL Linux x64 系统包资产后缀。</summary>
    internal const string LinuxRpmSuffix = "_linux-x64.rpm";

    /// <summary>Arch Linux x64 系统包资产后缀。</summary>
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
    /// 解析 <paramref name="target"/> 对应的发布资产后缀；对于 <see cref="LauncherUpdateTarget.ExternalDownload"/>
    /// 或未知目标返回 <see langword="false"/>。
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
    /// 判断 <paramref name="target"/> 是否通过 Linux 发行版包管理器安装，而非由独立更新助手应用。
    /// </summary>
    internal static bool IsLinuxPackageManagerTarget(LauncherUpdateTarget target) => target is
        LauncherUpdateTarget.LinuxDeb
        or LauncherUpdateTarget.LinuxRpm
        or LauncherUpdateTarget.LinuxArch;

    /// <summary>
    /// 判断指定文件名是否属于 Windows 或 Linux 应用内自更新可暂存并应用的安装包资产。
    /// 此类资产文件名需与声明版本号绑定并限制为单段文件名；<c>SHA256SUMS</c> 按设计不含版本号，其余资产仅交由浏览器下载。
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
