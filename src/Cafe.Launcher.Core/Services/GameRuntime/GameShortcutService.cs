using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 提供快捷方式所需的本地化显示名与历史语言文件名（由表现层注入，Core-only 宿主可省略并回退到游戏档案名）。
/// </summary>
public sealed record GameShortcutDisplayNames(
    Func<string> GetCurrentDisplayName,
    Func<IReadOnlyList<string>> GetLegacyLocalizedDisplayNames);

/// <summary>已安装游戏的桌面级集成能力：快捷方式管理与目录打开。</summary>
public interface IGameShortcutService
{
    /// <summary>
    /// 创建用于启动已安装游戏的桌面快捷方式。文件名采用游戏档案中的稳定标识，
    /// 切换界面语言不会导致快捷方式改名。
    /// </summary>
    Task<GameShortcutResult> CreateDesktopShortcutAsync(LauncherStatusSnapshot snapshot);

    /// <summary>删除游戏的桌面快捷方式（含旧版本按本地化名称生成的快捷方式）。</summary>
    Task<GameShortcutResult> DeleteDesktopShortcutAsync(LauncherStatusSnapshot snapshot);

    /// <summary>在系统文件管理器中打开已安装的游戏目录。</summary>
    bool TryOpenGameFolder(LauncherStatusSnapshot snapshot);
}

internal sealed class GameShortcutService : IGameShortcutService
{
    private readonly YostarGameProfile gameProfile;
    private readonly GameShortcutDisplayNames? displayNames;
    private readonly Func<string, bool> openDirectory;
    private readonly Func<bool> isWindowsPlatform;
    private readonly Func<bool> isLinuxPlatform;
    private readonly Func<string?> launcherExecutablePath;

    /// <summary>
    /// 封装平台与外部副作用依赖，避免新增依赖时继续膨胀构造函数参数列表。
    /// </summary>
    internal sealed record ShortcutEnvironment(
        Func<string, bool> OpenDirectory,
        Func<bool> IsWindowsPlatform,
        Func<bool> IsLinuxPlatform,
        Func<string?> LauncherExecutablePath)
    {
        public static ShortcutEnvironment ForCurrentPlatform() => new(
            ShellFolderOpener.OpenInFileManager,
            OperatingSystem.IsWindows,
            OperatingSystem.IsLinux,
            ResolveCurrentLauncherExecutablePath);
    }

    public GameShortcutService(YostarGameProfile gameProfile, GameShortcutDisplayNames? displayNames = null)
        : this(gameProfile, displayNames, ShortcutEnvironment.ForCurrentPlatform())
    {
    }

    internal GameShortcutService(
        YostarGameProfile gameProfile,
        GameShortcutDisplayNames? displayNames,
        Func<string, bool> openDirectory)
        : this(gameProfile, displayNames, new ShortcutEnvironment(
            openDirectory,
            OperatingSystem.IsWindows,
            OperatingSystem.IsLinux,
            ResolveCurrentLauncherExecutablePath))
    {
    }

    internal GameShortcutService(
        YostarGameProfile gameProfile,
        GameShortcutDisplayNames? displayNames,
        ShortcutEnvironment environment)
    {
        this.gameProfile = gameProfile;
        this.displayNames = displayNames;
        openDirectory = environment.OpenDirectory;
        isWindowsPlatform = environment.IsWindowsPlatform;
        isLinuxPlatform = environment.IsLinuxPlatform;
        launcherExecutablePath = environment.LauncherExecutablePath;
    }

    private static string? ResolveCurrentLauncherExecutablePath() =>
        ResolveLauncherExecutablePath(Environment.ProcessPath,
            OperatingSystem.IsLinux() ? Environment.GetEnvironmentVariable("APPIMAGE") : null);

