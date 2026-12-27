using System;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Models;

/// <summary>单次安装、更新或修复任务的结果摘要条目。</summary>
internal sealed record ActivityEntry(DateTime At, bool Repair, bool Success, bool Stopped);

/// <summary>持久化在 <c>activity.json</c> 中的本地游玩时长与近期任务摘要。</summary>
internal sealed record ActivityData
{
    /// <summary>累计游玩秒数。</summary>
    public long Seconds { get; init; }
    /// <summary>累计启动次数。</summary>
    public int Sessions { get; init; }
    /// <summary>近 30 天内带时间戳的游玩区间；读取旧版文件时默认空数组。</summary>
    // Source-generated readers may pass null when opening pre-chart activity.json files.
    public PlayInterval[] Intervals { get; init => field = value ?? []; } = [];
    /// <summary>最近 10 条安装、更新或修复任务的结果记录。</summary>
    public ActivityEntry[] Recent { get; init; } = [];
}

/// <summary>Only portable preferences travel between machines. Never include paths, identities or consent.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PortablePreferences(int Version, string Language, string Theme, string Motion,
    string Proxy, string Limit, string AfterLaunch, string Close, string Fit, int Volume,
    bool Muted, bool Http2, bool ShowContent, bool CheckUpdates)
{
    /// <summary>从已保存设置快照提取可跨机器迁移的偏好子集。</summary>
    public static PortablePreferences From(LauncherSettings s) => new(1, s.Language, s.ThemeMode,
        s.MotionMode, s.ProxyMode, s.DownloadSpeedLimit, s.AfterLaunchBehavior, s.CloseBehavior,
        s.BackgroundFit, s.BackgroundVideoVolume, s.BackgroundVideoMuted, s.EnableHttp2,
        s.ShowRemoteContentCard, s.EnableStartupUpdateCheck);

    /// <summary>校验所有字段合法后将便携偏好写入草稿设置；任一字段非法时不修改目标并返回 <c>false</c>。</summary>
    public bool TryApply(LauncherSettings target)
    {
        if (Version != 1 || Volume is < 0 or > 100
            || Language is not (LauncherLanguages.Auto or LauncherLanguages.English or LauncherLanguages.SimplifiedChinese or LauncherLanguages.TraditionalChinese or LauncherLanguages.Japanese)
            || Theme is not (ThemeModes.System or ThemeModes.Dark or ThemeModes.Light)
            || Motion is not (MotionModes.System or MotionModes.Full or MotionModes.Reduced)
            || Proxy is not (ProxyModes.Auto or ProxyModes.System or ProxyModes.Direct)
            || AfterLaunch is not (AfterLaunchBehaviors.Minimize or AfterLaunchBehaviors.KeepOpen or AfterLaunchBehaviors.Exit)
            || Close is not (CloseBehaviors.Exit or CloseBehaviors.Minimize)
            || Fit is not (BackgroundFits.Uniform or BackgroundFits.UniformToFill or BackgroundFits.Fill)
            || !ValidLimit(Limit)) return false;

        target.Language = Language;
        target.ThemeMode = Theme;
        target.MotionMode = Motion;
        target.ProxyMode = Proxy;
        target.DownloadSpeedLimit = Limit;
        target.AfterLaunchBehavior = AfterLaunch;
        target.CloseBehavior = Close;
        target.BackgroundFit = Fit;
        target.BackgroundVideoVolume = Volume;
        target.BackgroundVideoMuted = Muted;
        target.EnableHttp2 = Http2;
        target.ShowRemoteContentCard = ShowContent;
        target.EnableStartupUpdateCheck = CheckUpdates;
        return true;
    }

    private static bool ValidLimit(string value) => value is DownloadSpeedLimits.Unlimited
        or DownloadSpeedLimits.Speed1MBs or DownloadSpeedLimits.Speed5MBs or DownloadSpeedLimits.Speed10MBs
        or DownloadSpeedLimits.Speed25MBs or DownloadSpeedLimits.Speed50MBs;
}
