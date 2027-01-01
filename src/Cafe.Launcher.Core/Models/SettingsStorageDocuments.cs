using System.Collections.Generic;
using System.Globalization;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Models;

/// <summary>
/// 启动器全局设置（<c>settings.json</c>）的持久化文档结构：
/// <c>camelCase</c>、顶层对象、根级 <c>schemaVersion: 1</c>、按领域分组。
/// </summary>
internal sealed class GlobalSettingsDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettingsSection General { get; set; } = new();
    public AppearanceSettingsSection Appearance { get; set; } = new();
    public BackgroundSettingsSection Background { get; set; } = new();
    public LauncherWindowSettingsSection Window { get; set; } = new();
    public NetworkSettingsSection Network { get; set; } = new();
    public UpdateSettingsSection Updates { get; set; } = new();

    public static GlobalSettingsDocument From(LauncherSettings settings) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        General = new GeneralSettingsSection
        {
            Language = settings.Language,
            CloseBehavior = settings.CloseBehavior,
            CloseBehaviorConfirmed = settings.CloseBehaviorConfirmed,
            AfterLaunchBehavior = settings.AfterLaunchBehavior,
            StatusDetailMode = settings.StatusDetailMode,
            ShowRemoteContentCard = settings.ShowRemoteContentCard,
            MaintenanceNotifications = settings.MaintenanceNotifications,
            RecordActivity = settings.RecordActivity,
            LogLevel = settings.LogLevel,
            AcceptedAgreementVersion = settings.AcceptedAgreementVersion
        },
        Appearance = new AppearanceSettingsSection
        {
            ThemeMode = settings.ThemeMode,
            MotionMode = settings.MotionMode,
            ThemeColorMode = settings.ThemeColorMode,
            ThemeColorExtractionAlgorithm = settings.ThemeColorExtractionAlgorithm,
            ThemeColorVariant = settings.ThemeColorVariant,
            NeutralColorStrategy = settings.NeutralColorStrategy,
            CustomThemeColor = settings.CustomThemeColor,
            ThemeColorPalette = [.. settings.ThemeColorPalette],
            SelectedThemeColorPaletteIndex = settings.SelectedThemeColorPaletteIndex
        },
        Background = new BackgroundSettingsSection
        {
            Source = settings.BackgroundSource,
            CustomPath = settings.CustomBackgroundPath,
            Fit = settings.BackgroundFit,
            FillColor = settings.BackgroundFillColor,
            VideoVolume = settings.BackgroundVideoVolume,
            VideoMuted = settings.BackgroundVideoMuted
        },
        Window = new LauncherWindowSettingsSection
        {
            RememberPositionAndSize = settings.RememberWindowPositionAndSize,
            X = settings.WindowPositionX,
            Y = settings.WindowPositionY,
            Width = settings.WindowWidth,
            Height = settings.WindowHeight
        },
        Network = new NetworkSettingsSection
        {
            ProxyMode = settings.ProxyMode,
            DownloadSpeedLimit = settings.DownloadSpeedLimit,
            EnableHttp2 = settings.EnableHttp2,
            AllowBlockedNetworkAddresses = settings.AllowBlockedNetworkAddresses
        },
        Updates = new UpdateSettingsSection
        {
            EnableStartupCheck = settings.EnableStartupUpdateCheck,
            Channel = settings.UpdateChannel
        }
    };

    public void ApplyTo(LauncherSettings target)
    {
        if (General is { } general)
        {
            if (general.Language is not null) target.Language = general.Language;
            if (general.CloseBehavior is not null) target.CloseBehavior = general.CloseBehavior;
            if (general.CloseBehaviorConfirmed is { } closeBehaviorConfirmed) target.CloseBehaviorConfirmed = closeBehaviorConfirmed;
            if (general.AfterLaunchBehavior is not null) target.AfterLaunchBehavior = general.AfterLaunchBehavior;
            if (general.StatusDetailMode is not null) target.StatusDetailMode = general.StatusDetailMode;
            if (general.ShowRemoteContentCard is { } showRemote) target.ShowRemoteContentCard = showRemote;
            if (general.MaintenanceNotifications is { } maintenanceNotifications) target.MaintenanceNotifications = maintenanceNotifications;
            if (general.RecordActivity is { } recordActivity) target.RecordActivity = recordActivity;
            if (general.LogLevel is not null) target.LogLevel = general.LogLevel;
            if (general.AcceptedAgreementVersion is not null) target.AcceptedAgreementVersion = general.AcceptedAgreementVersion;
        }

        if (Appearance is { } appearance)
        {
            if (appearance.ThemeMode is not null) target.ThemeMode = appearance.ThemeMode;
            if (appearance.MotionMode is not null) target.MotionMode = appearance.MotionMode;
            if (appearance.ThemeColorMode is not null) target.ThemeColorMode = appearance.ThemeColorMode;
            if (appearance.ThemeColorExtractionAlgorithm is not null) target.ThemeColorExtractionAlgorithm = appearance.ThemeColorExtractionAlgorithm;
            if (appearance.ThemeColorVariant is not null) target.ThemeColorVariant = appearance.ThemeColorVariant;
            if (appearance.NeutralColorStrategy is not null) target.NeutralColorStrategy = appearance.NeutralColorStrategy;
            if (appearance.CustomThemeColor is not null) target.CustomThemeColor = appearance.CustomThemeColor;
            if (appearance.ThemeColorPalette is not null) target.ThemeColorPalette = [.. appearance.ThemeColorPalette];
            if (appearance.SelectedThemeColorPaletteIndex is { } paletteIndex) target.SelectedThemeColorPaletteIndex = paletteIndex;
        }

        if (Background is { } background)
        {
            if (background.Source is not null) target.BackgroundSource = background.Source;
            if (background.CustomPath is not null) target.CustomBackgroundPath = background.CustomPath;
            if (background.Fit is not null) target.BackgroundFit = background.Fit;
            if (background.FillColor is not null) target.BackgroundFillColor = background.FillColor;
            if (background.VideoVolume is { } volume) target.BackgroundVideoVolume = volume;
            if (background.VideoMuted is { } muted) target.BackgroundVideoMuted = muted;
        }

        if (Window is { } window)
        {
            if (window.RememberPositionAndSize is { } remember) target.RememberWindowPositionAndSize = remember;
            target.WindowPositionX = window.X;
            target.WindowPositionY = window.Y;
            target.WindowWidth = window.Width;
            target.WindowHeight = window.Height;
        }

        if (Network is { } network)
        {
            if (network.ProxyMode is not null) target.ProxyMode = network.ProxyMode;
            if (network.DownloadSpeedLimit is not null) target.DownloadSpeedLimit = network.DownloadSpeedLimit;
            if (network.EnableHttp2 is { } http2) target.EnableHttp2 = http2;
            if (network.AllowBlockedNetworkAddresses is { } allowBlocked) target.AllowBlockedNetworkAddresses = allowBlocked;
        }

        if (Updates is { } updates)
        {
            if (updates.EnableStartupCheck is { } check) target.EnableStartupUpdateCheck = check;
            if (updates.Channel is not null) target.UpdateChannel = updates.Channel;
        }
    }
}