    /// <summary>AppImage 快捷方式必须指向镜像文件，而非退出即消失的挂载目录。</summary>
    internal static string? ResolveLauncherExecutablePath(string? processPath, string? appImagePath) =>
        !string.IsNullOrWhiteSpace(appImagePath)
        && Path.IsPathFullyQualified(appImagePath)
        && File.Exists(appImagePath)
            ? appImagePath
            : processPath;

    public Task<GameShortcutResult> CreateDesktopShortcutAsync(LauncherStatusSnapshot snapshot) =>
        CreateShortcutInDirectoryAsync(snapshot, ResolveDesktopDirectory());

    public Task<GameShortcutResult> DeleteDesktopShortcutAsync(LauncherStatusSnapshot snapshot) =>
        Task.FromResult(DeleteShortcutInDirectory(snapshot, ResolveDesktopDirectory()));

    /// <summary>
    /// 桌面目录；平台不受支持时为 null（调用方据此报 UnsupportedPlatform）。
    /// </summary>
    /// <remarks>
    /// 创建那条路径此前直接读 <see cref="OperatingSystem"/>，绕过了
    /// <see cref="ShortcutEnvironment"/> 注入的探针，于是测试换不动它的平台判断——只有删除那条
    /// 能被接缝切换。两个入口共用这一处判定后，平台问题在测试里可复现，生产行为不变（注入的
    /// 探针本来就是同一对 <see cref="OperatingSystem"/> 调用）。
    /// </remarks>
    private string? ResolveDesktopDirectory() =>
        isWindowsPlatform() || isLinuxPlatform()
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : null;

    /// <summary>
    /// 删除桌面快捷方式。与创建共用 <see cref="ResolveStableShortcutFileName"/>，
    /// 并额外清理旧版本按各支持语言生成的本地化入口，确保切换界面语言后卸载不留残余；
    /// 此处刻意不解析启动目标，因为游戏文件可能已被删除，而文件名无需依赖目标存在。
    /// </summary>
    internal GameShortcutResult DeleteShortcutInDirectory(
        LauncherStatusSnapshot snapshot,
        string? targetDirectory)
    {
        if ((!isWindowsPlatform() && !isLinuxPlatform()) || string.IsNullOrWhiteSpace(targetDirectory))
        {
            return new GameShortcutResult(GameShortcutStatus.UnsupportedPlatform);
        }

        var executablePath = Path.Combine(
            snapshot.LocalGame.GamePath ?? "",
            gameProfile.GameExecutableFileName);
        var stableShortcutPath = BuildShortcutPath(
            targetDirectory, ResolveStableShortcutFileName(executablePath));

        // 稳定名先删，再清掉任一语言写下的旧入口；全部找不到才算 NotFound。
        string? deletedPath = null;
        foreach (var shortcutPath in EnumerateExistingShortcutPaths(targetDirectory, executablePath))
        {
            try
            {
                File.Delete(shortcutPath);
                deletedPath ??= shortcutPath;
            }
            catch (Exception exception)
            {
                return new GameShortcutResult(GameShortcutStatus.Failed, exception.Message);
            }
        }

        return deletedPath is null
            ? new GameShortcutResult(GameShortcutStatus.NotFound, stableShortcutPath)
            : new GameShortcutResult(GameShortcutStatus.Deleted, deletedPath);
    }

    /// <summary>
    /// 稳定名与各语言旧名中实际存在的入口，按删除顺序排列。旧名只来自本地化资源，
    /// 不猜别的文件名：同目录下无关的桌面文件不会被碰。
    /// </summary>
    private IEnumerable<string> EnumerateExistingShortcutPaths(
        string targetDirectory,
        string executablePath)
    {
        var stablePath = BuildShortcutPath(
            targetDirectory, ResolveStableShortcutFileName(executablePath));
        if (File.Exists(stablePath))
        {
            yield return stablePath;
        }

        foreach (var legacyPath in EnumerateLegacyShortcutPaths(targetDirectory, executablePath))
        {
            yield return legacyPath;
        }
    }

