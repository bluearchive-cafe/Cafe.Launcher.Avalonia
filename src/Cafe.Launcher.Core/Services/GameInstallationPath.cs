using System;
using System.IO;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

internal sealed class GameInstallationPath : IGameInstallationPath
{
    private readonly YostarGameProfile gameProfile;

    public GameInstallationPath(YostarGameProfile gameProfile)
    {
        this.gameProfile = gameProfile;
    }

    public string GetDefaultGamePath()
    {
        return GetDefaultGamePath(
            AppContext.BaseDirectory,
            Environment.GetEnvironmentVariable("APPIMAGE"),
            Environment.GetEnvironmentVariable("CAFE_LAUNCHER_PACKAGE_FORMAT"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    internal string GetDefaultGamePath(
        string applicationBaseDirectory,
        string? appImagePath,
        string? packageFormat,
        string userProfileDirectory)
    {
        // 与官方启动器的默认下载路径策略保持一致：游戏默认位于启动器所在目录的父目录，
        // 与启动器目录并列（而非嵌套在其内部），以避免启动器自更新时覆盖游戏文件。
        // NormalizeGamePath 与官方路径规范化逻辑一致，因此只需传入相同的基准目录（即父目录）。
        // 打包版 Linux 安装属于例外：AppImage 运行在临时只读挂载目录，系统包则安装在
        // /opt 等受保护路径下，此时改用用户主目录，避免建议需要提权才能创建的路径。
        var isPackagedInstall = !string.IsNullOrWhiteSpace(appImagePath)
            || !string.IsNullOrWhiteSpace(packageFormat);
        var baseDirectory = isPackagedInstall &&
            !string.IsNullOrWhiteSpace(userProfileDirectory)
            ? userProfileDirectory
            : Path.Combine(applicationBaseDirectory, "..");
        return NormalizeGamePath(baseDirectory);
    }

    public string NormalizeGamePath(string path)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var segments = normalized.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        if (EndsWithSegments(segments, [gameProfile.RootFolderName, gameProfile.GameFolderName]))
        {
            return normalized;
        }

        if (EndsWithSegments(segments, [gameProfile.RootFolderName]))
        {
            return Path.Combine(normalized, gameProfile.GameFolderName);
        }

        return Path.Combine(normalized, gameProfile.RootFolderName, gameProfile.GameFolderName);
    }

    private static bool EndsWithSegments(string[] value, string[] suffix)
    {
        if (value.Length < suffix.Length)
        {
            return false;
        }

        var offset = value.Length - suffix.Length;
        for (var i = 0; i < suffix.Length; i++)
        {
            if (!string.Equals(value[offset + i], suffix[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
