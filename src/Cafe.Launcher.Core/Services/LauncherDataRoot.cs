using System;
using System.IO;
using System.Text;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 启动器私有数据的根，以及根内知名路径的唯一出处。
/// </summary>
/// <remarks>
/// <para>
/// 进程根只在少数几处解析——组合根一次，以及 pre-DI 路径（崩溃日志器、崩溃窗口、首启探测、
/// 单实例信号）各一次——其余模块一律接收本类型，测试因此只在一个接缝上换根。允许解析进程根的文件由
/// <c>TestUserDataIsolationTests.ProcessRootResolution_IsConfinedToDeclaredPreDiSites</c> 钉住。
/// </para>
/// <para>
/// 全平台统一使用单一私有数据根与小写连字符目录名 <c>cafe-launcher</c>：
/// Windows 为 <c>%LOCALAPPDATA%\cafe-launcher</c>，
/// Linux 为 <c>$XDG_DATA_HOME/cafe-launcher</c>（未设置时 <c>~/.local/share/cafe-launcher</c>）。
/// 根内按职责分层：<c>settings.json</c>（全局设置）、<c>games/&lt;gameId&gt;/</c>（游戏专属设置与状态）、
/// <c>logs/</c>、<c>diagnostics/</c>、<c>cache/</c>、<c>compatibility/</c>（Linux 受管兼容前缀）。
/// </para>
/// </remarks>
public sealed class LauncherDataRoot
{
    /// <summary>
    /// 测试用覆盖：置位后所有走 <see cref="ForCurrentProcess"/> 的路径都落在这个目录。
    /// 层级必须保持浅短——Unix 上单实例套接字路径由它派生（见 <c>TestUserDataIsolationTests</c>）。
    /// </summary>
    internal const string TestOverrideEnvironmentVariable = "CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY";

    /// <summary>系统临时目录下统一收拢启动器临时产物的目录名（<c>%TEMP%/cafe-launcher/</c>）。</summary>
    public const string TempFolderName = "cafe-launcher";

    /// <summary>按游戏隔离配置与运行态的父目录名。</summary>
    public const string GamesFolderName = "games";

    /// <summary>所有日志文件的目录名。</summary>
    public const string LogsFolderName = "logs";

    /// <summary>诊断产物（崩溃快照、导出包、兼容层报告）的父目录名。</summary>
    public const string DiagnosticsFolderName = "diagnostics";

    /// <summary>崩溃快照目录名（位于 <c>diagnostics/</c> 下）。</summary>
    public const string CrashReportsFolderName = "crash-reports";

    /// <summary>诊断导出 ZIP 的默认目录名（位于 <c>diagnostics/</c> 下）。</summary>
    public const string LogExportsFolderName = LauncherConstants.LogExportFolderName;

    /// <summary>可整体删除并按需重建的缓存父目录名。</summary>
    public const string CacheFolderName = "cache";

    /// <summary>远程图片缓存目录名（位于 <c>cache/</c> 下）。</summary>
    public const string ImageCacheFolderName = "images";

    /// <summary>启动器自更新下载暂存目录名（位于 <c>cache/</c> 下）。</summary>
    public const string UpdateFolderName = "updates";

    /// <summary>受管兼容环境目录名（保留在 <see cref="Root"/> 下，与既有 Linux 前缀路径一致）。</summary>
    public const string CompatibilityFolderName = "compatibility";

    /// <summary>
    /// 单一根构造：所有知名路径都从这个根派生。游戏专属路径（<c>games/&lt;gameId&gt;/</c>）由
    /// 组合根显式注入的 <paramref name="gameId"/> 决定，不在本类型内静态回退具体游戏。
    /// 仅访问全局或日志/崩溃目录的 pre-DI 路径可省略 <paramref name="gameId"/>。
    /// </summary>
    public LauncherDataRoot(string root, string? gameId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
        GameId = string.IsNullOrWhiteSpace(gameId) ? null : gameId.Trim();
    }

    /// <summary>数据根：全局设置、游戏数据、日志、诊断、缓存与受管兼容环境都放在这里。</summary>
    public string Root { get; }

    /// <summary>当前激活游戏的目录标识（如 <c>blue-archive-jp</c>）；未绑定游戏时为 <see langword="null"/>。</summary>
    public string? GameId { get; }

