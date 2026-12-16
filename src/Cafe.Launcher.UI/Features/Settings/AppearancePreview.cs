using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.Settings;

/// <summary>设置页将字段变化归并为预览动作，壳层只负责执行。放弃草稿时恢复全部外观。</summary>
internal readonly record struct AppearancePreview(bool ApplyTheme, bool ApplyBackground, bool ReloadBackground)
{
    public static AppearancePreview Restore => new(true, true, true);

    /// <summary>非外观字段返回空，避免取消仍在加载的壁纸。</summary>
    public static AppearancePreview? ForChange(string? propertyName) => propertyName switch
    {
        nameof(LauncherSettings.ThemeMode) or nameof(LauncherSettings.CustomThemeColor)
            => new(ApplyTheme: true, ApplyBackground: false, ReloadBackground: false),
        nameof(LauncherSettings.BackgroundSource) or nameof(LauncherSettings.CustomBackgroundPath)
            => new(ApplyTheme: false, ApplyBackground: true, ReloadBackground: true),
        nameof(LauncherSettings.BackgroundFit) or nameof(LauncherSettings.BackgroundFillColor)
            or nameof(LauncherSettings.BackgroundVideoVolume) or nameof(LauncherSettings.BackgroundVideoMuted)
            => new(ApplyTheme: false, ApplyBackground: true, ReloadBackground: false),
        // 配色由外观页就地更新。仍要让壳层检查上一次背景加载是否被本次预览取消。
        nameof(LauncherSettings.ThemeColorMode) or nameof(LauncherSettings.ThemeColorExtractionAlgorithm)
            or nameof(LauncherSettings.ThemeColorVariant) or nameof(LauncherSettings.NeutralColorStrategy)
            or nameof(LauncherSettings.ThemeColorPalette) or nameof(LauncherSettings.SelectedThemeColorPaletteIndex)
            => new(ApplyTheme: false, ApplyBackground: false, ReloadBackground: false),
        _ => null
    };
}
