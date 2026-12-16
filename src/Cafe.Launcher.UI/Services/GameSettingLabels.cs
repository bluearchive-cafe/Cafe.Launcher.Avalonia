using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;

namespace Cafe.Launcher.UI.Services;

/// <summary>将存储的游戏设置代码映射到状态栏与向导使用的短标签。</summary>
internal static class GameSettingLabels
{
    /// <summary>未知下载源沿用官方源的显示名。</summary>
    public static LocalizationKeys DownloadSource(string group) => group == PatchUrlGroups.Cafe
        ? LocalizationKeys.DownloadSourceCafe
        : LocalizationKeys.DownloadSourceOfficial;

    /// <summary>启动校验状态使用短标签，设置选项保留完整说明。</summary>
    public static LocalizationKeys LaunchCheck(string mode) => mode switch
    {
        LaunchCheckModes.RemoteManifest => LocalizationKeys.StatusLaunchCheckRemote,
        LaunchCheckModes.None => LocalizationKeys.StatusLaunchCheckNone,
        _ => LocalizationKeys.StatusLaunchCheckLocal
    };
}