    /// <summary>返回以同一根目录绑定到指定 <paramref name="gameId"/> 的数据根实例。</summary>
    public LauncherDataRoot ForGame(string gameId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        var trimmed = gameId.Trim();
        return string.Equals(GameId, trimmed, StringComparison.Ordinal)
            ? this
            : new LauncherDataRoot(Root, trimmed);
    }

    private string RequireGameId() =>
        GameId ?? throw new InvalidOperationException(
            "LauncherDataRoot was created without a gameId; game-scoped paths require a gameId from the composition root.");

    /// <summary><c>settings.json</c>：启动器全局设置的唯一持久化落点。</summary>
    public string SettingsPath => Path.Combine(Root, LauncherPaths.LauncherSettingsFileName);

    /// <summary><c>settings.json.bak</c>：最近一次无法按原样读取的全局设置副本，仅供诊断。</summary>
    public string SettingsBackupPath => Path.Combine(Root, LauncherPaths.LauncherSettingsBackupFileName);

    /// <summary><c>sponsor-prompt-state.json</c>：赞助弹窗自动提示的本地状态（不随设置重置）。</summary>
    public string SponsorPromptStatePath => Path.Combine(Root, LauncherPaths.SponsorPromptStateFileName);

    /// <summary><c>games/</c>：所有游戏专属目录的父目录。</summary>
    public string GamesDirectory => Path.Combine(Root, GamesFolderName);

    /// <summary><c>games/&lt;gameId&gt;/</c>：当前游戏的专属配置与运行态目录。</summary>
    public string GameDataDirectory => Path.Combine(GamesDirectory, RequireGameId());

    /// <summary><c>games/&lt;gameId&gt;/settings.json</c>：当前游戏的专属设置文件。</summary>
    public string GameSettingsPath => Path.Combine(GameDataDirectory, LauncherPaths.LauncherSettingsFileName);

    /// <summary><c>games/&lt;gameId&gt;/settings.json.bak</c>：最近一次损坏的游戏设置副本，仅供诊断。</summary>
    public string GameSettingsBackupPath => Path.Combine(GameDataDirectory, LauncherPaths.LauncherSettingsBackupFileName);

    /// <summary><c>games/&lt;gameId&gt;/activity.json</c>：当前游戏的累计游玩时长与近期任务摘要。</summary>
    public string ActivityPath => Path.Combine(GameDataDirectory, LauncherPaths.ActivityFileName);

    /// <summary><c>games/&lt;gameId&gt;/download-state.json</c>：当前游戏可续传下载的检查点。</summary>
    public string DownloadStatePath => Path.Combine(GameDataDirectory, LauncherPaths.DownloadStateFileName);

    /// <summary>正式检查点暂时无法删除时，禁止自动续传的标记。</summary>
    internal string DownloadDiscardMarkerPath => DownloadStatePath + ".discard";

    /// <summary><c>games/&lt;gameId&gt;/shown-notices.json</c>：当前游戏已读公告的指纹集合。</summary>
    public string NoticeStatePath => Path.Combine(GameDataDirectory, LauncherPaths.NoticeStateFileName);

    /// <summary><c>logs/</c>：统一日志目录（<c>launcher.log</c> 及其轮转文件、运行器与更新日志）。</summary>
    public string LogDirectory => Path.Combine(Root, LogsFolderName);

    /// <summary><c>logs/runner-output.log</c>：最近一次运行器 stdout/stderr 的有上限捕获（每次启动覆盖）。</summary>
    public string RunnerOutputPath => Path.Combine(LogDirectory, LauncherPaths.RunnerOutputFileName);

    /// <summary><c>logs/update-apply.log</c>：最近一次自更新助手的应用日志。</summary>
    public string UpdateApplyLogPath => Path.Combine(LogDirectory, LauncherPaths.UpdateApplyLogFileName);

    /// <summary><c>diagnostics/</c>：诊断产物父目录。</summary>
    public string DiagnosticsDirectory => Path.Combine(Root, DiagnosticsFolderName);

    /// <summary><c>diagnostics/crash-reports/</c>：崩溃快照的默认目录。</summary>
    public string CrashReportsDirectory => Path.Combine(DiagnosticsDirectory, CrashReportsFolderName);