internal sealed class GeneralSettingsSection
{
    public string? Language { get; set; }
    public string? CloseBehavior { get; set; }
    public bool? CloseBehaviorConfirmed { get; set; }
    public string? AfterLaunchBehavior { get; set; }
    public string? StatusDetailMode { get; set; }
    public bool? ShowRemoteContentCard { get; set; }
    public bool? MaintenanceNotifications { get; set; }
    public bool? RecordActivity { get; set; }
    public string? LogLevel { get; set; }
    public string? AcceptedAgreementVersion { get; set; }
}

internal sealed class AppearanceSettingsSection
{
    public string? ThemeMode { get; set; }
    public string? MotionMode { get; set; }
    public string? ThemeColorMode { get; set; }
    public string? ThemeColorExtractionAlgorithm { get; set; }
    public string? ThemeColorVariant { get; set; }
    public string? NeutralColorStrategy { get; set; }
    public string? CustomThemeColor { get; set; }
    public List<string>? ThemeColorPalette { get; set; }
    public int? SelectedThemeColorPaletteIndex { get; set; }
}

internal sealed class BackgroundSettingsSection
{
    public string? Source { get; set; }
    public string? CustomPath { get; set; }
    public string? Fit { get; set; }
    public string? FillColor { get; set; }
    public int? VideoVolume { get; set; }
    public bool? VideoMuted { get; set; }
}

