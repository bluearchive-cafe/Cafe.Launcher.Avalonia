using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.Settings;

internal sealed class SettingsOptionsViewModel
{
    private readonly LocalizationService localizer;
    private readonly IDiskSpaceService diskSpaceService;

    public SettingsOptionsViewModel(
        LocalizationService localizer,
        IDiskSpaceService diskSpaceService)
    {
        this.localizer = localizer;
        this.diskSpaceService = diskSpaceService;
        Language = LocalizationService.GetLanguageOptions(localizer);
    }

    public ObservableCollection<ThemeColorOption> ThemeColor { get; } =
    [
        new() { Code = ThemeColorModes.Default, DisplayNameKey = LocalizationKeys.ThemeColorDefault },
        new() { Code = ThemeColorModes.System, DisplayNameKey = LocalizationKeys.ThemeColorSystem },
        new() { Code = ThemeColorModes.Wallpaper, DisplayNameKey = LocalizationKeys.ThemeColorWallpaper },
        new() { Code = ThemeColorModes.Custom, DisplayNameKey = LocalizationKeys.ThemeColorCustom }
    ];

    public ObservableCollection<SettingOption> ThemeColorExtractionAlgorithm { get; } =
    [
        new() { Code = ThemeColorExtractionAlgorithms.Octree, DisplayNameKey = LocalizationKeys.ThemeColorExtractionAlgorithmOctree },
        new() { Code = ThemeColorExtractionAlgorithms.CelebiScore, DisplayNameKey = LocalizationKeys.ThemeColorExtractionAlgorithmCelebiScore },
        new() { Code = ThemeColorExtractionAlgorithms.Wu, DisplayNameKey = LocalizationKeys.ThemeColorExtractionAlgorithmWu },
        new() { Code = ThemeColorExtractionAlgorithms.Wsmeans, DisplayNameKey = LocalizationKeys.ThemeColorExtractionAlgorithmWsmeans }
    ];

    public ObservableCollection<SettingOption> ThemeColorVariant { get; } =
    [
        new() { Code = ThemeColorVariants.TonalSpot, DisplayNameKey = LocalizationKeys.ThemeColorVariantTonalSpot },
        new() { Code = ThemeColorVariants.Vibrant, DisplayNameKey = LocalizationKeys.ThemeColorVariantVibrant },
        new() { Code = ThemeColorVariants.Expressive, DisplayNameKey = LocalizationKeys.ThemeColorVariantExpressive },
        new() { Code = ThemeColorVariants.Fidelity, DisplayNameKey = LocalizationKeys.ThemeColorVariantFidelity },
        new() { Code = ThemeColorVariants.Content, DisplayNameKey = LocalizationKeys.ThemeColorVariantContent },
        new() { Code = ThemeColorVariants.Monochrome, DisplayNameKey = LocalizationKeys.ThemeColorVariantMonochrome },
        new() { Code = ThemeColorVariants.Neutral, DisplayNameKey = LocalizationKeys.ThemeColorVariantNeutral },
        new() { Code = ThemeColorVariants.Rainbow, DisplayNameKey = LocalizationKeys.ThemeColorVariantRainbow }
    ];

    public ObservableCollection<SettingOption> LaunchCheckMode { get; } =
    [
        new() { Code = LaunchCheckModes.LocalManifest, DisplayNameKey = LocalizationKeys.LaunchCheckLocalManifest },
        new() { Code = LaunchCheckModes.RemoteManifest, DisplayNameKey = LocalizationKeys.LaunchCheckRemoteManifest },
        new() { Code = LaunchCheckModes.None, DisplayNameKey = LocalizationKeys.LaunchCheckNone }
    ];

    // Native is intentionally absent: the runtime section only renders on Linux,
    // where native PE execution can never work (see the cross-platform runtime design).
    public ObservableCollection<SettingOption> GameRuntimeRunner { get; } =
    [
        new() { Code = GameRuntimeRunners.Auto, DisplayNameKey = LocalizationKeys.GameRuntimeRunnerAuto },
        new() { Code = GameRuntimeRunners.Umu, DisplayNameKey = LocalizationKeys.GameRuntimeRunnerUmu },
        new() { Code = GameRuntimeRunners.Wine, DisplayNameKey = LocalizationKeys.GameRuntimeRunnerWine }
    ];

