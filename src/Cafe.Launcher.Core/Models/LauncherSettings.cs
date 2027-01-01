using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core;

namespace Cafe.Launcher.Core.Models;

public sealed class LauncherSettings : SettingsModel
{
    [JsonPropertyName("gamePath")]
    public string GamePath { get; set => SetProperty(ref field, value); } = "";

    [JsonPropertyName("launchCheckMode")]
    public string LaunchCheckMode { get; set => SetProperty(ref field, value); } = LaunchCheckModes.LocalManifest;

    /// <summary>
    /// 游戏启动时默认窗口化；Windows 还支持启动后将游戏最小化。
    /// 游戏锁定纵横比，最大化/全屏模式不可用。
    /// </summary>
    [JsonPropertyName("gameWindowMode")]
    public string GameWindowMode { get; set => SetProperty(ref field, value); } = GameWindowModes.Windowed;

    /// <summary>窗口化启动时游戏窗口尺寸的来源：自定义尺寸或跟随启动器客户区。</summary>
    [JsonPropertyName("gameWindowSizeMode")]
    public string GameWindowSizeMode { get; set => SetProperty(ref field, value); } = GameWindowSizeModes.Custom;

    /// <summary>窗口化启动使用的窗口宽度（像素），规范化为十进制整数字符串。</summary>
    [JsonPropertyName("gameWindowWidth")]
    public string GameWindowWidth { get; set => SetProperty(ref field, value); } = "1280";

    /// <summary>窗口化启动使用的窗口高度（像素），规范化为十进制整数字符串。</summary>
    [JsonPropertyName("gameWindowHeight")]
    public string GameWindowHeight { get; set => SetProperty(ref field, value); } = "720";

    [JsonPropertyName("proxyMode")]
    public string ProxyMode { get; set => SetProperty(ref field, value); } = ProxyModes.Auto;

    [JsonPropertyName("closeBehavior")]
    public string CloseBehavior { get; set => SetProperty(ref field, value); } = CloseBehaviors.Minimize;

    /// <summary>用户是否已确认过关闭窗口时的默认行为；为 false 时首次点击关闭按钮将弹出选择对话框。</summary>
    [JsonPropertyName("closeBehaviorConfirmed")]
    public bool CloseBehaviorConfirmed { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("language")]
    public string Language { get; set => SetProperty(ref field, value); } = LauncherLanguages.Auto;

    [JsonPropertyName("themeMode")]
    public string ThemeMode { get; set => SetProperty(ref field, value); } = ThemeModes.System;

    [JsonPropertyName("motionMode")]
    public string MotionMode { get; set => SetProperty(ref field, value); } = MotionModes.System;

    [JsonPropertyName("themeColorMode")]
    public string ThemeColorMode { get; set => SetProperty(ref field, value); } = ThemeColorModes.Default;

    [JsonPropertyName("themeColorExtractionAlgorithm")]
    public string ThemeColorExtractionAlgorithm { get; set => SetProperty(ref field, value); } = ThemeColorExtractionAlgorithms.CelebiScore;

    [JsonPropertyName("themeColorVariant")]
    public string ThemeColorVariant { get; set => SetProperty(ref field, value); } = ThemeColorVariants.TonalSpot;

    [JsonPropertyName("neutralColorStrategy")]
    public string NeutralColorStrategy { get; set => SetProperty(ref field, value); } = NeutralColorStrategies.BrandBlue;

    [JsonPropertyName("customThemeColor")]
    public string CustomThemeColor { get; set => SetProperty(ref field, value); } = LauncherConstants.DefaultThemeColor;

    [JsonPropertyName("themeColorPalette")]
    public List<string> ThemeColorPalette { get; set => SetProperty(ref field, value); } = [];

    [JsonPropertyName("selectedThemeColorPaletteIndex")]
    public int SelectedThemeColorPaletteIndex { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("downloadSpeedLimit")]
    public string DownloadSpeedLimit { get; set => SetProperty(ref field, value); } = DownloadSpeedLimits.Unlimited;

    [JsonPropertyName("enableHttp2")]
    public bool EnableHttp2 { get; set => SetProperty(ref field, value); } = true;

