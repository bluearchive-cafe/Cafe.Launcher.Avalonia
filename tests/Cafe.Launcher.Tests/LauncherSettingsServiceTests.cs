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
    private readonly LauncherDataRoot dataRoot;
    private readonly string settingsPath;
    private readonly string backupPath;
    private readonly string gameSettingsPath;
    private readonly string gameBackupPath;

    public LauncherSettingsServiceTests()
    {
        dataRoot = tempDir.DataRoot;
        settingsPath = dataRoot.SettingsPath;
        backupPath = dataRoot.SettingsBackupPath;
        gameSettingsPath = dataRoot.GameSettingsPath;
        gameBackupPath = dataRoot.GameSettingsBackupPath;
    }

    [Fact]
    public async Task BackgroundVideo_MutedAndClampedVolume_RoundTripWithDefaults()
    {
        var muted = await SaveAndReadAsync(new LauncherSettings { BackgroundVideoVolume = 35, BackgroundVideoMuted = true });
        Assert.Equal((true, 35), (muted.BackgroundVideoMuted, muted.BackgroundVideoVolume));

        var partial = await ReadFromGlobalJsonAsync("""{"schemaVersion":1,"background":{"videoVolume":35}}""");
        Assert.Equal((false, 35), (partial.BackgroundVideoMuted, partial.BackgroundVideoVolume));

        foreach (var (input, expected) in new[] { (-1, 0), (35, 35), (101, 100) })
        {
            Assert.Equal(expected, (await SaveAndReadAsync(new LauncherSettings { BackgroundVideoVolume = input })).BackgroundVideoVolume);
        }

        Assert.Equal(0, (await ReadFromGlobalJsonAsync("""{"schemaVersion":1,"general":{"language":"ja"}}""")).BackgroundVideoVolume);
    }

    [Fact]
    public async Task DefaultsAndMissingFiles_MatchContract()
    {
        var d = new LauncherSettings();
        Assert.Equal(
            (MotionModes.System, StatusDetailModes.Compact, true, ThemeColorExtractionAlgorithms.CelebiScore, ThemeColorVariants.TonalSpot, NeutralColorStrategies.BrandBlue),
            (d.MotionMode, d.StatusDetailMode, d.EnableHttp2, d.ThemeColorExtractionAlgorithm, d.ThemeColorVariant, d.NeutralColorStrategy));

        var s = await ReadFreshAsync();
        var expectedGroup = CultureInfo.CurrentUICulture.Name is "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG" or "zh-Hans" or "zh-Hant"
            ? PatchUrlGroups.Cafe : PatchUrlGroups.Official;
        Assert.Equal(("", LaunchCheckModes.LocalManifest, ProxyModes.Auto, CloseBehaviors.Minimize, LauncherLanguages.Auto, ThemeModes.System, MotionModes.System),
            (s.GamePath, s.LaunchCheckMode, s.ProxyMode, s.CloseBehavior, s.Language, s.ThemeMode, s.MotionMode));
        Assert.Equal((ThemeColorModes.Default, LauncherConstants.DefaultThemeColor, 0, DownloadSpeedLimits.Unlimited, expectedGroup, "", BackgroundSources.Bundled),
            (s.ThemeColorMode, s.CustomThemeColor, s.SelectedThemeColorPaletteIndex, s.DownloadSpeedLimit, s.PatchUrlGroup, s.CustomBackgroundPath, s.BackgroundSource));
        Assert.Equal((true, true, true, false, ""), (s.EnableHttp2, s.EnableStartupUpdateCheck, s.ShowRemoteContentCard, s.RememberWindowPositionAndSize, s.ResourcePanelUid));
        Assert.False(s.CloseBehaviorConfirmed);
        Assert.Empty(s.ThemeColorPalette);
        Assert.Equal(((int?)null, (int?)null, (double?)null, (double?)null), (s.WindowPositionX, s.WindowPositionY, s.WindowWidth, s.WindowHeight));
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.Custom, "1280", "720"),
            (s.GameWindowMode, s.GameWindowSizeMode, s.GameWindowWidth, s.GameWindowHeight));
    }

    [Fact]
    public async Task CloseBehaviorConfirmed_RoundTripsThroughGlobalSettings()
    {
        var saved = await SaveAndReadAsync(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Exit,
            CloseBehaviorConfirmed = true
        });

        Assert.Equal(CloseBehaviors.Exit, saved.CloseBehavior);
        Assert.True(saved.CloseBehaviorConfirmed);
    }

    [Fact]
    public async Task GameWindowSettings_RoundTripAsIntegersAndFallBackForInvalidValues()
    {
        var saved = await SaveAndReadAsync(new LauncherSettings
        {
            GameWindowMode = GameWindowModes.Windowed,
            GameWindowSizeMode = GameWindowSizeModes.FollowLauncher,
            GameWindowWidth = "1600",
            GameWindowHeight = "900"
        });
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.FollowLauncher, "1600", "900"),
            (saved.GameWindowMode, saved.GameWindowSizeMode, saved.GameWindowWidth, saved.GameWindowHeight));

        using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(gameSettingsPath)))
        {
            var window = doc.RootElement.GetProperty("window");
            Assert.Equal(JsonValueKind.Number, window.GetProperty("width").ValueKind);
            Assert.Equal(JsonValueKind.Number, window.GetProperty("height").ValueKind);
            Assert.Equal(1600, window.GetProperty("width").GetInt32());
            Assert.Equal(900, window.GetProperty("height").GetInt32());
        }

        var partial = await ReadFromGameJsonAsync("""{"schemaVersion":1,"gamePath":"D:\\Games"}""");
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.Custom, "1280", "720"),
            (partial.GameWindowMode, partial.GameWindowSizeMode, partial.GameWindowWidth, partial.GameWindowHeight));

        var invalidTypes = await ReadFromGameJsonAsync(
            """{"schemaVersion":1,"window":{"mode":"windowed","sizeMode":"invalid","width":null,"height":"not-an-int"}}""");
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.Custom, "1280", "720"),
            (invalidTypes.GameWindowMode, invalidTypes.GameWindowSizeMode, invalidTypes.GameWindowWidth, invalidTypes.GameWindowHeight));

        var invalidModes = await ReadFromGameJsonAsync("""{"schemaVersion":1,"window":{"mode":"bogus","sizeMode":"bogus"}}""");
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.Custom),
            (invalidModes.GameWindowMode, invalidModes.GameWindowSizeMode));
    }

    [Fact]
    public async Task MaintenanceNotifications_RoundTripsAndDefaultsTrue()
    {
        Assert.True((await ReadFreshAsync()).MaintenanceNotifications);
        var saved = await SaveAndReadAsync(new LauncherSettings { MaintenanceNotifications = false });
        Assert.False(saved.MaintenanceNotifications);
    }

    [Fact]
    public async Task InvalidWindowModesAndMinimizedOutsideWindows_FallBackToWindowed()
    {
        Assert.Equal(
            GameWindowModes.Windowed,
            (await ReadFromGameJsonAsync("""{"schemaVersion":1,"window":{"mode":"minimized"}}""", isWindowsPlatform: () => false)).GameWindowMode);

        using var nonWindows = CreateService(isLinuxPlatform: () => true, isWindowsPlatform: () => false);
        foreach (var mode in new[] { "maximized", GameWindowModes.Minimized })
        {
            var settings = await nonWindows.ReadAsync();
            settings.GameWindowMode = mode;
            var saved = await nonWindows.SaveAsync(settings);
            Assert.Equal(GameWindowModes.Windowed, saved.GameWindowMode);
        }

        var kept = await nonWindows.SaveAsync(new LauncherSettings { GameWindowMode = GameWindowModes.Windowed });
        Assert.Equal(GameWindowModes.Windowed, kept.GameWindowMode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FullscreenMode_RoundTripsOnBothPlatforms(bool isWindows)
    {
        using var service = CreateService(isLinuxPlatform: () => !isWindows, isWindowsPlatform: () => isWindows);
        var settings = await service.ReadAsync();
        settings.GameWindowMode = GameWindowModes.Fullscreen;
        Assert.Equal(GameWindowModes.Fullscreen, (await service.SaveAsync(settings)).GameWindowMode);
        Assert.Equal(GameWindowModes.Fullscreen, (await service.ReadAsync()).GameWindowMode);
    }

    [Theory]
    [InlineData("100", "99999", "640", "4320")]
    [InlineData("-5", "10", "640", "360")]
    [InlineData("1920", "1080", "1920", "1080")]
    public async Task GameWindowDimensions_NormalizeAndClampOnRead(string widthJson, string heightJson, string expectedWidth, string expectedHeight)
    {
        var settings = await ReadFromGameJsonAsync($$$"""{"schemaVersion":1,"window":{"width":{{{widthJson}}},"height":{{{heightJson}}}}}""");

        Assert.Equal((expectedWidth, expectedHeight), (settings.GameWindowWidth, settings.GameWindowHeight));
    }

    [Fact]
    public async Task BooleanScalarAndLanguageSettings_RoundTripAndNormalizeInvalidValues()
    {
        var readBack = await SaveAndReadAsync(new LauncherSettings
        {
            EnableHttp2 = false, AllowBlockedNetworkAddresses = true, EnableStartupUpdateCheck = false,
            AfterLaunchBehavior = AfterLaunchBehaviors.KeepOpen, MotionMode = MotionModes.Reduced,
            ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.Wu, ThemeColorVariant = ThemeColorVariants.Expressive,
            NeutralColorStrategy = NeutralColorStrategies.SeedFollowing
        });
        Assert.Equal((false, true, false), (readBack.EnableHttp2, readBack.AllowBlockedNetworkAddresses, readBack.EnableStartupUpdateCheck));
        Assert.Equal(
            (AfterLaunchBehaviors.KeepOpen, MotionModes.Reduced, ThemeColorExtractionAlgorithms.Wu, ThemeColorVariants.Expressive, NeutralColorStrategies.SeedFollowing),
            (readBack.AfterLaunchBehavior, readBack.MotionMode, readBack.ThemeColorExtractionAlgorithm, readBack.ThemeColorVariant, readBack.NeutralColorStrategy));

        var partial = await ReadFromGlobalJsonAsync("""{"schemaVersion":1,"general":{"language":"ja"}}""");
        Assert.Equal((true, false, true), (partial.EnableHttp2, partial.AllowBlockedNetworkAddresses, partial.EnableStartupUpdateCheck));
        AssertDefaultAppearanceEnums(partial);

        AssertDefaultAppearanceEnums(await ReadFromGlobalJsonAsync(
            """{"schemaVersion":1,"general":{"afterLaunchBehavior":"invalid"},"appearance":{"motionMode":"invalid","themeColorExtractionAlgorithm":"bogus","themeColorVariant":"bogus","neutralColorStrategy":"bogus"}}"""));

        using var service = CreateService();
        foreach (var lang in new[] { LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese })
        {
            await service.SaveAsync(new LauncherSettings { Language = lang });
            Assert.Equal(lang, (await service.ReadAsync()).Language);
        }

        Assert.Equal(LauncherLanguages.Auto, (await ReadFromGlobalJsonAsync("""{"schemaVersion":1,"general":{"language":"invalid"}}""")).Language);
    }

    [Fact]
    public async Task ReadAsync_WithInvalidValuesAcrossBothFiles_NormalizesAllFields()
    {
        await WriteGlobalJsonAsync("""
            {
              "schemaVersion": 1,
              "general": { "language": "invalid", "closeBehavior": "invalid", "showRemoteContentCard": false, "statusDetailMode": "detailed" },
              "appearance": { "themeMode": "invalid", "themeColorMode": "invalid", "customThemeColor": "invalid", "themeColorPalette": ["#ff112233", "invalid", "#445566"], "selectedThemeColorPaletteIndex": 99 },
              "background": { "source": "invalid" },
              "window": { "width": 0, "height": -1 },
              "network": { "proxyMode": "invalid", "downloadSpeedLimit": "invalid" }
            }
            """);
        await WriteGameJsonAsync("""
            {
              "schemaVersion": 1,
              "gamePath": null,
              "launchCheckMode": "invalid",
              "patchUrlGroup": "invalid",
              "resourcePanel": { "uid": "  UID123  " }
            }
            """);

        var s = await ReadFreshAsync();
        Assert.Equal(("", LaunchCheckModes.LocalManifest, ProxyModes.Auto, CloseBehaviors.Minimize, LauncherLanguages.Auto, ThemeModes.System, ThemeColorModes.Default),
            (s.GamePath, s.LaunchCheckMode, s.ProxyMode, s.CloseBehavior, s.Language, s.ThemeMode, s.ThemeColorMode));
        Assert.Equal((LauncherConstants.DefaultThemeColor, 0, DownloadSpeedLimits.Unlimited, false, PatchUrlGroups.Official, BackgroundSources.Bundled),
            (s.CustomThemeColor, s.SelectedThemeColorPaletteIndex, s.DownloadSpeedLimit, s.ShowRemoteContentCard, s.PatchUrlGroup, s.BackgroundSource));
        Assert.Equal(("UID123", StatusDetailModes.Compact, (double?)null, (double?)null), (s.ResourcePanelUid, s.StatusDetailMode, s.WindowWidth, s.WindowHeight));
        Assert.Equal(["#FF112233", "#FF445566"], s.ThemeColorPalette);
    }

    [Fact]
    public async Task SaveAsync_WritesGroupedGlobalAndGameDocumentsAndHandlesConcurrency()
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings
        {
            GamePath = @"D:\YostarGames\BlueArchive_JP", LaunchCheckMode = LaunchCheckModes.RemoteManifest, ProxyMode = ProxyModes.System,
            CloseBehavior = CloseBehaviors.Exit, Language = LauncherLanguages.Japanese, ThemeMode = ThemeModes.Dark, ThemeColorMode = ThemeColorModes.Custom,
            CustomThemeColor = "#FF336699", ThemeColorPalette = ["#FF112233", "#FF445566"], SelectedThemeColorPaletteIndex = 1,
            DownloadSpeedLimit = DownloadSpeedLimits.Speed10MBs, EnableStartupUpdateCheck = false, ShowRemoteContentCard = false,
            MaintenanceNotifications = false,
            RememberWindowPositionAndSize = true, WindowPositionX = 120, WindowPositionY = 240, WindowWidth = 1400, WindowHeight = 820,
            PatchUrlGroup = PatchUrlGroups.Cafe, CustomBackgroundPath = tempDir, BackgroundSource = BackgroundSources.Remote,
            BackgroundFit = BackgroundFits.Fill, BackgroundFillColor = "#FF112233", ResourcePanelUid = "UID123"
        });

        using (var globalDoc = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath)))
        {
            var root = globalDoc.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.False(root.GetProperty("general").GetProperty("maintenanceNotifications").GetBoolean());
            HashSet<string> expectedGlobalTop = new(StringComparer.Ordinal)
            {
                "schemaVersion", "general", "appearance", "background", "window", "network", "updates"
            };
            Assert.True(expectedGlobalTop.SetEquals(root.EnumerateObject().Select(p => p.Name)));

            var appearance = root.GetProperty("appearance");
            var window = root.GetProperty("window");
            var background = root.GetProperty("background");
            Assert.Equal(((string?)ThemeColorModes.Custom, (string?)"#FF336699", 1, true, 120, 240),
                (appearance.GetProperty("themeColorMode").GetString(), appearance.GetProperty("customThemeColor").GetString(),
                 appearance.GetProperty("selectedThemeColorPaletteIndex").GetInt32(), window.GetProperty("rememberPositionAndSize").GetBoolean(),
                 window.GetProperty("x").GetInt32(), window.GetProperty("y").GetInt32()));
            Assert.Equal((1400d, 820d, (string?)tempDir.Path, (string?)BackgroundFits.Fill, (string?)"#FF112233"),
                (window.GetProperty("width").GetDouble(), window.GetProperty("height").GetDouble(),
                 background.GetProperty("customPath").GetString(), background.GetProperty("fit").GetString(),
                 background.GetProperty("fillColor").GetString()));
            Assert.Equal(["#FF112233", "#FF445566"], appearance.GetProperty("themeColorPalette").EnumerateArray().Select(item => item.GetString()));
            Assert.False(File.Exists($"{settingsPath}.tmp"));
        }

        using (var gameDoc = JsonDocument.Parse(await File.ReadAllTextAsync(gameSettingsPath)))
        {
            var root = gameDoc.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            HashSet<string> expectedGameTop = new(StringComparer.Ordinal)
            {
                "schemaVersion", "gamePath", "launchCheckMode", "patchUrlGroup", "window", "resourcePanel", "runtime"
            };
            Assert.True(expectedGameTop.SetEquals(root.EnumerateObject().Select(p => p.Name)));
            Assert.Equal(@"D:\YostarGames\BlueArchive_JP", root.GetProperty("gamePath").GetString());
            Assert.Equal(LaunchCheckModes.RemoteManifest, root.GetProperty("launchCheckMode").GetString());
            Assert.Equal(PatchUrlGroups.Cafe, root.GetProperty("patchUrlGroup").GetString());
            Assert.Equal("UID123", root.GetProperty("resourcePanel").GetProperty("uid").GetString());
            Assert.False(File.Exists($"{gameSettingsPath}.tmp"));
        }

        await Task.WhenAll(Enumerable.Range(0, 32).Select(i => service.SaveAsync(new LauncherSettings { GamePath = $@"D:\Games\{i}", ResourcePanelUid = $"UID{i}" })));
        using var concurrentDoc = JsonDocument.Parse(await File.ReadAllTextAsync(gameSettingsPath));
        var gamePath = concurrentDoc.RootElement.GetProperty("gamePath").GetString();
        var uid = concurrentDoc.RootElement.GetProperty("resourcePanel").GetProperty("uid").GetString();
        Assert.NotNull(gamePath);
        Assert.NotNull(uid);
        Assert.Equal(gamePath!["D:\\Games\\".Length..], uid!["UID".Length..]);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task GameRuntimeSettings_RoundTripNormalizeDeepCloneAndPlatformRules()
    {
        using var service = CreateService();
        var settings = new LauncherSettings();
        settings.GameRuntime.Runner = "not-a-runner";
        settings.GameRuntime.RunnerPath = "  /usr/bin/umu-run  ";
        settings.GameRuntime.PrefixPath = "   ";
        await service.SaveAsync(settings);

        var reloaded = await ReadFreshAsync();
        Assert.Equal((GameRuntimeRunners.Auto, (string?)"/usr/bin/umu-run", (string?)null),
            (reloaded.GameRuntime.Runner, reloaded.GameRuntime.RunnerPath, reloaded.GameRuntime.PrefixPath));

        foreach (var runner in new[] { GameRuntimeRunners.Umu, GameRuntimeRunners.Wine })
        {
            var rSettings = new LauncherSettings();
            rSettings.GameRuntime.Runner = runner;
            Assert.Equal(runner, (await service.SaveAsync(rSettings)).GameRuntime.Runner);
            Assert.Equal(runner, (await service.ReadAsync()).GameRuntime.Runner);
        }

        await service.SaveAsync(new LauncherSettings());
        AssertDefaultRuntime(await ReadFreshAsync());
        AssertDefaultRuntime(await ReadFromGameJsonAsync("""{"schemaVersion":1,"runtime":null}"""));

        var nullRuntime = JsonSerializer.Deserialize<LauncherSettings>("""{"gameRuntime":null}""")!;
        Assert.Null(nullRuntime.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, nullRuntime.DeepClone().GameRuntime.Runner);
        var nullPalette = JsonSerializer.Deserialize<LauncherSettings>("""{"themeColorPalette":null}""")!;
        Assert.Null(nullPalette.ThemeColorPalette);
        Assert.Empty(nullPalette.DeepClone().ThemeColorPalette);

        await WriteGameJsonAsync("""{"schemaVersion":1,"runtime":{"runner":"native"}}""");
        using var linuxService = CreateService(isLinuxPlatform: () => true);
        using var nonLinuxService = CreateService(isLinuxPlatform: () => false);
        Assert.Equal(GameRuntimeRunners.Auto, (await linuxService.ReadAsync()).GameRuntime.Runner);
        Assert.Equal(GameRuntimeRunners.Native, (await nonLinuxService.ReadAsync()).GameRuntime.Runner);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("42")]
    public async Task ReadAsync_WhenRootIsNotAnObject_FallsBackToDefaultsAndBacksUpTheFile(string json)
    {
        var diagnostics = new RecordingDiagnostics();
        var s = await ReadFromGlobalJsonAsync(json, diagnostics);
        Assert.Equal((LauncherLanguages.Auto, LaunchCheckModes.LocalManifest, ""), (s.Language, s.LaunchCheckMode, s.GamePath));
        Assert.Equal(json, await File.ReadAllTextAsync(backupPath));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
        Assert.Contains("root is", entry.Message!);
    }

    [Fact]
    public async Task ReadAsync_WhenCorruptedLockedOrFieldTypedWrong_DegradesSafelyAndManagesBackups()
    {
        await SaveAndReadAsync(new LauncherSettings { GamePath = @"D:\Games" });
        Assert.False(File.Exists(backupPath));
        Assert.False(File.Exists(gameBackupPath));

        await WriteGlobalJsonAsync("""{"schemaVersion":1,"appearance":{"themeMode":"dark","themeColorPalette":null}}""");
        await WriteGameJsonAsync("""{"schemaVersion":1,"gamePath":"D:\\Games\\BlueArchive_JP","resourcePanel":{"uid":"UID123"}}""");
        var nullPalette = await ReadFreshAsync();
        Assert.Equal((@"D:\Games\BlueArchive_JP", ThemeModes.Dark, "UID123", 0), (nullPalette.GamePath, nullPalette.ThemeMode, nullPalette.ResourcePanelUid, nullPalette.SelectedThemeColorPaletteIndex));
        Assert.Empty(nullPalette.ThemeColorPalette);

        const string wrongFieldJson = """{"schemaVersion":1,"appearance":{"themeMode":"dark"},"network":{"enableHttp2":"true"}}""";
        var fieldDiag = new RecordingDiagnostics();
        var degradedField = await ReadFromGlobalJsonAsync(wrongFieldJson, fieldDiag);
        Assert.Equal((true, @"D:\Games\BlueArchive_JP", ThemeModes.Dark, "UID123"), (degradedField.EnableHttp2, degradedField.GamePath, degradedField.ThemeMode, degradedField.ResourcePanelUid));
        Assert.Equal(wrongFieldJson, await File.ReadAllTextAsync(backupPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp", SearchOption.AllDirectories));
        var fieldEntry = Assert.Single(fieldDiag.Errors);
        Assert.Equal("Settings", fieldEntry.Title);
        Assert.Contains("network.enableHttp2", fieldEntry.Message!);

        const string wrongGlobalNestedJson = """{"schemaVersion":1,"appearance":{"themeMode":"dark","themeColorPalette":[456]}}""";
        const string wrongGameNestedJson = """{"schemaVersion":1,"gamePath":"D:\\Games\\BlueArchive_JP","runtime":{"runner":123}}""";
        await WriteGlobalJsonAsync(wrongGlobalNestedJson);
        await WriteGameJsonAsync(wrongGameNestedJson);
        var nestedDiag = new RecordingDiagnostics();
        using var nestedService = CreateService(nestedDiag);
        var degradedNested = await nestedService.ReadAsync();
        Assert.Equal((@"D:\Games\BlueArchive_JP", ThemeModes.Dark, GameRuntimeRunners.Auto), (degradedNested.GamePath, degradedNested.ThemeMode, degradedNested.GameRuntime.Runner));
        Assert.Empty(degradedNested.ThemeColorPalette);
        Assert.Equal(wrongGlobalNestedJson, await File.ReadAllTextAsync(backupPath));
        Assert.Equal(wrongGameNestedJson, await File.ReadAllTextAsync(gameBackupPath));
        Assert.Equal(2, nestedDiag.Errors.Count);
        Assert.Contains(nestedDiag.Errors, e => e.Message!.Contains("appearance.themeColorPalette", StringComparison.Ordinal));
        Assert.Contains(nestedDiag.Errors, e => e.Message!.Contains("runtime.runner", StringComparison.Ordinal));

        var defaults = new LauncherSettings();
        var malformedDiag = new RecordingDiagnostics();
        var malformed = await ReadFromGlobalJsonAsync("{", malformedDiag);
        Assert.Equal((defaults.Language, defaults.ProxyMode), (malformed.Language, malformed.ProxyMode));
        Assert.Equal("{", await File.ReadAllTextAsync(backupPath));

        await WriteGlobalJsonAsync("""{"schemaVersion":1,"general":{"language":"ja"}}""");
        await using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(defaults.Language, (await ReadFreshAsync()).Language);
        }

        File.Delete(backupPath);
        Directory.CreateDirectory(backupPath);
        Assert.Equal(LauncherLanguages.Auto, (await ReadFromGlobalJsonAsync("{")).Language);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SaveAsync_NormalizesVariantsLogLevelsChannelsFitsAndEdgeValues()
    {
        using var service = CreateService();
        foreach (var v in new[] { ThemeColorVariants.TonalSpot, ThemeColorVariants.Vibrant, ThemeColorVariants.Expressive, ThemeColorVariants.Fidelity, ThemeColorVariants.Content, ThemeColorVariants.Monochrome, ThemeColorVariants.Neutral, ThemeColorVariants.Rainbow })
        {
            Assert.Equal(v, (await service.SaveAsync(new LauncherSettings { ThemeColorVariant = v })).ThemeColorVariant);
        }

        Assert.Equal(ThemeColorVariants.TonalSpot, (await service.SaveAsync(new LauncherSettings { ThemeColorVariant = "unknown-variant" })).ThemeColorVariant);

        foreach (var level in new[] { LogLevels.Verbose, LogLevels.Debug, LogLevels.Information, LogLevels.Warning, LogLevels.Error, LogLevels.Fatal })
        {
            Assert.Equal(level, (await service.SaveAsync(new LauncherSettings { LogLevel = level })).LogLevel);
        }

        Assert.Equal(LogLevels.Information, (await service.SaveAsync(new LauncherSettings { LogLevel = "unknown-level" })).LogLevel);

        var valid = await service.SaveAsync(new LauncherSettings
        {
            UpdateChannel = UpdateChannels.Beta, BackgroundFit = BackgroundFits.Uniform, ResourcePanelUidSource = ResourcePanelUidSources.Custom,
            ThemeColorPalette = ["#112233", "#445566"], SelectedThemeColorPaletteIndex = -1, CustomThemeColor = "   ",
            BackgroundFillColor = "#GGGGGG", ResourcePanelUid = null!, WindowWidth = double.NaN, WindowHeight = double.PositiveInfinity
        });
        Assert.Equal((UpdateChannels.Beta, BackgroundFits.Uniform, ResourcePanelUidSources.Custom, 0, LauncherConstants.DefaultThemeColor, LauncherConstants.DefaultThemeColor, ""),
            (valid.UpdateChannel, valid.BackgroundFit, valid.ResourcePanelUidSource, valid.SelectedThemeColorPaletteIndex, valid.CustomThemeColor, valid.BackgroundFillColor, valid.ResourcePanelUid));
        Assert.Equal(((double?)null, (double?)null), (valid.WindowWidth, valid.WindowHeight));

        var invalid = await service.SaveAsync(new LauncherSettings { UpdateChannel = "invalid", BackgroundFit = "invalid", ResourcePanelUidSource = "invalid", CustomThemeColor = "#FFZZZZZZ" });
        Assert.Equal((UpdateChannels.Stable, BackgroundFits.UniformToFill, ResourcePanelUidSources.Auto, LauncherConstants.DefaultThemeColor),
            (invalid.UpdateChannel, invalid.BackgroundFit, invalid.ResourcePanelUidSource, invalid.CustomThemeColor));
    }

    [Theory]
    [InlineData("1.1.0-beta.8", UpdateChannels.Beta)]
    [InlineData("1.1.0", UpdateChannels.Stable)]
    public async Task ReadAsync_WithoutSettingsFile_DerivesUpdateChannelFromBuildIdentity(string version, string expectedChannel)
    {
        using var service = new LauncherSettingsService(
            TestDataRoot.ForDirectory(tempDir.Sub($"identity-{version}")),
            buildIdentity: new LauncherBuildIdentity(version, "abc1234", "2026-09-27 17:06", "Release"));
        Assert.Equal(expectedChannel, (await service.ReadAsync()).UpdateChannel);
    }

    [Fact]
    public async Task SaveAsync_WhenGameSettingsWriteFails_RollsBackGlobalSettingsAndKeepsSnapshot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows file sharing locks.");
        using var service = CreateService();
        var original = await service.SaveAsync(new LauncherSettings
        {
            Language = LauncherLanguages.Japanese,
            GamePath = @"D:\Games\Original"
        });
        var originalGlobalJson = await File.ReadAllTextAsync(settingsPath);

        using (File.Open(gameSettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => service.SaveAsync(new LauncherSettings
            {
                Language = LauncherLanguages.English,
                GamePath = @"D:\Games\Updated"
            }));
            Assert.True(Cafe.Launcher.Core.Helpers.StorageFailure.IsRecoverable(failure));
        }

        Assert.Equal(originalGlobalJson, await File.ReadAllTextAsync(settingsPath));
        var reloaded = await service.ReadAsync();
        Assert.Equal(original.Language, reloaded.Language);
        Assert.Equal(original.GamePath, reloaded.GamePath);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("""{"Language":"ja","GamePath":"D:\\Legacy"}""")]
    [InlineData("""{"schemaVersion":2,"general":{"language":"ja"}}""")]
    [InlineData("""{"schemaVersion":"1","general":{"language":"ja"}}""")]
    public async Task ReadAsync_WhenSchemaVersionIsMissingOrUnsupported_BacksUpAndFallsBackToDefaults(string globalJson)
    {
        await WriteGlobalJsonAsync(globalJson);
        await WriteGameJsonAsync("""{"schemaVersion":1,"gamePath":"D:\\Games\\Kept"}""");
        var diagnostics = new RecordingDiagnostics();
        using var service = CreateService(diagnostics);

        var settings = await service.ReadAsync();

        Assert.Equal(LauncherLanguages.Auto, settings.Language);
        Assert.Equal(@"D:\Games\Kept", settings.GamePath);
        Assert.Equal(globalJson, await File.ReadAllTextAsync(backupPath));
        Assert.False(File.Exists(gameBackupPath));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Equal("Settings", entry.Title);
        Assert.Contains("unsupported schemaVersion", entry.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WhenGameSettingsHasUnsupportedSchemaVersion_BacksUpGameFileOnly()
    {
        const string FutureGameJson = """{"schemaVersion":2,"gamePath":"D:\\Future"}""";
        await WriteGlobalJsonAsync("""{"schemaVersion":1,"general":{"language":"ja"}}""");
        await WriteGameJsonAsync(FutureGameJson);
        var diagnostics = new RecordingDiagnostics();
        using var service = CreateService(diagnostics);

        var settings = await service.ReadAsync();

        Assert.Equal(LauncherLanguages.Japanese, settings.Language);
        Assert.Equal(string.Empty, settings.GamePath);
        Assert.False(File.Exists(backupPath));
        Assert.Equal(FutureGameJson, await File.ReadAllTextAsync(gameBackupPath));
        var entry = Assert.Single(diagnostics.Errors);
        Assert.Contains("unsupported schemaVersion", entry.Message!, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_WhenDataRootIsNull_ThrowsArgumentNullException() =>
        Assert.Throws<ArgumentNullException>(() => new LauncherSettingsService(null!));

    [Fact]
    public async Task GetSavedSnapshot_WhenFirstReadRecoversInvalidField_BacksUpBeforePublishingSnapshot()
    {
        const string Original = """{"schemaVersion":1,"network":{"enableHttp2":false},"appearance":{"themeMode":42}}""";
        await WriteGlobalJsonAsync(Original);
        using var service = CreateService();

        var snapshot = service.GetSavedSnapshot();

        Assert.False(snapshot.EnableHttp2);
        Assert.Equal(ThemeModes.System, snapshot.ThemeMode);
        Assert.Equal(Original, await File.ReadAllTextAsync(backupPath));
        Assert.Equal(Original, await File.ReadAllTextAsync(settingsPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task GetSavedSnapshot_ColdStartConcurrentWithSaveAsync_SerializesHydration()
    {
        for (var i = 0; i < 8; i++)
        {
            var root = TestDataRoot.ForDirectory(tempDir.Sub($"concurrent-{i}"));
            using var seed = new LauncherSettingsService(root);
            await seed.SaveAsync(new LauncherSettings { ProxyMode = ProxyModes.Direct, EnableHttp2 = false });

            using var service = new LauncherSettingsService(root);
            using var start = new ManualResetEventSlim();

            var saveTask = Task.Run(async () =>
            {
                start.Wait();
                await service.SaveAsync(new LauncherSettings { ProxyMode = ProxyModes.System, EnableHttp2 = false });
            });
            var readTask = Task.Run(() =>
            {
                start.Wait();
                return service.GetSavedSnapshot();
            });

            start.Set();
            await saveTask;
            var concurrentSnapshot = await readTask;

            Assert.False(concurrentSnapshot.EnableHttp2);
            Assert.Contains(concurrentSnapshot.ProxyMode, new[] { ProxyModes.Direct, ProxyModes.System });
            Assert.Equal(ProxyModes.System, service.GetSavedSnapshot().ProxyMode);
        }
    }

    private static void AssertDefaultAppearanceEnums(LauncherSettings s) =>
        Assert.Equal(
            (AfterLaunchBehaviors.Minimize, MotionModes.System, ThemeColorExtractionAlgorithms.CelebiScore, ThemeColorVariants.TonalSpot, NeutralColorStrategies.BrandBlue),
            (s.AfterLaunchBehavior, s.MotionMode, s.ThemeColorExtractionAlgorithm, s.ThemeColorVariant, s.NeutralColorStrategy));

    private static void AssertDefaultRuntime(LauncherSettings s)
    {
        Assert.NotNull(s.GameRuntime);
        Assert.Equal((GameRuntimeRunners.Auto, (string?)null, (string?)null, (string?)null),
            (s.GameRuntime.Runner, s.GameRuntime.RunnerPath, s.GameRuntime.PrefixPath, s.GameRuntime.ProtonPath));
    }

    private LauncherSettingsService CreateService(
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isLinuxPlatform = null,
        Func<bool>? isWindowsPlatform = null) =>
        new(dataRoot, diagnostics, isLinuxPlatform: isLinuxPlatform, isWindowsPlatform: isWindowsPlatform);

    private async Task<LauncherSettings> SaveAndReadAsync(LauncherSettings settings)
    {
        using var service = CreateService();
        await service.SaveAsync(settings);
        return await service.ReadAsync();
    }

    private async Task<LauncherSettings> ReadFreshAsync()
    {
        using var service = CreateService();
        return await service.ReadAsync();
    }

    private Task WriteGlobalJsonAsync(string json) => File.WriteAllTextAsync(settingsPath, json);

    private Task WriteGameJsonAsync(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(gameSettingsPath)!);
        return File.WriteAllTextAsync(gameSettingsPath, json);
    }

    private async Task<LauncherSettings> ReadFromGlobalJsonAsync(
        string json,
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isWindowsPlatform = null)
    {
        await WriteGlobalJsonAsync(json);
        using var service = CreateService(diagnostics, isWindowsPlatform: isWindowsPlatform);
        return await service.ReadAsync();
    }

    private async Task<LauncherSettings> ReadFromGameJsonAsync(
        string json,
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isWindowsPlatform = null)
    {
        await WriteGameJsonAsync(json);
        using var service = CreateService(diagnostics, isWindowsPlatform: isWindowsPlatform);
        return await service.ReadAsync();
    }

    public void Dispose() => tempDir.Dispose();
}
