using System.IO;

namespace Cafe.Launcher.Updater.Core;

/// <summary>已下载更新包的应用方式。</summary>
public enum UpdateApplyMode
{
    /// <summary>静默运行 Inno 安装程序，完成后重新启动启动器。</summary>
    Installer,

    /// <summary>将 zip 压缩包解压并替换便携版安装目录，完成后重新启动启动器。</summary>
    Portable,

    /// <summary>就地替换 Linux AppImage 文件，完成后重新启动启动器。</summary>
    AppImage
}

/// <summary>
/// 启动器私有更新协议的稳定进程退出码。
/// </summary>
public enum UpdaterExitCode
{
    Success = 0,
    UnexpectedFailure = 1,
    PackageIntegrityFailure = 2,
    InstallerStartFailure = 3,
    InstallerFailure = 4,
    LauncherStartFailure = 5,
    PackageExtractionFailure = 6,
    BackupMoveFailure = 7,
    InstallMoveFailure = 8,
    PreviousVersionRestored = 9,
    PackageLayoutInvalid = 10,
    ParentExitTimeout = 11,
    Usage = 64
}

/// <summary>
/// 便携版更新应用阶段的纯路径规划。暂存目录与备份目录必须与安装目录位于同一卷（互为同级目录），
/// 这样才能通过目录重命名/移动实现近似原子切换与可恢复回滚。
/// </summary>
public static class UpdateApplyPlan
{
    /// <summary>
    /// 当前产品标识生成的启动器可执行文件名。v1.1.0 及之前版本使用 <c>Cafe.Launcher.Avalonia.exe</c>，
    /// v1.1.1 起重命名为此名称并刻意沿用同一 Inno <c>AppId</c>，因此跨版本升级后的安装目录中可能同时存在两个文件。
    /// 此常量作为更新助手的回退启动名称，并与安装脚本的 <c>EXECUTABLE_NAME</c> 及宿主程序集名称保持一致。
    /// </summary>
    public const string LauncherExecutableName = "Cafe.Launcher.exe";

    /// <summary>切换前用于解压新版本压缩包的同级暂存目录路径。</summary>
    public static string StagingDirectory(string installDirectory, int parentProcessId) =>
        TrimTrailingSeparator(installDirectory) + $".update-{parentProcessId}";

    /// <summary>切换前用于暂存旧版本安装目录的同级备份目录路径。</summary>
    public static string BackupDirectory(string installDirectory, int parentProcessId) =>
        TrimTrailingSeparator(installDirectory) + $".backup-{parentProcessId}";

    /// <summary>更新完成后待启动可执行文件的绝对路径。</summary>
    public static string ExecutablePath(string installDirectory, string executableName) =>
        Path.Combine(installDirectory, executableName);

    /// <summary>
    /// 解析 <paramref name="directory"/> 中的启动器可执行文件名：优先返回启动助手时传入的名称，
    /// 若该文件不存在则回退到 <see cref="LauncherExecutableName"/>；两者皆不存在时返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 执行更新的助手总是来自当前已安装版本（启动器退出前从安装目录复制而出），因此其命令行参数中携带的
    /// 可执行文件名可能在新版本中已被重命名。回退到当前产品可执行文件名可平滑兼容跨版本重命名；
    /// 两者均不存在时返回 <c>null</c>，避免更新助手随意猜测未知目标。
    /// </remarks>
    public static string? ResolveLauncherExecutableName(string directory, string preferredExecutableName)
    {
        if (File.Exists(ExecutablePath(directory, preferredExecutableName)))
        {
            return preferredExecutableName;
        }

        return File.Exists(ExecutablePath(directory, LauncherExecutableName))
            ? LauncherExecutableName
            : null;
    }

    private static string TrimTrailingSeparator(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 ? path : trimmed;
    }
}