    /// <summary><c>diagnostics/log-exports/</c>：日志导出的默认目录。</summary>
    public string LogExportDirectory => Path.Combine(DiagnosticsDirectory, LogExportsFolderName);

    /// <summary><c>diagnostics/compatibility-environment.json</c>：最近一次兼容前缀环境预检报告（每次启动覆盖）。</summary>
    public string CompatibilityEnvironmentPath => Path.Combine(DiagnosticsDirectory, LauncherPaths.CompatibilityEnvironmentFileName);

    /// <summary><c>diagnostics/prefix-metadata.json</c>：最近一次启动所用兼容前缀的元数据（每次启动覆盖）。</summary>
    public string PrefixMetadataPath => Path.Combine(DiagnosticsDirectory, LauncherPaths.PrefixMetadataFileName);

    /// <summary><c>cache/</c>：可整体删除并按需重建的缓存根目录。</summary>
    public string CacheDirectory => Path.Combine(Root, CacheFolderName);

    /// <summary><c>cache/images/</c>：远程图片缓存目录（可整体删除，缺失时按需重建）。</summary>
    public string ImageCacheDirectory => Path.Combine(CacheDirectory, ImageCacheFolderName);

    /// <summary><c>cache/updates/</c>：启动器自更新的下载暂存目录。</summary>
    public string UpdateDirectory => Path.Combine(CacheDirectory, UpdateFolderName);

    /// <summary>
    /// 在应用数据主目录下拼出数据根：测试覆盖优先，否则使用给定的目录名。
    /// </summary>
    internal static string ResolveProcessRoot(
        string? testOverride,
        string dataHome,
        string directoryName)
    {
        if (!string.IsNullOrWhiteSpace(testOverride))
        {
            return Path.GetFullPath(testOverride);
        }

        return Path.Combine(dataHome, directoryName);
    }

    /// <summary>
    /// 解析数据根。测试覆盖优先；所有平台均统一使用产品名的小写连字符目录名（<c>cafe-launcher</c>）。
    /// </summary>
    internal static LauncherDataRoot ResolveLayout(
        string productName,
        string? testOverride,
        string dataHome,
        string? gameId = null)
    {
        var directoryName = ToDirectoryName(productName);
        return new LauncherDataRoot(ResolveProcessRoot(testOverride, dataHome, directoryName), gameId);
    }

    /// <summary>
    /// 统一目录名：小写、空白折叠成单个连字符。<c>Cafe Launcher</c> → <c>cafe-launcher</c>。
    /// 全平台共用同一目录拼写，消除 Windows 空格与跨平台分叉。
    /// </summary>
    internal static string ToDirectoryName(string productName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        var builder = new StringBuilder(productName.Length);
        var separatorPending = false;
        foreach (var character in productName.Trim())
        {
            if (char.IsWhiteSpace(character))
            {
                separatorPending = builder.Length > 0;
                continue;
            }

            if (separatorPending)
            {
                builder.Append('-');
                separatorPending = false;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    /// <summary>
    /// XDG 基目录：绝对路径才被采用；空值、相对路径按规范回退到 <paramref name="fallbackRelativePath"/>。
    /// </summary>
    internal static string ResolveXdgDirectory(
        string? configuredDirectory,
        string homeDirectory,
        string fallbackRelativePath)
    {
        if (!string.IsNullOrWhiteSpace(configuredDirectory) && Path.IsPathRooted(configuredDirectory))
        {
            return Path.GetFullPath(configuredDirectory);
        }

        var home = string.IsNullOrWhiteSpace(homeDirectory)
            ? Path.GetTempPath()
            : homeDirectory;
        return Path.Combine(home, fallbackRelativePath);
    }

    /// <summary>
    /// 当前进程的数据根。只有组合根与受保护的 pre-DI 路径可以调用；
    /// 其余模块接收注入的实例。
    /// </summary>
    public static LauncherDataRoot ForCurrentProcess(string productName, string? gameId = null)
    {
        var testOverride = Environment.GetEnvironmentVariable(TestOverrideEnvironmentVariable);
        var isUnix = OperatingSystem.IsLinux();
        var homeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataHome = isUnix
            ? ResolveXdgDirectory(Environment.GetEnvironmentVariable("XDG_DATA_HOME"), homeDirectory, ".local/share")
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        return ResolveLayout(productName, testOverride, dataHome, gameId);
    }
}
