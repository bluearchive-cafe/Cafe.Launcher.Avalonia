namespace Cafe.Launcher.Core.Constants;

/// <summary>
/// 本启动器读写路径中的<b>游戏无关</b>文件名：Yostar 官方协议固定的两个安装状态文件，
/// 以及本启动器自有数据根内的统一 <c>kebab-case</c> 文件名。
/// </summary>
/// <remarks>
/// 随游戏变化的目录名与可执行名不在这里，见 <see cref="Models.YostarGameProfile"/>。
/// </remarks>
public static class LauncherPaths
{
    public const string ManifestFileName = "manifest.json";
    public const string GameConfigFileName = "game-launcher-config.json";

    public const string LauncherSettingsFileName = "settings.json";

    /// <summary>
    /// 最近一次无法按原样读取的 <c>settings.json</c> 备份（格式损坏、根结构不符或字段类型不匹配）。
    /// 保存在正式文件同级目录中供排查使用；下次恢复时覆盖，启动器自身不会读取它。
    /// </summary>
    public const string LauncherSettingsBackupFileName = "settings.json.bak";

    public const string DownloadStateFileName = "download-state.json";
    public const string NoticeStateFileName = "shown-notices.json";

    /// <summary>赞助弹窗自动提示状态（冷却时间、累计次数与永久静默标记）。</summary>
    public const string SponsorPromptStateFileName = "sponsor-prompt-state.json";

    /// <summary>本地游玩时长记录及最近的安装、更新与修复结果。</summary>
    public const string ActivityFileName = "activity.json";

    /// <summary>用于导入和导出的便携启动器偏好设置文件名。</summary>
    public const string PortablePreferencesFileName = "cafe-launcher-preferences.json";

    /// <summary>
    /// 位于 <c>logs/</c> 目录下的统一 Serilog 日志文件名。轮转产生的历史文件基于此词干命名
    /// （如 <c>launcher_001.log</c> 等），因此修改此常量会同步影响轮转命名规则。
    /// </summary>
    public const string UnifiedLogFileName = "launcher.log";

    /// <summary>
    /// 最近一次游戏运行器的有界 stdout/stderr 输出捕获（每次启动时覆盖），属于诊断产物而非用户状态。
    /// </summary>
    public const string RunnerOutputFileName = "runner-output.log";

    /// <summary>独立自更新辅助程序写入的日志文件。</summary>
    public const string UpdateApplyLogFileName = "update-apply.log";

    /// <summary>最近一次兼容前缀环境预检报告（每次启动时覆盖）。</summary>
    public const string CompatibilityEnvironmentFileName = "compatibility-environment.json";

    /// <summary>最近一次启动所用兼容前缀的元数据（每次启动时覆盖）。</summary>
    public const string PrefixMetadataFileName = "prefix-metadata.json";
}