    public ObservableCollection<SettingOption> ProxyMode { get; } =
    [
        new() { Code = ProxyModes.Auto, DisplayNameKey = LocalizationKeys.ProxyAuto },
        new() { Code = ProxyModes.Direct, DisplayNameKey = LocalizationKeys.ProxyDirect },
        new() { Code = ProxyModes.System, DisplayNameKey = LocalizationKeys.ProxySystem }
    ];

    public ObservableCollection<SettingOption> DownloadSpeedLimit { get; } =
    [
        new() { Code = DownloadSpeedLimits.Unlimited, DisplayNameKey = LocalizationKeys.SpeedUnlimited },
        new() { Code = DownloadSpeedLimits.Speed1MBs, DisplayNameKey = LocalizationKeys.Speed1MBs },
        new() { Code = DownloadSpeedLimits.Speed5MBs, DisplayNameKey = LocalizationKeys.Speed5MBs },
        new() { Code = DownloadSpeedLimits.Speed10MBs, DisplayNameKey = LocalizationKeys.Speed10MBs },
        new() { Code = DownloadSpeedLimits.Speed25MBs, DisplayNameKey = LocalizationKeys.Speed25MBs },
        new() { Code = DownloadSpeedLimits.Speed50MBs, DisplayNameKey = LocalizationKeys.Speed50MBs }
    ];

    // "Minimize to tray" and "exit the launcher" name the same two actions the close-behavior
    // row does, so they reuse its copy instead of introducing near-synonyms that could drift
    // apart across the four locales.
    public ObservableCollection<SettingOption> AfterLaunchBehavior { get; } =
    [
        new() { Code = AfterLaunchBehaviors.KeepOpen, DisplayNameKey = LocalizationKeys.LaunchBehaviorKeepOpen },
        new() { Code = AfterLaunchBehaviors.Minimize, DisplayNameKey = LocalizationKeys.CloseBehaviorMinimize },
        new() { Code = AfterLaunchBehaviors.Exit, DisplayNameKey = LocalizationKeys.ExitLauncher }
    ];

    public IReadOnlyList<LanguageOption> Language { get; }

    public ObservableCollection<SettingOption> LogLevel { get; } =
    [
        new() { Code = LogLevels.Verbose, DisplayNameKey = LocalizationKeys.LogLevelVerbose },
        new() { Code = LogLevels.Debug, DisplayNameKey = LocalizationKeys.LogLevelDebug },
        new() { Code = LogLevels.Information, DisplayNameKey = LocalizationKeys.LogLevelInformation },
        new() { Code = LogLevels.Warning, DisplayNameKey = LocalizationKeys.LogLevelWarning },
        new() { Code = LogLevels.Error, DisplayNameKey = LocalizationKeys.LogLevelError },
        new() { Code = LogLevels.Fatal, DisplayNameKey = LocalizationKeys.LogLevelFatal }
    ];

    public ObservableCollection<SettingOption> MotionMode { get; } =
    [
        new() { Code = MotionModes.System, DisplayNameKey = LocalizationKeys.MotionModeSystem },
        new() { Code = MotionModes.Full, DisplayNameKey = LocalizationKeys.MotionModeFull },
        new() { Code = MotionModes.Reduced, DisplayNameKey = LocalizationKeys.MotionModeReduced }
    ];

    public ObservableCollection<SettingOption> SettingsCategories { get; } =
    [
        new() { Code = SettingsCategoryCodes.General, IconKind = "CogOutline", SelectedIconKind = "Cog", DisplayNameKey = LocalizationKeys.SettingsCategoryGeneral, DescriptionKey = LocalizationKeys.SettingsCategoryGeneralDescription },
        new() { Code = SettingsCategoryCodes.Game, IconKind = "GamepadSquareOutline", SelectedIconKind = "GamepadSquare", DisplayNameKey = LocalizationKeys.SettingsCategoryGame, DescriptionKey = LocalizationKeys.SettingsCategoryGameDescription },
        new() { Code = SettingsCategoryCodes.DownloadNetwork, IconKind = "DownloadOutline", SelectedIconKind = "Download", DisplayNameKey = LocalizationKeys.SettingsCategoryDownloadNetwork, DescriptionKey = LocalizationKeys.SettingsCategoryDownloadNetworkDescription },
        new() { Code = SettingsCategoryCodes.Appearance, IconKind = "PaletteOutline", SelectedIconKind = "Palette", DisplayNameKey = LocalizationKeys.SettingsCategoryAppearance, DescriptionKey = LocalizationKeys.SettingsCategoryAppearanceDescription },
        new() { Code = SettingsCategoryCodes.Advanced, IconKind = "Tune", SelectedIconKind = "Tune", DisplayNameKey = LocalizationKeys.SettingsCategoryAdvanced, DescriptionKey = LocalizationKeys.SettingsCategoryAdvancedDescription },
        new() { Code = SettingsCategoryCodes.About, IconKind = "InformationOutline", SelectedIconKind = "Information", DisplayNameKey = LocalizationKeys.SettingsCategoryAbout, DescriptionKey = LocalizationKeys.SettingsCategoryAboutDescription }
    ];

