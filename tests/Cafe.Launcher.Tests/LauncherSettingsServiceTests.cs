using System.Text.Json;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class LauncherSettingsServiceTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly string settingsPath;
    private readonly string backupPath;

    public LauncherSettingsServiceTests()
    {
        settingsPath = Path.Combine(tempDir, "settings.json");
        backupPath = Path.Combine(tempDir, LauncherPaths.LauncherSettingsBackupFileName);
    }

    [Fact]
    public async Task BackgroundVideoMuted_RoundTripsWithoutLosingVolumeAndOldJsonRemainsAudible()
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings { BackgroundVideoVolume = 35, BackgroundVideoMuted = true });
        var saved = await service.ReadAsync();
        Assert.True(saved.BackgroundVideoMuted);
        Assert.Equal(35, saved.BackgroundVideoVolume);

        var legacy = await ReadFromJsonAsync("""{"backgroundVideoVolume":35}""");
        Assert.False(legacy.BackgroundVideoMuted);
        Assert.Equal(35, legacy.BackgroundVideoVolume);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(35, 35)]
    [InlineData(101, 100)]
    public async Task BackgroundVideoVolume_RoundTripsWithClampingAndOldJsonDefaultsToMuted(int value, int expected)
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings { BackgroundVideoVolume = value });
        Assert.Equal(expected, (await service.ReadAsync()).BackgroundVideoVolume);
        Assert.Equal(0, (await ReadFromJsonAsync("""{"language":"ja"}""")).BackgroundVideoVolume);
    }

    [Fact]
    public void LauncherSettings_DefaultsAndSerializationOrder_MatchContract()
    {
        var defaults = new LauncherSettings();
        Assert.Equal(MotionModes.System, defaults.MotionMode);
        Assert.Equal(StatusDetailModes.Compact, defaults.StatusDetailMode);
        Assert.True(defaults.EnableHttp2);
        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, defaults.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, defaults.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, defaults.NeutralColorStrategy);

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(defaults));
        var propertyNames = document.RootElement.EnumerateObject().Select(property => property.Name).ToList();
        Assert.True(propertyNames.IndexOf("updateChannel") < propertyNames.IndexOf("logLevel"));
        Assert.True(propertyNames.IndexOf("resourcePanelUidSource") < propertyNames.IndexOf("statusDetailMode"));
        Assert.Equal("acceptedAgreementVersion", propertyNames[^1]);
    }

    [Fact]
    public async Task BooleanAndScalarSettings_RoundTripAndMissingLegacyFieldsKeepDefaults()
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings
        {
            EnableHttp2 = false,
            AllowBlockedNetworkAddresses = true,
            EnableStartupUpdateCheck = false,
            AfterLaunchBehavior = AfterLaunchBehaviors.KeepOpen,
            MotionMode = MotionModes.Reduced,
            ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.Wu,
            ThemeColorVariant = ThemeColorVariants.Expressive,
            NeutralColorStrategy = NeutralColorStrategies.SeedFollowing
        });

        var readBack = await service.ReadAsync();
        Assert.False(readBack.EnableHttp2);
        Assert.True(readBack.AllowBlockedNetworkAddresses);
        Assert.False(readBack.EnableStartupUpdateCheck);
        Assert.Equal(AfterLaunchBehaviors.KeepOpen, readBack.AfterLaunchBehavior);
        Assert.Equal(MotionModes.Reduced, readBack.MotionMode);
        Assert.Equal(ThemeColorExtractionAlgorithms.Wu, readBack.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.Expressive, readBack.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.SeedFollowing, readBack.NeutralColorStrategy);

        var legacy = await ReadFromJsonAsync("""{"language":"ja"}""");
        Assert.True(legacy.EnableHttp2);
        Assert.False(legacy.AllowBlockedNetworkAddresses);
        Assert.True(legacy.EnableStartupUpdateCheck);
        Assert.Equal(AfterLaunchBehaviors.Minimize, legacy.AfterLaunchBehavior);
        Assert.Equal(MotionModes.System, legacy.MotionMode);
        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, legacy.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, legacy.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, legacy.NeutralColorStrategy);

        var normalized = await ReadFromJsonAsync(
            """{"afterLaunchBehavior":"invalid","motionMode":"invalid","themeColorExtractionAlgorithm":"bogus","themeColorVariant":"bogus","neutralColorStrategy":"bogus"}""");
        Assert.Equal(AfterLaunchBehaviors.Minimize, normalized.AfterLaunchBehavior);
        Assert.Equal(MotionModes.System, normalized.MotionMode);
        Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, normalized.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.TonalSpot, normalized.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.BrandBlue, normalized.NeutralColorStrategy);
    }

    [Fact]
    public async Task Language_RoundTripsAllSupportedValuesAndInvalidFallsBackToAuto()
    {
        using var service = CreateService();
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

        Assert.Equal(LauncherLanguages.Auto, (await ReadFromJsonAsync("""{"language":"invalid"}""")).Language);
    }

    [Fact]
    public async Task ReadAsync_WhenFileMissing_ReturnsDefaults()
    {
        using var service = CreateService();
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
        var expectedGroup = CultureInfo.CurrentUICulture.Name is
            "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG" or "zh-Hans" or "zh-Hant"
            ? PatchUrlGroups.Cafe
            : PatchUrlGroups.Official;
        Assert.Equal(expectedGroup, settings.PatchUrlGroup);
        Assert.Equal("", settings.CustomBackgroundPath);
        Assert.Equal(BackgroundSources.Bundled, settings.BackgroundSource);
        Assert.Equal("", settings.ResourcePanelUid);
    }

    [Fact]
    public async Task ReadAsync_WhenLegacyOrRemovedFieldsExist_PreservesCompatibleValues()
    {
        var legacy = await ReadFromJsonAsync("""{"GamePath":"D:\\Games","LaunchCheckMode":"RemoteManifest"}""");
        Assert.Equal(@"D:\Games", legacy.GamePath);
        Assert.Equal(LaunchCheckModes.RemoteManifest, legacy.LaunchCheckMode);

        var withRemoved = await ReadFromJsonAsync("""{"hasCompletedFirstLaunchWizard":true,"resourcePanelUid":"LEGACY-COMPAT-UID"}""");
        Assert.Equal("LEGACY-COMPAT-UID", withRemoved.ResourcePanelUid);
    }

    [Fact]
    public async Task ReadAsync_WhenValuesInvalid_NormalizesToDefaults()
    {
        var settings = await ReadFromJsonAsync("""
            {
              "gamePath": null, "launchCheckMode": "invalid", "proxyMode": "invalid",
              "closeBehavior": "invalid", "language": "invalid", "themeMode": "invalid",
              "themeColorMode": "invalid", "customThemeColor": "invalid",
              "themeColorPalette": ["#ff112233", "invalid", "#445566"],
              "selectedThemeColorPaletteIndex": 99, "downloadSpeedLimit": "invalid",
              "toastNotificationsEnabled": false, "showRemoteContentCard": false,
              "windowWidth": 0, "windowHeight": -1, "patchUrlGroup": "invalid",
              "backgroundSource": "invalid", "resourcePanelUid": "  UID123  ",
              "statusDetailMode": "detailed"
            }
            """);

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
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings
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
        });

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var root = document.RootElement;
        Assert.Equal(ThemeColorModes.Custom, root.GetProperty("themeColorMode").GetString());
        Assert.Equal("#FF336699", root.GetProperty("customThemeColor").GetString());
        Assert.Equal(["#FF112233", "#FF445566"], root.GetProperty("themeColorPalette").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(1, root.GetProperty("selectedThemeColorPaletteIndex").GetInt32());
        Assert.False(root.TryGetProperty("toastNotificationsEnabled", out _));
        Assert.True(root.GetProperty("rememberWindowPositionAndSize").GetBoolean());
        Assert.Equal(120, root.GetProperty("windowPositionX").GetInt32());
        Assert.Equal(240, root.GetProperty("windowPositionY").GetInt32());
        Assert.Equal(1400, root.GetProperty("windowWidth").GetDouble());
        Assert.Equal(820, root.GetProperty("windowHeight").GetDouble());
        Assert.Equal(tempDir, root.GetProperty("customBackgroundPath").GetString());
        Assert.Equal(BackgroundFits.Fill, root.GetProperty("backgroundFit").GetString());
        Assert.Equal("#FF112233", root.GetProperty("backgroundFillColor").GetString());
        Assert.Equal("UID123", root.GetProperty("resourcePanelUid").GetString());

        var expectedPropertyNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "gamePath", "launchCheckMode", "proxyMode", "closeBehavior", "afterLaunchBehavior",
            "language", "themeMode", "motionMode", "themeColorMode", "themeColorExtractionAlgorithm",
            "themeColorVariant", "neutralColorStrategy", "customThemeColor", "themeColorPalette",
            "selectedThemeColorPaletteIndex", "downloadSpeedLimit", "enableHttp2",
            "allowBlockedNetworkAddresses", "enableStartupUpdateCheck", "showRemoteContentCard",
            "rememberWindowPositionAndSize", "windowPositionX", "windowPositionY", "windowWidth",
            "windowHeight", "patchUrlGroup", "customBackgroundPath", "backgroundSource",
            "backgroundFit", "backgroundFillColor", "backgroundVideoVolume", "backgroundVideoMuted",
            "resourcePanelUid", "resourcePanelUidSource", "gameRuntime", "statusDetailMode",
            "updateChannel", "logLevel", "acceptedAgreementVersion"
        };
        Assert.True(expectedPropertyNames.SetEquals(root.EnumerateObject().Select(p => p.Name)));
        Assert.False(File.Exists($"{settingsPath}.tmp"));
    }

    [Fact]
    public async Task SaveAsync_WhenCalledConcurrently_LeavesOneCompleteSettingsDocument()
    {
        using var service = CreateService();
        await Task.WhenAll(Enumerable.Range(0, 32).Select(index => service.SaveAsync(new LauncherSettings
        {
            GamePath = $@"D:\Games\{index}",
            ResourcePanelUid = $"UID{index}"
        })));

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var gamePath = document.RootElement.GetProperty("gamePath").GetString();
        var uid = document.RootElement.GetProperty("resourcePanelUid").GetString();
        Assert.NotNull(gamePath);
        Assert.NotNull(uid);
        Assert.Equal(gamePath!["D:\\Games\\".Length..], uid!["UID".Length..]);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
    }

    [Fact]
    public async Task GameRuntimeSettings_RoundTripAndRecoverFromMissingOrNull()
    {
        using var service = CreateService();
        var settings = new LauncherSettings();
        settings.GameRuntime.Runner = "not-a-runner";
        settings.GameRuntime.RunnerPath = "  /usr/bin/umu-run  ";
        settings.GameRuntime.PrefixPath = "   ";
        await service.SaveAsync(settings);

        var reloaded = await CreateService().ReadAsync();
        Assert.Equal(GameRuntimeRunners.Auto, reloaded.GameRuntime.Runner);
        Assert.Equal("/usr/bin/umu-run", reloaded.GameRuntime.RunnerPath);
        Assert.Null(reloaded.GameRuntime.PrefixPath);

        await service.SaveAsync(new LauncherSettings());
        var defaults = await CreateService().ReadAsync();
        Assert.Equal(GameRuntimeRunners.Auto, defaults.GameRuntime.Runner);
        Assert.Null(defaults.GameRuntime.RunnerPath);
        Assert.Null(defaults.GameRuntime.PrefixPath);
        Assert.Null(defaults.GameRuntime.ProtonPath);

        var fromNull = await ReadFromJsonAsync("""{"gameRuntime":null}""");
        Assert.NotNull(fromNull.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, fromNull.GameRuntime.Runner);
        Assert.Null(fromNull.GameRuntime.RunnerPath);
        Assert.Null(fromNull.GameRuntime.PrefixPath);
        Assert.Null(fromNull.GameRuntime.ProtonPath);
    }

    [Fact]
    public void DeepClone_WhenGameRuntimeOrPaletteIsNull_ProducesSafeDefaults()
    {
        var nullRuntime = JsonSerializer.Deserialize<LauncherSettings>("""{"gameRuntime":null}""")!;
        Assert.Null(nullRuntime.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, nullRuntime.DeepClone().GameRuntime.Runner);

        var nullPalette = JsonSerializer.Deserialize<LauncherSettings>("""{"themeColorPalette":null}""")!;
        Assert.Null(nullPalette.ThemeColorPalette);
        Assert.Empty(nullPalette.DeepClone().ThemeColorPalette);
    }

    [Theory]
    [InlineData(true, GameRuntimeRunners.Auto)]
    [InlineData(false, GameRuntimeRunners.Native)]
    public async Task ReadAsync_WhenNativeRunnerConfigured_NormalizesByPlatform(bool isLinux, string expectedRunner)
    {
        await File.WriteAllTextAsync(settingsPath, """{"gameRuntime":{"runner":"native"}}""");
        using var service = CreateService(isLinuxPlatform: () => isLinux);
        Assert.Equal(expectedRunner, (await service.ReadAsync()).GameRuntime.Runner);
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsFileIsMalformedOrLocked_RecoversLogsAndBacksUp()
    {
        await File.WriteAllTextAsync(settingsPath, "{");
        var diagnostics = new RecordingDiagnostics();
        using (var service = CreateService(diagnostics))
        {
            var reloaded = await service.ReadAsync();
            Assert.Equal(new LauncherSettings().Language, reloaded.Language);
            Assert.Equal(new LauncherSettings().ProxyMode, reloaded.ProxyMode);
            Assert.Equal("Settings", Assert.Single(diagnostics.Errors).Title);
            Assert.Equal("{", await File.ReadAllTextAsync(backupPath));
        }

        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");
        await using var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(new LauncherSettings().Language, (await CreateService().ReadAsync()).Language);
    }

    [Theory]
    [InlineData("1.1.0-beta.8", UpdateChannels.Beta)]
    [InlineData("1.1.0", UpdateChannels.Stable)]
    public async Task ReadAsync_WithoutSettingsFile_DerivesUpdateChannelFromBuildIdentity(string version, string expectedChannel)
    {
        var missingPath = Path.Combine(tempDir, $"{version}-settings.json");
        using var service = new LauncherSettingsService(
            TestDataRoot.ForFile(missingPath),
            buildIdentity: new LauncherBuildIdentity(version, "abc1234", "2026-09-27 17:06", "Release"));

        Assert.Equal(expectedChannel, (await service.ReadAsync()).UpdateChannel);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    public async Task ReadAsync_WhenRootIsNotAnObject_FallsBackToDefaultsAndBacksUpTheFile(string json)
    {
        var diagnostics = new RecordingDiagnostics();
        var settings = await ReadFromJsonAsync(json, diagnostics);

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
        var settings = await ReadFromJsonAsync(
            """{"gamePath":"D:\\Games\\BlueArchive_JP","themeMode":"dark","resourcePanelUid":"UID123","themeColorPalette":null}""");

        Assert.Equal(@"D:\Games\BlueArchive_JP", settings.GamePath);
        Assert.Equal(ThemeModes.Dark, settings.ThemeMode);
        Assert.Equal("UID123", settings.ResourcePanelUid);
        Assert.Empty(settings.ThemeColorPalette);
        Assert.Equal(0, settings.SelectedThemeColorPaletteIndex);
    }

    [Fact]
    public async Task ReadAsync_WhenOneFieldHasTheWrongType_DegradesOnlyThatFieldAndBacksUp()
    {
        const string original = """{"gamePath":"D:\\Games\\BlueArchive_JP","themeMode":"dark","resourcePanelUid":"UID123","enableHttp2":"true"}""";
        var diagnostics = new RecordingDiagnostics();
        var settings = await ReadFromJsonAsync(original, diagnostics);

        Assert.True(settings.EnableHttp2);
        Assert.Equal(@"D:\Games\BlueArchive_JP", settings.GamePath);
        Assert.Equal(ThemeModes.Dark, settings.ThemeMode);
        Assert.Equal("UID123", settings.ResourcePanelUid);
        Assert.Equal(original, await File.ReadAllTextAsync(backupPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
        Assert.Contains("enableHttp2", entry.Message!);
    }

    [Fact]
    public async Task ReadAsync_WhenSettingsAreValid_DoesNotCreateABackup()
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings { GamePath = @"D:\Games" });
        await service.ReadAsync();
        Assert.False(File.Exists(backupPath));
    }

    [Theory]
    [InlineData("LocalManifest", LaunchCheckModes.LocalManifest)]
    [InlineData("RemoteManifest", LaunchCheckModes.RemoteManifest)]
    [InlineData("None", LaunchCheckModes.None)]
    public async Task ReadAsync_WhenLegacyPascalCaseLaunchCheckModeIsPresent_NormalizesToCanonicalCode(string legacyValue, string expected) =>
        Assert.Equal(expected, (await ReadFromJsonAsync($$"""{"LaunchCheckMode":"{{legacyValue}}"}""")).LaunchCheckMode);

    [Theory]
    [InlineData(GameRuntimeRunners.Umu)]
    [InlineData(GameRuntimeRunners.Wine)]
    public async Task SaveAsync_WhenGameRuntimeRunnerIsUmuOrWine_PreservesRunner(string runner)
    {
        using var service = CreateService();
        var settings = new LauncherSettings();
        settings.GameRuntime.Runner = runner;

        var saved = await service.SaveAsync(settings);
        Assert.Equal(runner, saved.GameRuntime.Runner);
        Assert.Equal(runner, (await service.ReadAsync()).GameRuntime.Runner);
    }

    [Fact]
    public async Task ReadAsync_WhenNestedObjectOrArrayElementHasWrongType_DegradesOnlyTopLevelProperty()
    {
        var diagnostics = new RecordingDiagnostics();
        var settings = await ReadFromJsonAsync(
            """{"gamePath":"D:\\Games\\BlueArchive_JP","gameRuntime":{"runner":123},"themeColorPalette":[456]}""",
            diagnostics);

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
        Assert.Equal(LauncherLanguages.Auto, (await ReadFromJsonAsync("{")).Language);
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
        using var service = CreateService();
        Assert.Equal(expected, (await service.SaveAsync(new LauncherSettings { ThemeColorVariant = input })).ThemeColorVariant);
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
        using var service = CreateService();
        Assert.Equal(expected, (await service.SaveAsync(new LauncherSettings { LogLevel = input })).LogLevel);
    }

    [Fact]
    public async Task SaveAsync_NormalizesUpdateChannelBackgroundFitUidSourceAndEdgeValues()
    {
        using var service = CreateService();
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
    public void Constructor_WhenDataRootIsNull_ThrowsArgumentNullException() =>
        Assert.Throws<ArgumentNullException>(() => new LauncherSettingsService(null!));

    private LauncherSettingsService CreateService(
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isLinuxPlatform = null) =>
        new(TestDataRoot.ForFile(settingsPath), diagnostics, isLinuxPlatform: isLinuxPlatform);

    private async Task<LauncherSettings> ReadFromJsonAsync(string json, ILauncherDiagnostics? diagnostics = null)
    {
        await File.WriteAllTextAsync(settingsPath, json);
        using var service = CreateService(diagnostics);
        return await service.ReadAsync();
    }

    public void Dispose() => tempDir.Dispose();
}