    /// <summary>
    /// 高级兼容开关：允许远程地址解析到本机或内网。hosts 型 GitHub 加速器（FastGithub、
    /// Watt Toolkit 等）把域名改写为回环地址并在本机提供服务，该解析结果正是其工作前提。
    /// 默认关闭；开启后只跳过「解析结果必须是公网」这一条，scheme、端口、userinfo、
    /// localhost 名字与字面地址的限制不变。
    /// </summary>
    [JsonPropertyName("allowBlockedNetworkAddresses")]
    public bool AllowBlockedNetworkAddresses { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("recordActivity")]
    public bool RecordActivity { get; set => SetProperty(ref field, value); } = true;

    [JsonPropertyName("enableStartupUpdateCheck")]
    public bool EnableStartupUpdateCheck { get; set => SetProperty(ref field, value); } = true;

    /// <summary>Whether maintenance notifications are scheduled even when the launcher is closed.</summary>
    [JsonPropertyName("maintenanceNotifications")]
    public bool MaintenanceNotifications { get; set => SetProperty(ref field, value); } = true;

    [JsonPropertyName("showRemoteContentCard")]
    public bool ShowRemoteContentCard { get; set => SetProperty(ref field, value); } = true;

    [JsonPropertyName("rememberWindowPositionAndSize")]
    public bool RememberWindowPositionAndSize { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("windowPositionX")]
    public int? WindowPositionX { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("windowPositionY")]
    public int? WindowPositionY { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("windowWidth")]
    public double? WindowWidth { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("windowHeight")]
    public double? WindowHeight { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("patchUrlGroup")]
    public string PatchUrlGroup { get; set => SetProperty(ref field, value); } = PatchUrlGroups.Official;

    [JsonPropertyName("customBackgroundPath")]
    public string CustomBackgroundPath { get; set => SetProperty(ref field, value); } = "";

    [JsonPropertyName("backgroundSource")]
    public string BackgroundSource { get; set => SetProperty(ref field, value); } = BackgroundSources.Bundled;

    [JsonPropertyName("backgroundFit")]
    public string BackgroundFit { get; set => SetProperty(ref field, value); } = BackgroundFits.UniformToFill;

    [JsonPropertyName("backgroundFillColor")]
    public string BackgroundFillColor { get; set => SetProperty(ref field, value); } = "#FF000000";

    [JsonPropertyName("backgroundVideoVolume")]
    public int BackgroundVideoVolume { get; set => SetProperty(ref field, value); }

    /// <summary>静音视频背景播放，同时保留已配置的音量值。</summary>
    [JsonPropertyName("backgroundVideoMuted")]
    public bool BackgroundVideoMuted { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("resourcePanelUid")]
    public string ResourcePanelUid { get; set => SetProperty(ref field, value); } = "";

    [JsonPropertyName("updateChannel")]
    public string UpdateChannel { get; set => SetProperty(ref field, value); } = UpdateChannels.Stable;

    [JsonPropertyName("logLevel")]
    public string LogLevel { get; set => SetProperty(ref field, value); } =
#if DEBUG
        LogLevels.Verbose;
#else
        LogLevels.Information;
#endif

    [JsonPropertyName("resourcePanelUidSource")]
    public string ResourcePanelUidSource { get; set => SetProperty(ref field, value); } = ResourcePanelUidSources.Auto;

    [JsonPropertyName("gameRuntime")]
    public GameRuntimeSettings GameRuntime { get; set => SetProperty(ref field, value); } = new();

    [JsonPropertyName("afterLaunchBehavior")]
    public string AfterLaunchBehavior { get; set => SetProperty(ref field, value); } = AfterLaunchBehaviors.Minimize;

    [JsonPropertyName("statusDetailMode")]
    public string StatusDetailMode { get; set => SetProperty(ref field, value); } = StatusDetailModes.Compact;