    public void RefreshDisplayNames()
    {
        Language.First(option => option.Code == LauncherLanguages.Auto).DisplayName = localizer.T(LocalizationKeys.LanguageAuto);

        IEnumerable<SelectableOption>[] optionGroups =
        [
            SettingsCategories,
            MotionMode,
            ThemeColor,
            ThemeColorExtractionAlgorithm,
            ThemeColorVariant,
            LaunchCheckMode,
            GameRuntimeRunner,
            ProxyMode,
            AfterLaunchBehavior,
            DownloadSpeedLimit,
            LogLevel
        ];

        foreach (var group in optionGroups)
        {
            foreach (var option in group)
            {
                if (option.DisplayNameKey is { } displayNameKey)
                {
                    option.DisplayName = localizer.T(displayNameKey);
                }

                if (option.DescriptionKey is { } descriptionKey)
                {
                    option.Description = localizer.T(descriptionKey);
                }
            }
        }
    }

    public string ResolveLanguageDisplayName(string language) =>
        Language.FirstOrDefault(option => option.Code == language)?.DisplayName
        ?? Language.First(option => option.Code == LauncherLanguages.Auto).DisplayName;

    public string ResolveThemeDisplayName(string themeMode) =>
        themeMode switch
        {
            ThemeModes.Light => localizer.T(LocalizationKeys.ThemeLight),
            ThemeModes.Dark => localizer.T(LocalizationKeys.ThemeDark),
            _ => localizer.T(LocalizationKeys.ThemeSystem)
        };

    public string ResolveLaunchCheckDisplayName(string launchCheckMode) =>
        launchCheckMode switch
        {
            LaunchCheckModes.RemoteManifest => localizer.T(LocalizationKeys.StatusLaunchCheckRemote),
            LaunchCheckModes.None => localizer.T(LocalizationKeys.StatusLaunchCheckNone),
            _ => localizer.T(LocalizationKeys.StatusLaunchCheckLocal)
        };

    public string ResolveDownloadSourceDisplayName(string patchUrlGroup) =>
        patchUrlGroup switch
        {
            PatchUrlGroups.Cafe => localizer.T(LocalizationKeys.DownloadSourceCafe),
            _ => localizer.T(LocalizationKeys.DownloadSourceOfficial)
        };

    public DiskSpaceCheckResult ResolveDiskSpaceCheck(string gamePath, string? requiredSize)
    {
        var requiredBytes = diskSpaceService.ResolveRequiredBytes(true, 0L, requiredSize);
        return diskSpaceService.Check(gamePath, requiredBytes);
    }

    public string ResolveDiskSpaceText(string? requiredSize, DiskSpaceCheckResult check)
    {
        var requiredDisplay = string.IsNullOrWhiteSpace(requiredSize)
            ? "--"
            : requiredSize.Replace(" ", "", System.StringComparison.Ordinal);
        var availableDisplay = check.AvailableBytes.HasValue
            ? FileSizeFormatter.Format(check.AvailableBytes.Value)
            : "--";
        var baseText = localizer.F(LocalizationKeys.DiskSpace, requiredDisplay, availableDisplay);

        // Only append a conclusion when both required and available are known.
        if (!check.IsAvailableKnown
            || string.IsNullOrWhiteSpace(requiredSize)
            || !FileSizeFormatter.TryParseHumanReadable(requiredSize, out _))
        {
            return baseText;
        }

        if (check.HasEnoughSpace)
        {
            return baseText + " " + localizer.T(LocalizationKeys.DiskSpaceOkSuffix);
        }

        var difference = check.RequiredBytes - check.AvailableBytes!.Value;
        return baseText + " " + localizer.F(LocalizationKeys.DiskSpaceShortSuffix, FileSizeFormatter.Format(difference));
    }

    public string ResolveDiskSpaceText(string gamePath, string? requiredSize)
    {
        var check = ResolveDiskSpaceCheck(gamePath, requiredSize);
        return ResolveDiskSpaceText(requiredSize, check);
    }
}