    /// <summary>
    /// 旧版本按界面语言写下的入口路径（不含稳定名、只含实际存在的文件）。创建后的
    /// 清理与卸载共用这一份枚举，两处对「哪些旧名字算自己的」因此不会分叉。
    /// </summary>
    private IEnumerable<string> EnumerateLegacyShortcutPaths(
        string targetDirectory,
        string executablePath)
    {
        var stablePath = BuildShortcutPath(
            targetDirectory, ResolveStableShortcutFileName(executablePath));
        foreach (var legacyName in ResolveLegacyShortcutFileNames())
        {
            var legacyPath = BuildShortcutPath(targetDirectory, legacyName);

            // 稳定名与旧名理论上不会重合；重合时按稳定名处理，不再当作旧入口。
            if (!string.Equals(legacyPath, stablePath, StringComparison.Ordinal)
                && File.Exists(legacyPath))
            {
                yield return legacyPath;
            }
        }
    }

    /// <summary>
    /// 旧版本按界面语言生成的快捷方式文件名（去掉扩展名）。来源由表现层经
    /// <see cref="GameShortcutDisplayNames"/> 注入，Core 不直接依赖本地化资源。
    /// </summary>
    private IEnumerable<string> ResolveLegacyShortcutFileNames()
    {
        if (displayNames is null)
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var displayName in displayNames.GetLegacyLocalizedDisplayNames())
        {
            if (string.IsNullOrEmpty(displayName))
            {
                continue;
            }

            var sanitized = SanitizeFileName(displayName);
            if (sanitized.Length > 0 && seen.Add(sanitized))
            {
                yield return sanitized;
            }
        }
    }

    private string BuildShortcutPath(string targetDirectory, string shortcutFileName)
    {
        var extension = isLinuxPlatform() ? ".desktop" : ".lnk";
        return Path.Combine(targetDirectory, $"{shortcutFileName}{extension}");
    }

    internal Task<GameShortcutResult> CreateShortcutInDirectoryAsync(
        LauncherStatusSnapshot snapshot,
        string? targetDirectory)
    {
        // 保留原 async 方法的异常契约：同步参数/平台探针异常也包装为 faulted Task。
        try
        {
            return Task.FromResult(CreateShortcutInDirectory(snapshot, targetDirectory));
        }
        catch (Exception exception)
        {
            return Task.FromException<GameShortcutResult>(exception);
        }
    }

    private GameShortcutResult CreateShortcutInDirectory(
        LauncherStatusSnapshot snapshot,
        string? targetDirectory)
    {
        if (isLinuxPlatform())
        {
            return CreateLinuxDesktopEntry(snapshot, targetDirectory);
        }

        // OperatingSystem 检查用于满足 COM 调用前的平台分析器要求；
        // isWindowsPlatform 接缝仅用于测试固定平台分支。
        if (!isWindowsPlatform()
            || !OperatingSystem.IsWindows()
            || string.IsNullOrWhiteSpace(targetDirectory))
        {
            return new GameShortcutResult(GameShortcutStatus.UnsupportedPlatform);
        }

        var targetResolution = GameLaunchTargetResolution.Resolve(snapshot);
        if (!targetResolution.Resolved)
        {
            return new GameShortcutResult(GameShortcutStatus.GameNotResolved);
        }

        var target = targetResolution.Target!;

        // Windows 快捷方式刻意绕过启动器（不同于经由 --launch-game 的 Linux .desktop）：
        // 双击时应直接启动游戏。单独运行游戏本体无法启动，因此目标指向分发自带的启动脚本（如 run.bat）。
        var startScriptPath = Path.Combine(
            target.WorkingDirectory,
            gameProfile.GameStartScriptFileName);
        if (!File.Exists(startScriptPath))
        {
            return new GameShortcutResult(GameShortcutStatus.GameNotResolved);
        }

        var shortcutFileName = ResolveStableShortcutFileName(target.ExecutablePath);
        var shortcutPath = Path.Combine(targetDirectory, $"{shortcutFileName}.lnk");
        var iconPath = ResolveShortcutIconPath(
            snapshot,
            target.ExecutablePath,
            gameProfile.GameExecutableFileName);
        try
        {
            WindowsShellLink.Save(startScriptPath, target.WorkingDirectory, iconPath, shortcutPath);

            // 新入口落盘后再清旧语言名：写入失败时旧入口仍在，不会两头落空。
            TryDeleteLegacyShortcutPaths(targetDirectory, target.ExecutablePath);
            return new GameShortcutResult(GameShortcutStatus.Created, shortcutPath);
        }
        catch (Exception exception)
        {
            return new GameShortcutResult(GameShortcutStatus.Failed, exception.Message);
        }
    }

    /// <summary>
    /// 创建 Linux 桌面入口文件。不同于直接指向游戏启动脚本的 Windows <c>.lnk</c>，
    /// Linux 入口始终经由启动器并携带 <c>--launch-game</c> 参数启动，以确保清单校验、
    /// 更新检查、运行器选择与诊断流程全部生效。
    /// </summary>
    internal GameShortcutResult CreateLinuxDesktopEntry(
        LauncherStatusSnapshot snapshot,
        string? targetDirectory)
    {
        if (!isLinuxPlatform() || string.IsNullOrWhiteSpace(targetDirectory))
        {
            return new GameShortcutResult(GameShortcutStatus.UnsupportedPlatform);
        }

        var launcherPath = launcherExecutablePath();
        if (string.IsNullOrWhiteSpace(launcherPath) || !File.Exists(launcherPath))
        {
            // 保持服务返回结果结构化，由上层流程将该状态映射为本地化的“快捷方式目标缺失”提示。
            return new GameShortcutResult(GameShortcutStatus.GameNotResolved);
        }

        if (!GameLaunchTargetResolution.Resolve(snapshot).Resolved)
        {
            return new GameShortcutResult(GameShortcutStatus.GameNotResolved);
        }

        var entryName = ResolveStableShortcutFileName(launcherPath);
        var entryPath = Path.Combine(targetDirectory, $"{entryName}.desktop");
        var iconPath = ResolveLinuxIconPath(launcherPath);
        try
        {
            var displayName = displayNames?.GetCurrentDisplayName();
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = gameProfile.Tag;
            }

            WriteDesktopEntry(entryPath, displayName, launcherPath, iconPath);
            if (OperatingSystem.IsLinux())
            {
                // 桌面环境仅启动具备可执行权限的 .desktop 文件。
                File.SetUnixFileMode(
                    entryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                    | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                    | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

            // 新入口落盘后再清旧语言名：写入失败时旧入口仍在，不会两头落空。
            TryDeleteLegacyShortcutPaths(targetDirectory, launcherPath);
            return new GameShortcutResult(GameShortcutStatus.Created, entryPath);
        }
        catch (Exception exception)
        {
            return new GameShortcutResult(GameShortcutStatus.Failed, exception.Message);
        }
    }

    /// <summary>
    /// 生成单个启动入口的 <c>.desktop</c> 文件内容。入口始终经由启动器携带
    /// <c>--launch-game</c> 参数启动（而非直接执行游戏文件），以复用清单校验、
    /// 更新检查、运行器选择与诊断能力。公开为 internal 供测试逐字节断言格式。
    /// </summary>
    internal static string BuildDesktopEntry(string displayName, string launcherPath, string? iconPath)
    {
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("[Desktop Entry]");
        builder.AppendLine("Type=Application");
        builder.AppendLine(CultureInfo.InvariantCulture, $"Name={EscapeDesktopValue(displayName)}");
        // GLib 在展开字段码前检查 Exec 的首个程序是否存在；%% 路径需作为 env 的参数展开。
        var executable = launcherPath.Contains('%')
            ? "/usr/bin/env -- " + QuoteDesktopExecutable(launcherPath)
            : QuoteDesktopExecutable(launcherPath);
        builder.AppendLine(CultureInfo.InvariantCulture, $"Exec={executable} {LauncherConstants.LaunchGameArgument}");
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"Icon={EscapeDesktopValue(iconPath)}");
        }

        builder.AppendLine("Terminal=false");
        builder.Append("Categories=Game;");
        return builder.ToString();
    }

    // Exec 先转义双引号参数与字段码，再转义 desktop 字符串；反斜杠必须经过两层解析。
    private static string QuoteDesktopExecutable(string path) =>
        "\"" + EscapeDesktopValue(path.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal)) + "\"";

    private static string EscapeDesktopValue(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    /// <summary>
    /// 解析位于启动器可执行文件旁的图标路径（<c>Assets/app-icon.ico</c>）。
    /// 文件缺失时返回 null，桌面环境将回退为通用图标。
    /// </summary>
    private static string? ResolveLinuxIconPath(string launcherPath)
    {
        var candidate = Path.Combine(Path.GetDirectoryName(launcherPath) ?? "", "Assets", "app-icon.ico");
        return File.Exists(candidate) ? candidate : null;
    }

    private void WriteDesktopEntry(string entryPath, string displayName, string launcherPath, string? iconPath) =>
        File.WriteAllText(entryPath, BuildDesktopEntry(displayName, launcherPath, iconPath), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public bool TryOpenGameFolder(LauncherStatusSnapshot snapshot)
    {
        var gamePath = snapshot.LocalGame.GamePath;
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
        {
            return false;
        }

        return openDirectory(gamePath);
    }

    /// <summary>
    /// 优先从实际游戏客户端（如 <c>BlueArchive.exe</c>）提取快捷方式图标，因为解析出的启动入口
    /// 可能是无游戏图标的加载器。保持无状态静态方法，仅依赖档案中的客户端文件名。
    /// </summary>
    internal static string ResolveShortcutIconPath(
        LauncherStatusSnapshot snapshot,
        string executablePath,
        string gameExecutableFileName)
    {
        var gamePath = snapshot.LocalGame.GamePath;
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            return executablePath;
        }

        var gameExecutablePath = Path.Combine(gamePath, gameExecutableFileName);
        return File.Exists(gameExecutablePath) ? gameExecutablePath : executablePath;
    }

    /// <summary>
    /// 快捷方式文件名（不含扩展名），稳定且不随界面语言变化：取自游戏档案的安装目录名
    /// （<see cref="YostarGameProfile.GameFolderName"/>），使 Windows 的 <c>.lnk</c> 与 Linux 的
    /// <c>.desktop</c> 保持同名。旧版本使用本地化显示名，清理时另行覆盖。
    /// </summary>
    internal string ResolveStableShortcutFileName(string executablePath)
    {
        var profileName = SanitizeFileName(gameProfile.GameFolderName);
        return profileName.Length > 0
            ? profileName
            : Path.GetFileNameWithoutExtension(executablePath);
    }

    /// <summary>
    /// 创建后尽力清理同目录下旧版本按任一语言写下的入口，避免语言切换后出现两个桌面图标。
    /// 清理失败不阻断创建：旧入口仍会在卸载时按全部已知名字再清一次。
    /// </summary>
    private void TryDeleteLegacyShortcutPaths(string targetDirectory, string executablePath)
    {
        foreach (var legacyPath in EnumerateLegacyShortcutPaths(targetDirectory, executablePath))
        {
            try
            {
                File.Delete(legacyPath);
            }
            catch (Exception)
            {
                // 被占用或只读的旧入口不阻断新入口创建；卸载时还会再清一次。
            }
        }
    }

    internal static string SanitizeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (var character in name)
        {
            builder.Append(Array.IndexOf(invalidChars, character) >= 0 ? ' ' : character);
        }

        return builder.ToString().Trim();
    }
}
