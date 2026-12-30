using System;
using System.IO;
using System.Runtime.InteropServices;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 读取当前宿主环境信息。Windows 下通过 Inno 安装程序在可执行文件旁写入的标记文件区分安装版与便携版，
/// 其文件名常量与安装脚本保持一致，并由契约测试校验同步。
/// </summary>
internal sealed class LauncherUpdateHostInfoProvider : ILauncherUpdateHostInfoProvider
{
    /// <summary>必须与 <c>installer/windows/Cafe.Launcher.iss</c> 中写入的安装标记文件名保持一致。</summary>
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

            // 更新应用阶段需要在同目录创建临时文件并重命名替换 AppImage，因此探测目录可写性而非镜像本身。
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