internal sealed class LauncherWindowSettingsSection
{
    public bool? RememberPositionAndSize { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
}

internal sealed class NetworkSettingsSection
{
    public string? ProxyMode { get; set; }
    public string? DownloadSpeedLimit { get; set; }
    public bool? EnableHttp2 { get; set; }
    public bool? AllowBlockedNetworkAddresses { get; set; }
}

internal sealed class UpdateSettingsSection
{
    public bool? EnableStartupCheck { get; set; }
    public string? Channel { get; set; }
}

/// <summary>
/// 游戏专属设置（<c>games/&lt;gameId&gt;/settings.json</c>）的持久化文档结构：
/// <c>camelCase</c>、顶层对象、根级 <c>schemaVersion: 1</c>、窗口宽高以整数存储。
/// </summary>
internal sealed class GameSettingsDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string? GamePath { get; set; }
    public string? LaunchCheckMode { get; set; }
    public string? PatchUrlGroup { get; set; }
    public GameWindowSettingsSection? Window { get; set; }
    public ResourcePanelSettingsSection? ResourcePanel { get; set; }
    public GameRuntimeSettings? Runtime { get; set; }

    public static GameSettingsDocument From(LauncherSettings settings) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        GamePath = settings.GamePath,
        LaunchCheckMode = settings.LaunchCheckMode,
        PatchUrlGroup = settings.PatchUrlGroup,
        Window = new GameWindowSettingsSection
        {
            Mode = settings.GameWindowMode,
            SizeMode = settings.GameWindowSizeMode,
            Width = GameWindowLaunchArguments.ParseDimension(
                settings.GameWindowWidth,
                GameWindowLaunchArguments.MinWidth,
                GameWindowLaunchArguments.MaxWidth,
                GameWindowLaunchArguments.DefaultWidth),
            Height = GameWindowLaunchArguments.ParseDimension(
                settings.GameWindowHeight,
                GameWindowLaunchArguments.MinHeight,
                GameWindowLaunchArguments.MaxHeight,
                GameWindowLaunchArguments.DefaultHeight)
        },
        ResourcePanel = new ResourcePanelSettingsSection
        {
            Uid = settings.ResourcePanelUid,
            UidSource = settings.ResourcePanelUidSource
        },
        Runtime = settings.GameRuntime.DeepClone()
    };

    public void ApplyTo(LauncherSettings target)
    {
        if (GamePath is not null) target.GamePath = GamePath;
        if (LaunchCheckMode is not null) target.LaunchCheckMode = LaunchCheckMode;
        if (PatchUrlGroup is not null) target.PatchUrlGroup = PatchUrlGroup;

        if (Window is { } window)
        {
            if (window.Mode is not null) target.GameWindowMode = window.Mode;
            if (window.SizeMode is not null) target.GameWindowSizeMode = window.SizeMode;
            if (window.Width is { } width) target.GameWindowWidth = width.ToString(CultureInfo.InvariantCulture);
            if (window.Height is { } height) target.GameWindowHeight = height.ToString(CultureInfo.InvariantCulture);
        }

        if (ResourcePanel is { } resourcePanel)
        {
            if (resourcePanel.Uid is not null) target.ResourcePanelUid = resourcePanel.Uid;
            if (resourcePanel.UidSource is not null) target.ResourcePanelUidSource = resourcePanel.UidSource;
        }

        if (Runtime is not null)
        {
            target.GameRuntime = Runtime.DeepClone();
        }
    }
}

internal sealed class GameWindowSettingsSection
{
    public string? Mode { get; set; }
    public string? SizeMode { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
}

internal sealed class ResourcePanelSettingsSection
{
    public string? Uid { get; set; }
    public string? UidSource { get; set; }
}
