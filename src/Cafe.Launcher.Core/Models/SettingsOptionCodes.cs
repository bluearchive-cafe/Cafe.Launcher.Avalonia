namespace Cafe.Launcher.Core.Models;

/// <summary>游戏启动后的启动器窗口行为代码。</summary>
public static class AfterLaunchBehaviors
{
    public const string KeepOpen = "keepOpen";
    public const string Minimize = "minimize";
    public const string Exit = "exit";
}

/// <summary>背景图填充裁剪模式代码。</summary>
public static class BackgroundFits
{
    public const string Fill = "fill";
    public const string Uniform = "uniform";
    public const string UniformToFill = "uniformToFill";
}

/// <summary>启动器背景来源代码。</summary>
public static class BackgroundSources
{
    public const string Bundled = "bundled";
    public const string Remote = "remote";
    public const string Custom = "custom";
}

/// <summary>主窗口关闭按钮行为代码。</summary>
public static class CloseBehaviors
{
    public const string Minimize = "minimize";
    public const string Exit = "exit";
}

/// <summary>下载限速档位代码及其字节/秒换算。</summary>
public static class DownloadSpeedLimits
{
    public const string Unlimited = "unlimited";
    public const string Speed1MBs = "1MB/s";
    public const string Speed5MBs = "5MB/s";
    public const string Speed10MBs = "10MB/s";
    public const string Speed25MBs = "25MB/s";
    public const string Speed50MBs = "50MB/s";

    public static int ToBytesPerSecond(string limit) => limit switch
    {
        Speed1MBs => 1024 * 1024,
        Speed5MBs => 5 * 1024 * 1024,
        Speed10MBs => 10 * 1024 * 1024,
        Speed25MBs => 25 * 1024 * 1024,
        Speed50MBs => 50 * 1024 * 1024,
        _ => 0
    };
}

/// <summary>游戏运行器选择代码。</summary>
public static class GameRuntimeRunners
{
    public const string Auto = "auto";
    public const string Native = "native";
    public const string Umu = "umu";
    public const string Wine = "wine";
}

/// <summary>游戏窗口启动模式代码。</summary>
public static class GameWindowModes
{
    public const string Default = "default";
    public const string Fullscreen = "fullscreen";
    public const string Maximized = "maximized";
    public const string Windowed = "windowed";
    public const string Minimized = "minimized";
}

/// <summary>窗口化启动时窗口宽高的来源代码。</summary>
public static class GameWindowSizeModes
{
    public const string Custom = "custom";
    public const string FollowLauncher = "followLauncher";
}

/// <summary>游戏启动前文件校验模式代码。</summary>
public static class LaunchCheckModes
{
    public const string LocalManifest = "localManifest";
    public const string RemoteManifest = "remoteManifest";
    public const string None = "none";
}

/// <summary>启动器界面语言代码。</summary>
public static class LauncherLanguages
{
    public const string Auto = "auto";
    public const string English = "en";
    public const string SimplifiedChinese = "zh-Hans";
    public const string TraditionalChinese = "zh-Hant";
    public const string Japanese = "ja";
}

/// <summary>诊断日志输出级别代码。</summary>
public static class LogLevels
{
    public const string Verbose = "verbose";
    public const string Debug = "debug";
    public const string Information = "information";
    public const string Warning = "warning";
    public const string Error = "error";
    public const string Fatal = "fatal";
}

/// <summary>界面动效偏好模式代码。</summary>
public static class MotionModes
{
    public const string System = "system";
    public const string Full = "full";
    public const string Reduced = "reduced";
}

/// <summary>主题中性色派生策略代码。</summary>
public static class NeutralColorStrategies
{
    public const string BrandBlue = "brandBlue";
    public const string SeedFollowing = "seedFollowing";
}

/// <summary>下载补丁源分组代码。</summary>
public static class PatchUrlGroups
{
    public const string Official = "official";
    public const string Cafe = "cafe";
}

internal sealed class PatchUrlGroupDefinition
{
    public string Code { get; set; } = PatchUrlGroups.Official;
    public string PackageHostFrom { get; set; } = "";
    public string PackageHostTo { get; set; } = "";
}

/// <summary>网络代理模式代码。</summary>
public static class ProxyModes
{
    public const string Direct = "direct";
    public const string Auto = "auto";
    public const string System = "system";
}

/// <summary>资源面板 UID 来源代码。</summary>
public static class ResourcePanelUidSources
{
    public const string Auto = "auto";
    public const string Custom = "custom";
}

/// <summary>状态详情展示模式代码。</summary>
public static class StatusDetailModes
{
    public const string Hidden = "hidden";
    public const string Compact = "compact";
}

/// <summary>壁纸主题色提取算法代码。</summary>
public static class ThemeColorExtractionAlgorithms
{
    public const string Octree = "octree";
    public const string CelebiScore = "celebiScore";
    public const string Wu = "wu";
    public const string Wsmeans = "wsmeans";
}

/// <summary>主题色来源模式代码。</summary>
public static class ThemeColorModes
{
    public const string Default = "default";
    public const string System = "system";
    public const string Wallpaper = "wallpaper";
    public const string Custom = "custom";
}

/// <summary>Material 主题色板变体代码。</summary>
public static class ThemeColorVariants
{
    public const string TonalSpot = "tonalSpot";
    public const string Vibrant = "vibrant";
    public const string Expressive = "expressive";
    public const string Fidelity = "fidelity";
    public const string Content = "content";
    public const string Monochrome = "monochrome";
    public const string Neutral = "neutral";
    public const string Rainbow = "rainbow";
}

/// <summary>明暗主题模式代码。</summary>
public static class ThemeModes
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";
}

/// <summary>启动器自更新发布渠道代码。</summary>
public static class UpdateChannels
{
    public const string Stable = "stable";
    public const string Beta = "beta";
}