    /// <summary>用户在设置向导中同意的协议版本；空值表示尚未同意。</summary>
    [JsonPropertyName("acceptedAgreementVersion")]
    public string AcceptedAgreementVersion { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 深拷贝当前设置对象。
    /// 由 <c>LauncherSettingsService.NormalizeSettings</c> 与 <c>SettingsEditor</c> 共用。
    /// </summary>
    public LauncherSettings DeepClone()
    {
        return new LauncherSettings(this);
    }

    /// <summary>
    /// 用于深拷贝的复制构造函数。复制所有设置属性，并对 <see cref="ThemeColorPalette"/> 做浅拷贝
    /// （元素为不可变字符串）。
    /// 注意：向此类新增设置属性时，必须同步在此构造函数中补充赋值，否则新属性会在深拷贝时静默丢失；
    /// 同时必须将其加入 <see cref="ComparedProperties"/>，否则状态比较会忽略该字段，导致设置页保存按钮
    /// 无法感知变更。<c>LauncherSettingsTests</c> 会守护这两处列表。
    /// </summary>
    public LauncherSettings(LauncherSettings other)
    {
        GamePath = other.GamePath;
        LaunchCheckMode = other.LaunchCheckMode;
        GameWindowMode = other.GameWindowMode;
        GameWindowSizeMode = other.GameWindowSizeMode;
        GameWindowWidth = other.GameWindowWidth;
        GameWindowHeight = other.GameWindowHeight;
        ProxyMode = other.ProxyMode;
        CloseBehavior = other.CloseBehavior;
        CloseBehaviorConfirmed = other.CloseBehaviorConfirmed;
        AfterLaunchBehavior = other.AfterLaunchBehavior;
        Language = other.Language;
        ThemeMode = other.ThemeMode;
        MotionMode = other.MotionMode;
        ThemeColorMode = other.ThemeColorMode;
        ThemeColorExtractionAlgorithm = other.ThemeColorExtractionAlgorithm;
        ThemeColorVariant = other.ThemeColorVariant;
        NeutralColorStrategy = other.NeutralColorStrategy;
        CustomThemeColor = other.CustomThemeColor;
        // 手动编辑或损坏的配置文件可能包含 "themeColorPalette": null；
        // NormalizeSettings 会在自身 ?? [] 兜底之前执行深拷贝，因此复制构造函数必须容忍 null。
        ThemeColorPalette = other.ThemeColorPalette is null ? [] : [.. other.ThemeColorPalette];
        SelectedThemeColorPaletteIndex = other.SelectedThemeColorPaletteIndex;
        DownloadSpeedLimit = other.DownloadSpeedLimit;
        EnableHttp2 = other.EnableHttp2;
        AllowBlockedNetworkAddresses = other.AllowBlockedNetworkAddresses;
        RecordActivity = other.RecordActivity;
        EnableStartupUpdateCheck = other.EnableStartupUpdateCheck;
        MaintenanceNotifications = other.MaintenanceNotifications;
        ShowRemoteContentCard = other.ShowRemoteContentCard;
        RememberWindowPositionAndSize = other.RememberWindowPositionAndSize;
        WindowPositionX = other.WindowPositionX;
        WindowPositionY = other.WindowPositionY;
        WindowWidth = other.WindowWidth;
        WindowHeight = other.WindowHeight;
        PatchUrlGroup = other.PatchUrlGroup;
        CustomBackgroundPath = other.CustomBackgroundPath;
        BackgroundSource = other.BackgroundSource;
        BackgroundFit = other.BackgroundFit;
        BackgroundFillColor = other.BackgroundFillColor;
        BackgroundVideoVolume = other.BackgroundVideoVolume;
        BackgroundVideoMuted = other.BackgroundVideoMuted;
        ResourcePanelUid = other.ResourcePanelUid;
        ResourcePanelUidSource = other.ResourcePanelUidSource;
        StatusDetailMode = other.StatusDetailMode;
        AcceptedAgreementVersion = other.AcceptedAgreementVersion;
        UpdateChannel = other.UpdateChannel;
        LogLevel = other.LogLevel;
        // 手动编辑或损坏的配置文件可能包含 "gameRuntime": null；
        // NormalizeSettings 会在自身 ??= 兜底之前执行深拷贝，因此复制构造函数必须容忍 null。
        GameRuntime = other.GameRuntime?.DeepClone() ?? new GameRuntimeSettings();
    }

    /// <summary>
    /// 参与 <see cref="HasSameSettingsState"/> 比较的属性清单，以「属性名 + 读取器」形式声明。
    /// 显式列举而非运行时反射，使受比较字段易于检索且生产代码不依赖运行时反射；
    /// <c>LauncherSettingsTests</c> 会读取名称并驱动读取器，若新增可写属性却遗漏登记，
    /// 测试会直接失败，避免静默脱离状态一致性判断。
    /// </summary>
    private static readonly (string Name, Func<LauncherSettings, object?> Read)[] ComparedProperties =
    [
        (nameof(GamePath), settings => settings.GamePath),
        (nameof(LaunchCheckMode), settings => settings.LaunchCheckMode),
        (nameof(GameWindowMode), settings => settings.GameWindowMode),
        (nameof(GameWindowSizeMode), settings => settings.GameWindowSizeMode),
        (nameof(GameWindowWidth), settings => settings.GameWindowWidth),
        (nameof(GameWindowHeight), settings => settings.GameWindowHeight),
        (nameof(ProxyMode), settings => settings.ProxyMode),
        (nameof(CloseBehavior), settings => settings.CloseBehavior),
        (nameof(CloseBehaviorConfirmed), settings => settings.CloseBehaviorConfirmed),
        (nameof(AfterLaunchBehavior), settings => settings.AfterLaunchBehavior),
        (nameof(Language), settings => settings.Language),
        (nameof(ThemeMode), settings => settings.ThemeMode),
        (nameof(MotionMode), settings => settings.MotionMode),
        (nameof(ThemeColorMode), settings => settings.ThemeColorMode),
        (nameof(ThemeColorExtractionAlgorithm), settings => settings.ThemeColorExtractionAlgorithm),
        (nameof(ThemeColorVariant), settings => settings.ThemeColorVariant),
        (nameof(NeutralColorStrategy), settings => settings.NeutralColorStrategy),
        (nameof(CustomThemeColor), settings => settings.CustomThemeColor),
        (nameof(ThemeColorPalette), settings => settings.ThemeColorPalette),
        (nameof(SelectedThemeColorPaletteIndex), settings => settings.SelectedThemeColorPaletteIndex),
        (nameof(DownloadSpeedLimit), settings => settings.DownloadSpeedLimit),
        (nameof(EnableHttp2), settings => settings.EnableHttp2),
        (nameof(AllowBlockedNetworkAddresses), settings => settings.AllowBlockedNetworkAddresses),
        (nameof(RecordActivity), settings => settings.RecordActivity),
        (nameof(EnableStartupUpdateCheck), settings => settings.EnableStartupUpdateCheck),
        (nameof(MaintenanceNotifications), settings => settings.MaintenanceNotifications),
        (nameof(ShowRemoteContentCard), settings => settings.ShowRemoteContentCard),
        (nameof(RememberWindowPositionAndSize), settings => settings.RememberWindowPositionAndSize),
        (nameof(WindowPositionX), settings => settings.WindowPositionX),
        (nameof(WindowPositionY), settings => settings.WindowPositionY),
        (nameof(WindowWidth), settings => settings.WindowWidth),
        (nameof(WindowHeight), settings => settings.WindowHeight),
        (nameof(PatchUrlGroup), settings => settings.PatchUrlGroup),
        (nameof(CustomBackgroundPath), settings => settings.CustomBackgroundPath),
        (nameof(BackgroundSource), settings => settings.BackgroundSource),
        (nameof(BackgroundFit), settings => settings.BackgroundFit),
        (nameof(BackgroundFillColor), settings => settings.BackgroundFillColor),
        (nameof(BackgroundVideoVolume), settings => settings.BackgroundVideoVolume),
        (nameof(BackgroundVideoMuted), settings => settings.BackgroundVideoMuted),
        (nameof(ResourcePanelUid), settings => settings.ResourcePanelUid),
        (nameof(ResourcePanelUidSource), settings => settings.ResourcePanelUidSource),
        (nameof(StatusDetailMode), settings => settings.StatusDetailMode),
        (nameof(AcceptedAgreementVersion), settings => settings.AcceptedAgreementVersion),
        (nameof(UpdateChannel), settings => settings.UpdateChannel),
        (nameof(LogLevel), settings => settings.LogLevel),
        (nameof(GameRuntime), settings => settings.GameRuntime)
    ];

    /// <summary>
    /// 判断 <paramref name="other"/> 是否与当前实例具有相同的设置状态——设置页的脏标记与保存按钮
    /// 状态均由此派生，并与 <see cref="DeepClone"/> 互为对偶（深拷贝后比较结果必须为相同）。
    /// 每个字段都经由 <see cref="ValuesEqual"/> 比较，以处理两类自身不具备值相等性的字段：
    /// <see cref="ThemeColorPalette"/> 按元素逐项有序比较（顺序由取色器决定，去重或重排都会改变索引），
    /// <see cref="GameRuntime"/> 则递归调用其自身的状态比较方法。
    /// </summary>
    public bool HasSameSettingsState(LauncherSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        foreach (var (_, read) in ComparedProperties)
        {
            if (!ValuesEqual(read(this), read(other)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 比较两个设置字段值：由 <see cref="HasSameSettingsState"/> 与 <c>LauncherSettingsTests</c>
    /// 守卫测试共用的单值比较定义。
    /// 字符串使用 <see cref="StringComparison.Ordinal"/> 比较（刻意不区分区域文化，因存储的是
    /// 代码值而非展示文本）。装箱值通过 <c>Equals</c> 比较，因其具备自反性而 <c>==</c> 不具备
    /// （例如两个 <c>NaN</c> 窗口尺寸用 <c>==</c> 比较会不等，导致编辑器永久处于脏状态；虽然展示层
    /// 捕获窗口几何时会以 <c>double.IsFinite</c> 过滤，加载时 <c>LauncherSettingsService.NormalizeSettings</c>
    /// 也会将非有限值置空，但状态一致性本身不依赖这些前置过滤）。
    /// 未特殊处理的类型回退到 <see cref="object.Equals(object?)"/> 且不抛异常。
    /// </summary>
    internal static bool ValuesEqual(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (left is GameRuntimeSettings leftRuntime && right is GameRuntimeSettings rightRuntime)
        {
            return leftRuntime.HasSameSettingsState(rightRuntime);
        }

        // 字符串实现了 IEnumerable<char>，必须在序列分支之前单独处理。
        if (left is string leftText && right is string rightText)
        {
            return string.Equals(leftText, rightText, StringComparison.Ordinal);
        }

        if (left is IEnumerable leftItems && right is IEnumerable rightItems)
        {
            return SequencesEqual(leftItems, rightItems);
        }

        return left.Equals(right);
    }

    private static bool SequencesEqual(IEnumerable left, IEnumerable right)
    {
        var leftItems = left.GetEnumerator();
        var rightItems = right.GetEnumerator();

        try
        {
            while (true)
            {
                var hasLeft = leftItems.MoveNext();
                var hasRight = rightItems.MoveNext();

                if (hasLeft != hasRight)
                {
                    return false;
                }

                if (!hasLeft)
                {
                    return true;
                }

                if (!ValuesEqual(leftItems.Current, rightItems.Current))
                {
                    return false;
                }
            }
        }
        finally
        {
            (leftItems as IDisposable)?.Dispose();
            (rightItems as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// 默认构造函数，创建包含默认字段值的设置实例。
    /// </summary>
    public LauncherSettings() { }

    /// <summary>
    /// 创建默认设置；预发布构建默认使用 Beta 更新通道。
    /// 由 <see cref="Services.LauncherSettingsService"/> 与 <c>SettingsEditor</c> 共用。
    /// 当系统 UI 语言为中文时，默认选用 Cafe 补丁源，使中文玩家无需手动切换即可获取汉化资源。
    /// </summary>
    /// <param name="buildIdentity">
    /// 由宿主传入的构建身份。是否默认采用预发布通道取决于组合根注入的
    /// <see cref="LauncherBuildIdentity.IsPrerelease"/>，而非反射入口程序集。
    /// 不关心更新通道的调用方（如动效偏好）可省略此参数，此时默认采用稳定通道。
    /// </param>
    public static LauncherSettings CreateDefaults(LauncherBuildIdentity? buildIdentity = null)
    {
        var settings = new LauncherSettings();

        if (buildIdentity?.IsPrerelease == true)
        {
            settings.UpdateChannel = UpdateChannels.Beta;
        }

        // 中文用户是 Cafe 汉化资源的主要受众，默认设为 Cafe 源以便开箱即用。
        if (IsChineseUICulture())
        {
            settings.PatchUrlGroup = PatchUrlGroups.Cafe;
        }

        return settings;
    }

    private static bool IsChineseUICulture()
    {
        var culture = System.Globalization.CultureInfo.CurrentUICulture.Name;
        return culture is "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG"
            or "zh-Hans" or "zh-Hant";
    }
}
