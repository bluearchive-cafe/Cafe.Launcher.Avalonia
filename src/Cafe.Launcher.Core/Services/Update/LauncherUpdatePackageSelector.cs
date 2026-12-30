using System;
using System.Collections.Generic;
using System.IO;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 为受支持的 Windows 与 Linux x64 安装形态挑选可校验的发布资产；
/// 若不满足条件则回退为浏览器外部下载，并附带界面应展示的原因。
/// </summary>
internal static class LauncherUpdatePackageSelector
{
    /// <summary>承载单次发布各文件 SHA-256 摘要的校验清单资产名。</summary>
    internal const string ChecksumManifestFileName = "SHA256SUMS";

    /// <summary>
    /// 根据当前宿主信息 <paramref name="host"/> 从发布资产列表中解析更新选择结果。
    /// </summary>
    public static LauncherUpdateSelection Select(
        LauncherUpdateHostInfo host,
        IReadOnlyList<ReleaseFile> files)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(files);

        if (!host.IsX64)
        {
            return LauncherUpdateSelection.External(LauncherUpdateInAppAvailability.PlatformUnsupported);
        }

        var target = host.IsWindows
            ? (host.IsInstallerInstall ? LauncherUpdateTarget.WindowsInstaller : LauncherUpdateTarget.WindowsPortable)
            : host.IsLinuxAppImage ? LauncherUpdateTarget.LinuxAppImage : host.LinuxPackageTarget;
        if (!LauncherUpdatePackages.TryGetSuffix(target, out var packageSuffix))
        {
            return LauncherUpdateSelection.External(LauncherUpdateInAppAvailability.PlatformUnsupported);
        }

        var package = FindBySuffix(files, packageSuffix);
        var checksumManifest = FindByName(files, ChecksumManifestFileName);
        if (package is null || checksumManifest is null)
        {
            return LauncherUpdateSelection.External(LauncherUpdateInAppAvailability.PackageUnverifiable);
        }

        return new LauncherUpdateSelection(
            target,
            package,
            checksumManifest,
            LauncherUpdateInAppAvailability.Available);
    }

    /// <summary>
    /// 判断 <paramref name="name"/> 能否直接作为更新目录下的单段暂存文件名：
    /// 必须非空、不是 <c>"."</c> 或 <c>".."</c>，且不包含路径分隔符或非法文件名字符。
    /// </summary>
    /// <remarks>
    /// 资产名来自发布元数据（或代理应答），而它最终会成为数据根下的文件名，所以必须在这里
    /// 就拒绝越界形态，而不是依赖拼接后再看结果。'/' 与 '\' 都显式检查：Windows 把两者都当
    /// 分隔符，Unix 只把 '/' 当分隔符，只靠 <c>Path.GetFileName</c> 会让
    /// <c>..\..\x_setup.exe</c> 在 Unix 上原样通过、再由 Windows 消费方重新解释成上跳。
    /// </remarks>
    internal static bool IsSingleFileNameSegment(string? name)
    {
        if (string.IsNullOrEmpty(name)
            || name == "."
            || name == ".."
            || name.Contains('/')
            || name.Contains('\\'))
        {
            return false;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        // 驱动器前缀、尾随分隔符等仍可能让取文件名结果与原串不同；必须原样往返。
        return string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal);
    }

    /// <summary>按不区分大小写的方式查找名称以 <paramref name="suffix"/> 结尾的发布资产。</summary>
    internal static ReleaseFile? FindBySuffix(IReadOnlyList<ReleaseFile> files, string suffix)
    {
        foreach (var file in files)
        {
            if (file.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        return null;
    }

    /// <summary>按序号且不区分大小写的方式查找名称完全匹配 <paramref name="name"/> 的发布资产。</summary>
    internal static ReleaseFile? FindByName(IReadOnlyList<ReleaseFile> files, string name)
    {
        foreach (var file in files)
        {
            if (string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return file;
            }
        }

        return null;
    }
}
