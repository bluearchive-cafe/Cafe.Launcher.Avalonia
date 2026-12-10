using System.Text.Json;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class LauncherSettingsServiceTests : IDisposable
{
    [Fact]
    public async Task BackgroundVideoMuted_RoundTripsWithoutLosingVolumeAndOldJsonRemainsAudible()
    {
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));
        await service.SaveAsync(new LauncherSettings { BackgroundVideoVolume = 35, BackgroundVideoMuted = true });
        var saved = await service.ReadAsync();
        Assert.True(saved.BackgroundVideoMuted);
        Assert.Equal(35, saved.BackgroundVideoVolume);

        await File.WriteAllTextAsync(settingsPath, """{"backgroundVideoVolume":35}""");
        var legacy = await service.ReadAsync();
        Assert.False(legacy.BackgroundVideoMuted);
        Assert.Equal(35, legacy.BackgroundVideoVolume);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(35, 35)]
    [InlineData(101, 100)]
    public async Task BackgroundVideoVolume_RoundTripsWithClampingAndOldJsonDefaultsToMuted(int value, int expected)
    {
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));
        await service.SaveAsync(new LauncherSettings { BackgroundVideoVolume = value });
        Assert.Equal(expected, (await service.ReadAsync()).BackgroundVideoVolume);
        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");
        Assert.Equal(0, (await service.ReadAsync()).BackgroundVideoVolume);
    }

    [Fact]
    public void LauncherSettings_Serialize_LeavesExistingPropertyOrderUnchanged()
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new LauncherSettings()));
        var propertyNames = document.RootElement.EnumerateObject().Select(property => property.Name).ToList();

        Assert.True(propertyNames.IndexOf("updateChannel") < propertyNames.IndexOf("logLevel"));
        Assert.True(propertyNames.IndexOf("resourcePanelUidSource") < propertyNames.IndexOf("statusDetailMode"));
        Assert.Equal("acceptedAgreementVersion", propertyNames[^1]);
    }

    [Fact]
    public void LauncherSettings_DefaultMotionModeIsSystem()
    {
        Assert.Equal(MotionModes.System, new LauncherSettings().MotionMode);
    }

    [Fact]
    public void LauncherSettings_DefaultStatusDetailModeIsCompact()
    {
        Assert.Equal(StatusDetailModes.Compact, new LauncherSettings().StatusDetailMode);
    }

    [Fact]
    public void LauncherSettings_DefaultHttp2IsEnabled()
    {
        Assert.True(new LauncherSettings().EnableHttp2);
    }

    [Fact]
    public async Task Http2_RoundTripsAndOldJsonDefaultsToEnabled()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings { EnableHttp2 = false });

        Assert.False((await service.ReadAsync()).EnableHttp2);

        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");

        Assert.True((await service.ReadAsync()).EnableHttp2);
    }

    [Fact]
    public async Task AllowBlockedNetworkAddresses_RoundTripsAndOldJsonDefaultsToDisabled()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings { AllowBlockedNetworkAddresses = true });

        Assert.True((await service.ReadAsync()).AllowBlockedNetworkAddresses);

        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");

        Assert.False((await service.ReadAsync()).AllowBlockedNetworkAddresses);
    }

    [Fact]
    public void LauncherSettings_DynamicColorFields_DefaultToSpecValues()
    {
        var settings = new LauncherSettings();

        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, settings.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, settings.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, settings.NeutralColorStrategy);
    }

    [Fact]
    public async Task DynamicColorFields_RoundTripAndInvalidValuesFallbackToDefaults()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        var settings = new LauncherSettings
        {
            ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.Wu,
            ThemeColorVariant = ThemeColorVariants.Expressive,
            NeutralColorStrategy = NeutralColorStrategies.SeedFollowing
        };

        await service.SaveAsync(settings);
        var readBack = await service.ReadAsync();
        Assert.Equal(ThemeColorExtractionAlgorithms.Wu, readBack.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.Expressive, readBack.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.SeedFollowing, readBack.NeutralColorStrategy);

        await File.WriteAllTextAsync(
            settingsPath,
            """{"themeColorExtractionAlgorithm":"bogus","themeColorVariant":"bogus","neutralColorStrategy":"bogus"}""");
        var normalized = await service.ReadAsync();
        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, normalized.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, normalized.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, normalized.NeutralColorStrategy);
    }

    [Fact]
    public async Task ReadAsync_WhenOldJsonMissingDynamicColorFields_AppliesDefaults()
    {
        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");

        var settings = await new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) ).ReadAsync();

        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, settings.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, settings.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, settings.NeutralColorStrategy);
    }

    [Fact]
    public async Task AfterLaunchBehavior_RoundTripsAndInvalidValueFallsBackToMinimize()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings { AfterLaunchBehavior = AfterLaunchBehaviors.KeepOpen });
        Assert.Equal(AfterLaunchBehaviors.KeepOpen, (await service.ReadAsync()).AfterLaunchBehavior);

        await File.WriteAllTextAsync(settingsPath, """{"afterLaunchBehavior":"invalid"}""");
        Assert.Equal(AfterLaunchBehaviors.Minimize, (await service.ReadAsync()).AfterLaunchBehavior);
    }

    [Fact]
    public async Task AfterLaunchBehavior_WhenMissingFromOldJson_DefaultsToMinimize()
    {
        // Existing installs have no such field, and minimizing is what the launcher did before the
        // setting existed — an upgrade must not silently change post-launch behavior.
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");

        Assert.Equal(AfterLaunchBehaviors.Minimize, (await service.ReadAsync()).AfterLaunchBehavior);
    }

    [Fact]
    public async Task MotionMode_RoundTripsAndInvalidValueFallsBackToSystem()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings { MotionMode = MotionModes.Reduced });
        Assert.Equal(MotionModes.Reduced, (await service.ReadAsync()).MotionMode);

        await File.WriteAllTextAsync(settingsPath, """{"motionMode":"invalid"}""");
        Assert.Equal(MotionModes.System, (await service.ReadAsync()).MotionMode);
    }

    [Fact]
    public async Task Language_RoundTripsAllSupportedValuesAndInvalidFallsBackToAuto()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        foreach (var language in new[]
        {
            LauncherLanguages.English,
            LauncherLanguages.SimplifiedChinese,
            LauncherLanguages.TraditionalChinese,
            LauncherLanguages.Japanese
        })
        {
            await service.SaveAsync(new LauncherSettings { Language = language });
            Assert.Equal(language, (await service.ReadAsync()).Language);
        }

        await File.WriteAllTextAsync(settingsPath, """{"language":"invalid"}""");
        Assert.Equal(LauncherLanguages.Auto, (await service.ReadAsync()).Language);
    }
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly string settingsPath;
    private readonly string backupPath;

    public LauncherSettingsServiceTests()
    {
        settingsPath = Path.Combine(tempDir, "settings.json");
        backupPath = Path.Combine(tempDir, LauncherPaths.LauncherSettingsBackupFileName);
    }

    [Fact]
    public async Task ReadAsync_WhenFileMissing_ReturnsDefaults()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var settings = await service.ReadAsync();

        Assert.Equal("", settings.GamePath);
        Assert.Equal(LaunchCheckModes.LocalManifest, settings.LaunchCheckMode);
        Assert.Equal(ProxyModes.Auto, settings.ProxyMode);
        Assert.Equal(CloseBehaviors.Minimize, settings.CloseBehavior);
        Assert.Equal(LauncherLanguages.Auto, settings.Language);
        Assert.Equal(ThemeModes.System, settings.ThemeMode);
        Assert.Equal(MotionModes.System, settings.MotionMode);
        Assert.Equal(ThemeColorModes.Default, settings.ThemeColorMode);
        Assert.Equal(LauncherConstants.DefaultThemeColor, settings.CustomThemeColor);
        Assert.Empty(settings.ThemeColorPalette);
        Assert.Equal(0, settings.SelectedThemeColorPaletteIndex);
        Assert.Equal(DownloadSpeedLimits.Unlimited, settings.DownloadSpeedLimit);
        Assert.True(settings.EnableHttp2);
        Assert.True(settings.EnableStartupUpdateCheck);
        Assert.True(settings.ShowRemoteContentCard);
        Assert.False(settings.RememberWindowPositionAndSize);
        Assert.Null(settings.WindowPositionX);
        Assert.Null(settings.WindowPositionY);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
        // PatchUrlGroup defaults to Cafe when UI culture is Chinese, otherwise Official.
        var expectedGroup = System.Globalization.CultureInfo.CurrentUICulture.Name is
            "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG" or "zh-Hans" or "zh-Hant"
            ? PatchUrlGroups.Cafe
            : PatchUrlGroups.Official;
        Assert.Equal(expectedGroup, settings.PatchUrlGroup);
        Assert.Equal("", settings.CustomBackgroundPath);
        Assert.Equal(BackgroundSources.Bundled, settings.BackgroundSource);
        Assert.Equal("", settings.ResourcePanelUid);
    }

    [Fact]
    public async Task ReadAsync_WhenMotionModeMissing_UsesSystem()
    {
        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");

        var settings = await new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) ).ReadAsync();

        Assert.Equal(MotionModes.System, settings.MotionMode);
    }

    [Fact]
    public async Task ReadAsync_WhenLegacyFieldsExist_UsesExactLegacyNames()
    {
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "GamePath": "D:\\Games",
              "LaunchCheckMode": "RemoteManifest"
            }
            """);
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var settings = await service.ReadAsync();

        Assert.Equal(@"D:\Games", settings.GamePath);
        Assert.Equal(LaunchCheckModes.RemoteManifest, settings.LaunchCheckMode);
    }

    [Fact]
    public async Task ReadAsync_WhenRemovedFirstLaunchWizardFieldExists_IgnoresUnknownField()
    {
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "hasCompletedFirstLaunchWizard": true,
              "resourcePanelUid": "LEGACY-COMPAT-UID"
            }
            """);
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var exception = await Record.ExceptionAsync(async () =>
        {
            LauncherSettings settings = await service.ReadAsync();
            Assert.NotNull(settings);
            Assert.Equal("LEGACY-COMPAT-UID", settings.ResourcePanelUid);
        });

        Assert.Null(exception);
    }

    [Fact]
    public async Task ReadAsync_WhenValuesInvalid_NormalizesToDefaults()
    {
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "gamePath": null,
              "launchCheckMode": "invalid",
              "proxyMode": "invalid",
              "closeBehavior": "invalid",
              "language": "invalid",
              "themeMode": "invalid",
              "themeColorMode": "invalid",
              "customThemeColor": "invalid",
              "themeColorPalette": ["#ff112233", "invalid", "#445566"],
              "selectedThemeColorPaletteIndex": 99,
              "downloadSpeedLimit": "invalid",
              "toastNotificationsEnabled": false,
              "showRemoteContentCard": false,
              "windowWidth": 0,
              "windowHeight": -1,
              "patchUrlGroup": "invalid",
              "backgroundSource": "invalid",
              "resourcePanelUid": "  UID123  ",
              "statusDetailMode": "detailed"
            }
            """);
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var settings = await service.ReadAsync();

        Assert.Equal("", settings.GamePath);
        Assert.Equal(LaunchCheckModes.LocalManifest, settings.LaunchCheckMode);
        Assert.Equal(ProxyModes.Auto, settings.ProxyMode);
        Assert.Equal(CloseBehaviors.Minimize, settings.CloseBehavior);
        Assert.Equal(LauncherLanguages.Auto, settings.Language);
        Assert.Equal(ThemeModes.System, settings.ThemeMode);
        Assert.Equal(ThemeColorModes.Default, settings.ThemeColorMode);
        Assert.Equal(LauncherConstants.DefaultThemeColor, settings.CustomThemeColor);
        Assert.Equal(["#FF112233", "#FF445566"], settings.ThemeColorPalette);
        Assert.Equal(0, settings.SelectedThemeColorPaletteIndex);
        Assert.Equal(DownloadSpeedLimits.Unlimited, settings.DownloadSpeedLimit);
        Assert.False(settings.ShowRemoteContentCard);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
        Assert.Equal(PatchUrlGroups.Official, settings.PatchUrlGroup);
        Assert.Equal(BackgroundSources.Bundled, settings.BackgroundSource);
        Assert.Equal("UID123", settings.ResourcePanelUid);
        Assert.Equal(StatusDetailModes.Compact, settings.StatusDetailMode);
    }

    [Fact]
    public async Task SaveAsync_WritesExactCurrentJsonFieldNames()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        var settings = new LauncherSettings
        {
            GamePath = @"D:\YostarGames\BlueArchive_JP",
            LaunchCheckMode = LaunchCheckModes.RemoteManifest,
            ProxyMode = ProxyModes.System,
            CloseBehavior = CloseBehaviors.Exit,
            Language = LauncherLanguages.Japanese,
            ThemeMode = ThemeModes.Dark,
            ThemeColorMode = ThemeColorModes.Custom,
            CustomThemeColor = "#FF336699",
            ThemeColorPalette = ["#FF112233", "#FF445566"],
            SelectedThemeColorPaletteIndex = 1,
            DownloadSpeedLimit = DownloadSpeedLimits.Speed10MBs,
            EnableStartupUpdateCheck = false,
            ShowRemoteContentCard = false,
            RememberWindowPositionAndSize = true,
            WindowPositionX = 120,
            WindowPositionY = 240,
            WindowWidth = 1400,
            WindowHeight = 820,
            PatchUrlGroup = PatchUrlGroups.Cafe,
            CustomBackgroundPath = tempDir,
            BackgroundSource = BackgroundSources.Remote,
            BackgroundFit = BackgroundFits.Fill,
            BackgroundFillColor = "#FF112233",
            ResourcePanelUid = "UID123"
        };

        await service.SaveAsync(settings);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var root = document.RootElement;
        var propertyNames = root.EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.True(root.TryGetProperty("gamePath", out _));
        Assert.True(root.TryGetProperty("launchCheckMode", out _));
        Assert.True(root.TryGetProperty("proxyMode", out _));
        Assert.True(root.TryGetProperty("closeBehavior", out _));
        Assert.True(root.TryGetProperty("language", out _));
        Assert.True(root.TryGetProperty("themeMode", out _));
        Assert.True(root.TryGetProperty("motionMode", out _));
        Assert.True(root.TryGetProperty("themeColorMode", out var themeColorMode));
        Assert.Equal(ThemeColorModes.Custom, themeColorMode.GetString());
        Assert.True(root.TryGetProperty("customThemeColor", out var customThemeColor));
        Assert.Equal("#FF336699", customThemeColor.GetString());
        Assert.True(root.TryGetProperty("themeColorPalette", out var themeColorPalette));
        Assert.Equal(["#FF112233", "#FF445566"], themeColorPalette.EnumerateArray().Select(item => item.GetString()));
        Assert.True(root.TryGetProperty("selectedThemeColorPaletteIndex", out var selectedThemeColorPaletteIndex));
        Assert.Equal(1, selectedThemeColorPaletteIndex.GetInt32());
        Assert.True(root.TryGetProperty("downloadSpeedLimit", out _));
        Assert.False(root.TryGetProperty("toastNotificationsEnabled", out _));
        Assert.True(root.TryGetProperty("enableStartupUpdateCheck", out _));
        Assert.True(root.TryGetProperty("showRemoteContentCard", out _));
        Assert.True(root.TryGetProperty("rememberWindowPositionAndSize", out var rememberWindowPositionAndSize));
        Assert.True(rememberWindowPositionAndSize.GetBoolean());
        Assert.Equal(120, root.GetProperty("windowPositionX").GetInt32());
        Assert.Equal(240, root.GetProperty("windowPositionY").GetInt32());
        Assert.Equal(1400, root.GetProperty("windowWidth").GetDouble());
        Assert.Equal(820, root.GetProperty("windowHeight").GetDouble());
        Assert.True(root.TryGetProperty("patchUrlGroup", out _));
        Assert.True(root.TryGetProperty("customBackgroundPath", out var customBackgroundPath));
        Assert.Equal(tempDir, customBackgroundPath.GetString());
        Assert.True(root.TryGetProperty("backgroundSource", out _));
        Assert.True(root.TryGetProperty("backgroundFit", out var backgroundFit));
        Assert.Equal(BackgroundFits.Fill, backgroundFit.GetString());
        Assert.True(root.TryGetProperty("backgroundFillColor", out var backgroundFillColor));
        Assert.Equal("#FF112233", backgroundFillColor.GetString());
        Assert.True(root.TryGetProperty("resourcePanelUid", out var resourcePanelUid));
        Assert.Equal("UID123", resourcePanelUid.GetString());
        var expectedPropertyNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "gamePath",
            "launchCheckMode",
            "proxyMode",
            "closeBehavior",
            "afterLaunchBehavior",
            "language",
            "themeMode",
            "motionMode",
            "themeColorMode",
            "themeColorExtractionAlgorithm",
            "themeColorVariant",
            "neutralColorStrategy",
            "customThemeColor",
            "themeColorPalette",
            "selectedThemeColorPaletteIndex",
            "downloadSpeedLimit",
            "enableHttp2",
            "allowBlockedNetworkAddresses",
            "enableStartupUpdateCheck",
            "showRemoteContentCard",
            "rememberWindowPositionAndSize",
            "windowPositionX",
            "windowPositionY",
            "windowWidth",
            "windowHeight",
            "patchUrlGroup",
            "customBackgroundPath",
            "backgroundSource",
            "backgroundFit",
            "backgroundFillColor",
            "backgroundVideoVolume",
            "backgroundVideoMuted",
            "resourcePanelUid",
            "resourcePanelUidSource",
            "gameRuntime",
            "statusDetailMode",
            "updateChannel",
            "logLevel",
            "acceptedAgreementVersion"
        };
        Assert.True(expectedPropertyNames.SetEquals(propertyNames));
        Assert.False(File.Exists($"{settingsPath}.tmp"));
    }

    [Fact]
    public async Task EnableStartupUpdateCheck_RoundTripsAndMissingDefaultsToTrue()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings { EnableStartupUpdateCheck = false });
        Assert.False((await service.ReadAsync()).EnableStartupUpdateCheck);

        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");
        Assert.True((await service.ReadAsync()).EnableStartupUpdateCheck);
    }

    [Fact]
    public async Task SaveAsync_WhenCalledConcurrently_LeavesOneCompleteSettingsDocument()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        var writes = Enumerable.Range(0, 32)
            .Select(index => service.SaveAsync(new LauncherSettings
            {
                GamePath = $@"D:\Games\{index}",
                ResourcePanelUid = $"UID{index}"
            }));

        await Task.WhenAll(writes);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var root = document.RootElement;
        var gamePath = root.GetProperty("gamePath").GetString();
        var resourcePanelUid = root.GetProperty("resourcePanelUid").GetString();
        Assert.NotNull(gamePath);
        Assert.NotNull(resourcePanelUid);
        Assert.Equal(gamePath!["D:\\Games\\".Length..], resourcePanelUid!["UID".Length..]);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
    }

    [Fact]
    public async Task SaveAsync_GameRuntimeSettings_RoundTripsAndNormalizesInvalidValues()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        var settings = new LauncherSettings();
        settings.GameRuntime.Runner = "not-a-runner";
        settings.GameRuntime.RunnerPath = "  /usr/bin/umu-run  ";
        settings.GameRuntime.PrefixPath = "   ";
        await service.SaveAsync(settings);

        var reloaded = await new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) ).ReadAsync();

        Assert.Equal(GameRuntimeRunners.Auto, reloaded.GameRuntime.Runner);
        Assert.Equal("/usr/bin/umu-run", reloaded.GameRuntime.RunnerPath);
        Assert.Null(reloaded.GameRuntime.PrefixPath);
    }

    [Fact]
    public async Task ReadAsync_WhenGameRuntimeIsMissing_UsesDefaults()
    {
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );
        await service.SaveAsync(new LauncherSettings());

        var reloaded = await new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) ).ReadAsync();

        Assert.Equal(GameRuntimeRunners.Auto, reloaded.GameRuntime.Runner);
        Assert.Null(reloaded.GameRuntime.RunnerPath);
        Assert.Null(reloaded.GameRuntime.PrefixPath);
        Assert.Null(reloaded.GameRuntime.ProtonPath);
    }

    [Fact]
    public async Task ReadAsync_WhenGameRuntimeIsNull_RecoversWithDefaults()
    {
        await File.WriteAllTextAsync(settingsPath, """{"gameRuntime":null}""");

        var reloaded = await new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) ).ReadAsync();

        Assert.NotNull(reloaded.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, reloaded.GameRuntime.Runner);
        Assert.Null(reloaded.GameRuntime.RunnerPath);
        Assert.Null(reloaded.GameRuntime.PrefixPath);
        Assert.Null(reloaded.GameRuntime.ProtonPath);
    }

    [Fact]
    public void DeepClone_WhenGameRuntimeIsNull_ProducesDefaultRuntime()
    {
        var source = JsonSerializer.Deserialize<LauncherSettings>("""{"gameRuntime":null}""");

        Assert.Null(source!.GameRuntime);

        var clone = source.DeepClone();

        Assert.NotNull(clone.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, clone.GameRuntime.Runner);
    }

    [Fact]
    public void DeepClone_WhenThemeColorPaletteIsNull_ProducesEmptyPalette()
    {
        var source = JsonSerializer.Deserialize<LauncherSettings>("""{"themeColorPalette":null}""");

        Assert.Null(source!.ThemeColorPalette);

        var clone = source.DeepClone();

        Assert.Empty(clone.ThemeColorPalette);
    }

    [Fact]
    public async Task ReadAsync_WhenNativeRunnerOnLinux_NormalizesToAuto()
    {
        await File.WriteAllTextAsync(settingsPath, """{"gameRuntime":{"runner":"native"}}""");
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) , isLinuxPlatform: () => true);

        var reloaded = await service.ReadAsync();

        Assert.Equal(GameRuntimeRunners.Auto, reloaded.GameRuntime.Runner);
    }

    [Fact]
    public async Task ReadAsync_WhenNativeRunnerOnWindows_KeepsNative()
    {
        await File.WriteAllTextAsync(settingsPath, """{"gameRuntime":{"runner":"native"}}""");
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) , isLinuxPlatform: () => false);

        var reloaded = await service.ReadAsync();

        Assert.Equal(GameRuntimeRunners.Native, reloaded.GameRuntime.Runner);
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsFileIsMalformed_FallsBackToDefaults()
    {
        // Recover rather than throw: ReadAsync runs inside the startup try block, so a file the
        // user (or a crash) left truncated must not be able to abort initialization. The other
        // three file-backed stores each carry the same guard for their corrupt-input path.
        await File.WriteAllTextAsync(settingsPath, "{");
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var reloaded = await service.ReadAsync();

        Assert.Equal(new LauncherSettings().Language, reloaded.Language);
        Assert.Equal(new LauncherSettings().ProxyMode, reloaded.ProxyMode);
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsFileCannotBeOpened_FallsBackToDefaults()
    {
        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");
        await using var locked = new FileStream(
            settingsPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
        var service = new LauncherSettingsService( TestDataRoot.ForFile(settingsPath) );

        var reloaded = await service.ReadAsync();

        Assert.Equal(new LauncherSettings().Language, reloaded.Language);
    }

    [Fact]
    public async Task ReadAsync_WithoutASettingsFile_OnAPrereleaseBuild_DefaultsToTheBetaChannel()
    {
        // 首次运行（或设置文件损坏后回退）落盘的默认值里，更新渠道来自注入的构建标识；
        // settings.json 一旦由这个默认值写下，用户就会一直跟着那个渠道更新。
        var missingPath = Path.Combine(tempDir, "beta-settings.json");
        var service = new LauncherSettingsService(
            TestDataRoot.ForFile(missingPath),
            buildIdentity: new LauncherBuildIdentity("1.1.0-beta.8", "abc1234", "2026-09-27 17:06", "Release"));

        var settings = await service.ReadAsync();

        Assert.Equal(UpdateChannels.Beta, settings.UpdateChannel);
    }

    [Fact]
    public async Task ReadAsync_WithoutASettingsFile_OnAStableBuild_KeepsTheStableChannel()
    {
        var missingPath = Path.Combine(tempDir, "stable-settings.json");
        var service = new LauncherSettingsService(
            TestDataRoot.ForFile(missingPath),
            buildIdentity: new LauncherBuildIdentity("1.1.0", "abc1234", "2026-09-27 17:06", "Release"));

        var settings = await service.ReadAsync();

        Assert.Equal(UpdateChannels.Stable, settings.UpdateChannel);
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsFileIsMalformed_LogsTheRecoveryBeforeApplyingDefaults()
    {
        // 回退到默认值是可恢复路径，但必须留下一条 Error：否则用户报「设置被重置」时
        // unified.log 里没有任何线索。
        await File.WriteAllTextAsync(settingsPath, "{");
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath), diagnostics);

        var reloaded = await service.ReadAsync();

        Assert.Equal(new LauncherSettings().Language, reloaded.Language);
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    public async Task ReadAsync_WhenRootIsNotAnObject_FallsBackToDefaultsAndBacksUpTheFile(string json)
    {
        // 根为 null／数组／标量时 TryGetProperty 会抛 InvalidOperationException，异常曾一路
        // 逃到 ShellLifecycle 的刷新兜底，让设置与游戏状态在修文件前不可用。
        await File.WriteAllTextAsync(settingsPath, json);
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath), diagnostics);

        var settings = await service.ReadAsync();

        Assert.Equal(LauncherLanguages.Auto, settings.Language);
        Assert.Equal(LaunchCheckModes.LocalManifest, settings.LaunchCheckMode);
        Assert.Equal("", settings.GamePath);
        Assert.Equal(json, await File.ReadAllTextAsync(backupPath));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
        Assert.Contains("root is", entry.Message!);
    }

    [Fact]
    public async Task ReadAsync_WhenThemeColorPaletteIsNull_KeepsOtherFieldsAndYieldsEmptyPalette()
    {
        // DeepClone 的 [.. other.ThemeColorPalette] 先于 NormalizeSettings 的 ?? [] 执行：
        // null 必须更早兜底，否则整份读取会以 ArgumentNullException 结束。
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "gamePath": "D:\\Games\\BlueArchive_JP",
              "themeMode": "dark",
              "resourcePanelUid": "UID123",
              "themeColorPalette": null
            }
            """);
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var settings = await service.ReadAsync();

        Assert.Equal(@"D:\Games\BlueArchive_JP", settings.GamePath);
        Assert.Equal(ThemeModes.Dark, settings.ThemeMode);
        Assert.Equal("UID123", settings.ResourcePanelUid);
        Assert.Empty(settings.ThemeColorPalette);
        Assert.Equal(0, settings.SelectedThemeColorPaletteIndex);
    }

    [Fact]
    public async Task ReadAsync_WhenOneFieldHasTheWrongType_DegradesOnlyThatField()
    {
        // 单字段类型错误曾被当成 JsonException 整份回默认，静默丢掉游戏路径、主题与 UID。
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "gamePath": "D:\\Games\\BlueArchive_JP",
              "themeMode": "dark",
              "resourcePanelUid": "UID123",
              "enableHttp2": "true"
            }
            """);
        var diagnostics = new RecordingDiagnostics();
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath), diagnostics);

        var settings = await service.ReadAsync();

        Assert.True(settings.EnableHttp2);
        Assert.Equal(@"D:\Games\BlueArchive_JP", settings.GamePath);
        Assert.Equal(ThemeModes.Dark, settings.ThemeMode);
        Assert.Equal("UID123", settings.ResourcePanelUid);
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
        Assert.Contains("enableHttp2", entry.Message!);
    }

    [Fact]
    public async Task ReadAsync_WhenTheFileHadToBeRecovered_BacksUpTheOriginal()
    {
        const string original = """{"gamePath":"D:\\Games","enableHttp2":"true"}""";
        await File.WriteAllTextAsync(settingsPath, original);
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        await service.ReadAsync();

        Assert.Equal(original, await File.ReadAllTextAsync(backupPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsFileIsMalformed_BacksUpTheOriginal()
    {
        await File.WriteAllTextAsync(settingsPath, "{");
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        await service.ReadAsync();

        Assert.Equal("{", await File.ReadAllTextAsync(backupPath));
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsAreValid_DoesNotCreateABackup()
    {
        var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));
        await service.SaveAsync(new LauncherSettings { GamePath = @"D:\Games" });

        await service.ReadAsync();

        Assert.False(File.Exists(backupPath));
    }

    [Theory]
    [InlineData("LocalManifest", LaunchCheckModes.LocalManifest)]
    [InlineData("RemoteManifest", LaunchCheckModes.RemoteManifest)]
    [InlineData("None", LaunchCheckModes.None)]
    public async Task ReadAsync_WhenLegacyPascalCaseLaunchCheckModeIsPresent_NormalizesToCanonicalCode(
        string legacyValue,
        string expected)
    {
        await File.WriteAllTextAsync(settingsPath, $$"""{"LaunchCheckMode":"{{legacyValue}}"}""");
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var settings = await service.ReadAsync();

        Assert.Equal(expected, settings.LaunchCheckMode);
    }

    [Theory]
    [InlineData(GameRuntimeRunners.Umu)]
    [InlineData(GameRuntimeRunners.Wine)]
    public async Task SaveAsync_WhenGameRuntimeRunnerIsUmuOrWine_PreservesRunner(string runner)
    {
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));
        var settings = new LauncherSettings();
        settings.GameRuntime.Runner = runner;

        var saved = await service.SaveAsync(settings);
        var reloaded = await service.ReadAsync();

        Assert.Equal(runner, saved.GameRuntime.Runner);
        Assert.Equal(runner, reloaded.GameRuntime.Runner);
    }

    [Fact]
    public async Task ReadAsync_WhenNestedObjectOrArrayElementHasWrongType_DegradesOnlyTopLevelProperty()
    {
        await File.WriteAllTextAsync(
            settingsPath,
            """
            {
              "gamePath": "D:\\Games\\BlueArchive_JP",
              "gameRuntime": { "runner": 123 },
              "themeColorPalette": [456]
            }
            """);
        var diagnostics = new RecordingDiagnostics();
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath), diagnostics);

        var settings = await service.ReadAsync();

        Assert.Equal(@"D:\Games\BlueArchive_JP", settings.GamePath);
        Assert.Equal(GameRuntimeRunners.Auto, settings.GameRuntime.Runner);
        Assert.Empty(settings.ThemeColorPalette);
        Assert.True(File.Exists(backupPath));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Contains("gameRuntime", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("themeColorPalette", entry.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WhenBackupDestinationIsBlockedByDirectory_StillRecoversDefaults()
    {
        Directory.CreateDirectory(backupPath);
        await File.WriteAllTextAsync(settingsPath, "{");
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var settings = await service.ReadAsync();

        Assert.Equal(LauncherLanguages.Auto, settings.Language);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
    }

    [Theory]
    [InlineData(ThemeColorVariants.TonalSpot, ThemeColorVariants.TonalSpot)]
    [InlineData(ThemeColorVariants.Vibrant, ThemeColorVariants.Vibrant)]
    [InlineData(ThemeColorVariants.Expressive, ThemeColorVariants.Expressive)]
    [InlineData(ThemeColorVariants.Fidelity, ThemeColorVariants.Fidelity)]
    [InlineData(ThemeColorVariants.Content, ThemeColorVariants.Content)]
    [InlineData(ThemeColorVariants.Monochrome, ThemeColorVariants.Monochrome)]
    [InlineData(ThemeColorVariants.Neutral, ThemeColorVariants.Neutral)]
    [InlineData(ThemeColorVariants.Rainbow, ThemeColorVariants.Rainbow)]
    [InlineData("unknown-variant", ThemeColorVariants.TonalSpot)]
    public async Task SaveAsync_NormalizesAllThemeColorVariants(string input, string expected)
    {
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var saved = await service.SaveAsync(new LauncherSettings { ThemeColorVariant = input });

        Assert.Equal(expected, saved.ThemeColorVariant);
    }

    [Theory]
    [InlineData(LogLevels.Verbose, LogLevels.Verbose)]
    [InlineData(LogLevels.Debug, LogLevels.Debug)]
    [InlineData(LogLevels.Information, LogLevels.Information)]
    [InlineData(LogLevels.Warning, LogLevels.Warning)]
    [InlineData(LogLevels.Error, LogLevels.Error)]
    [InlineData(LogLevels.Fatal, LogLevels.Fatal)]
    [InlineData("unknown-level", LogLevels.Information)]
    public async Task SaveAsync_NormalizesAllLogLevels(string input, string expected)
    {
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var saved = await service.SaveAsync(new LauncherSettings { LogLevel = input });

        Assert.Equal(expected, saved.LogLevel);
    }

    [Fact]
    public async Task SaveAsync_NormalizesUpdateChannelBackgroundFitUidSourceAndEdgeValues()
    {
        using var service = new LauncherSettingsService(TestDataRoot.ForFile(settingsPath));

        var valid = await service.SaveAsync(new LauncherSettings
        {
            UpdateChannel = UpdateChannels.Beta,
            BackgroundFit = BackgroundFits.Uniform,
            ResourcePanelUidSource = ResourcePanelUidSources.Custom,
            ThemeColorPalette = ["#112233", "#445566"],
            SelectedThemeColorPaletteIndex = -1,
            CustomThemeColor = "   ",
            BackgroundFillColor = "#GGGGGG",
            ResourcePanelUid = null!,
            WindowWidth = double.NaN,
            WindowHeight = double.PositiveInfinity
        });

        Assert.Equal(UpdateChannels.Beta, valid.UpdateChannel);
        Assert.Equal(BackgroundFits.Uniform, valid.BackgroundFit);
        Assert.Equal(ResourcePanelUidSources.Custom, valid.ResourcePanelUidSource);
        Assert.Equal(0, valid.SelectedThemeColorPaletteIndex);
        Assert.Equal(LauncherConstants.DefaultThemeColor, valid.CustomThemeColor);
        Assert.Equal(LauncherConstants.DefaultThemeColor, valid.BackgroundFillColor);
        Assert.Equal("", valid.ResourcePanelUid);
        Assert.Null(valid.WindowWidth);
        Assert.Null(valid.WindowHeight);

        var invalid = await service.SaveAsync(new LauncherSettings
        {
            UpdateChannel = "invalid",
            BackgroundFit = "invalid",
            ResourcePanelUidSource = "invalid",
            CustomThemeColor = "#FFZZZZZZ"
        });

        Assert.Equal(UpdateChannels.Stable, invalid.UpdateChannel);
        Assert.Equal(BackgroundFits.UniformToFill, invalid.BackgroundFit);
        Assert.Equal(ResourcePanelUidSources.Auto, invalid.ResourcePanelUidSource);
        Assert.Equal(LauncherConstants.DefaultThemeColor, invalid.CustomThemeColor);
    }

    [Fact]
    public void Constructor_WhenDataRootIsNull_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new LauncherSettingsService(null!));
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }
}
