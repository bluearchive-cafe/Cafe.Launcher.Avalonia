using System;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Models;

internal sealed record ActivityEntry(DateTime At, bool Repair, bool Success, bool Stopped);

internal sealed record ActivityData
{
    public long Seconds { get; init; }
    public int Sessions { get; init; }
    // Source-generated readers may pass null when opening pre-chart activity.json files.
    public PlayInterval[] Intervals { get; init => field = value ?? []; } = [];
    public ActivityEntry[] Recent { get; init; } = [];
}

/// <summary>Only portable preferences travel between machines. Never include paths, identities or consent.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PortablePreferences(int Version, string Language, string Theme, string Motion,
    string Proxy, string Limit, string AfterLaunch, string Close, string Fit, int Volume,
    bool Muted, bool Http2, bool ShowContent, bool CheckUpdates)
{
    public static PortablePreferences From(LauncherSettings s) => new(1, s.Language, s.ThemeMode,
        s.MotionMode, s.ProxyMode, s.DownloadSpeedLimit, s.AfterLaunchBehavior, s.CloseBehavior,
        s.BackgroundFit, s.BackgroundVideoVolume, s.BackgroundVideoMuted, s.EnableHttp2,
        s.ShowRemoteContentCard, s.EnableStartupUpdateCheck);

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
