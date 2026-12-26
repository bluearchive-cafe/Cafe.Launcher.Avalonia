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
    public async Task BackgroundVideo_MutedAndClampedVolume_RoundTripWithLegacyDefaults()
    {
        var muted = await SaveAndReadAsync(new LauncherSettings { BackgroundVideoVolume = 35, BackgroundVideoMuted = true });
        Assert.Equal((true, 35), (muted.BackgroundVideoMuted, muted.BackgroundVideoVolume));

        var legacyMuted = await ReadFromJsonAsync("""{"backgroundVideoVolume":35}""");
        Assert.Equal((false, 35), (legacyMuted.BackgroundVideoMuted, legacyMuted.BackgroundVideoVolume));

        foreach (var (input, expected) in new[] { (-1, 0), (35, 35), (101, 100) })
        {
            Assert.Equal(expected, (await SaveAndReadAsync(new LauncherSettings { BackgroundVideoVolume = input })).BackgroundVideoVolume);
        }

        Assert.Equal(0, (await ReadFromJsonAsync("""{"language":"ja"}""")).BackgroundVideoVolume);
    }

    [Fact]
    public async Task DefaultsSerializationOrderAndMissingFile_MatchContract()
    {
        var d = new LauncherSettings();
        Assert.Equal(
            (MotionModes.System, StatusDetailModes.Compact, true, ThemeColorExtractionAlgorithms.CelebiScore, ThemeColorVariants.TonalSpot, NeutralColorStrategies.BrandBlue),
            (d.MotionMode, d.StatusDetailMode, d.EnableHttp2, d.ThemeColorExtractionAlgorithm, d.ThemeColorVariant, d.NeutralColorStrategy));

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(d));
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        Assert.True(names.IndexOf("updateChannel") < names.IndexOf("logLevel"));
        Assert.True(names.IndexOf("resourcePanelUidSource") < names.IndexOf("statusDetailMode"));
        Assert.Equal("acceptedAgreementVersion", names[^1]);

        var s = await ReadFreshAsync();
        var expectedGroup = CultureInfo.CurrentUICulture.Name is "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG" or "zh-Hans" or "zh-Hant"
            ? PatchUrlGroups.Cafe : PatchUrlGroups.Official;
        Assert.Equal(("", LaunchCheckModes.LocalManifest, ProxyModes.Auto, CloseBehaviors.Minimize, LauncherLanguages.Auto, ThemeModes.System, MotionModes.System),
            (s.GamePath, s.LaunchCheckMode, s.ProxyMode, s.CloseBehavior, s.Language, s.ThemeMode, s.MotionMode));
        Assert.Equal((ThemeColorModes.Default, LauncherConstants.DefaultThemeColor, 0, DownloadSpeedLimits.Unlimited, expectedGroup, "", BackgroundSources.Bundled),
            (s.ThemeColorMode, s.CustomThemeColor, s.SelectedThemeColorPaletteIndex, s.DownloadSpeedLimit, s.PatchUrlGroup, s.CustomBackgroundPath, s.BackgroundSource));
        Assert.Equal((true, true, true, false, ""), (s.EnableHttp2, s.EnableStartupUpdateCheck, s.ShowRemoteContentCard, s.RememberWindowPositionAndSize, s.ResourcePanelUid));
        Assert.Empty(s.ThemeColorPalette);
        Assert.Equal(((int?)null, (int?)null, (double?)null, (double?)null), (s.WindowPositionX, s.WindowPositionY, s.WindowWidth, s.WindowHeight));
        Assert.Equal(
            (GameWindowModes.Default, GameWindowSizeModes.Custom, "1280", "720"),
            (s.GameWindowMode, s.GameWindowSizeMode, s.GameWindowWidth, s.GameWindowHeight));
    }

    [Fact]
    public async Task GameWindowSettings_RoundTripAndFallBackForLegacyOrInvalidValues()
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

        var legacy = await ReadFromJsonAsync("""{"gamePath":"D:\\Games"}""");
        Assert.Equal(
            (GameWindowModes.Default, GameWindowSizeModes.Custom, "1280", "720"),
            (legacy.GameWindowMode, legacy.GameWindowSizeMode, legacy.GameWindowWidth, legacy.GameWindowHeight));

        var invalidTypes = await ReadFromJsonAsync(
            """{"gameWindowMode":"windowed","gameWindowSizeMode":"invalid","gameWindowWidth":null,"gameWindowHeight":12}""");
        Assert.Equal(
            (GameWindowModes.Windowed, GameWindowSizeModes.Custom, "1280", "720"),
            (invalidTypes.GameWindowMode, invalidTypes.GameWindowSizeMode, invalidTypes.GameWindowWidth, invalidTypes.GameWindowHeight));

        var invalidModes = await ReadFromJsonAsync("""{"gameWindowMode":"bogus","gameWindowSizeMode":"bogus"}""");
        Assert.Equal(
            (GameWindowModes.Default, GameWindowSizeModes.Custom),
            (invalidModes.GameWindowMode, invalidModes.GameWindowSizeMode));
    }

    [Fact]
    public async Task LegacyLaunchGameWindowedFlag_MigratesOnlyWhenNewModeFieldIsAbsent()
    {
        Assert.Equal(GameWindowModes.Windowed, (await ReadFromJsonAsync("""{"launchGameWindowed":true}""", isWindowsPlatform: () => true)).GameWindowMode);
        Assert.Equal(GameWindowModes.Default, (await ReadFromJsonAsync("""{"launchGameWindowed":false}""", isWindowsPlatform: () => true)).GameWindowMode);
        Assert.Equal(GameWindowModes.Default, (await ReadFromJsonAsync("""{"gameWindowMode":"default"}""", isWindowsPlatform: () => true)).GameWindowMode);
        Assert.Equal(
            GameWindowModes.Minimized,
            (await ReadFromJsonAsync("""{"launchGameWindowed":true,"gameWindowMode":"minimized"}""", isWindowsPlatform: () => true)).GameWindowMode);
        Assert.Equal(
            GameWindowModes.Default,
            (await ReadFromJsonAsync("""{"gameWindowMode":"minimized"}""", isWindowsPlatform: () => false)).GameWindowMode);
    }

    [Fact]
    public async Task GameWindowPostLaunchModes_FallBackToDefaultOutsideWindows()
    {
        using var nonWindows = CreateService(isLinuxPlatform: () => true, isWindowsPlatform: () => false);
        foreach (var mode in new[] { GameWindowModes.Maximized, GameWindowModes.Minimized })
        {
            var settings = await nonWindows.ReadAsync();
            settings.GameWindowMode = mode;
            var saved = await nonWindows.SaveAsync(settings);
            Assert.Equal(GameWindowModes.Default, saved.GameWindowMode);
        }

        var kept = await nonWindows.SaveAsync(new LauncherSettings { GameWindowMode = GameWindowModes.Windowed });
        Assert.Equal(GameWindowModes.Windowed, kept.GameWindowMode);
    }

    [Theory]
    [InlineData("\"100\"", "\"99999\"", "640", "4320")]
    [InlineData("\"abc\"", "\"\"", "1280", "720")]
    [InlineData("\"-5\"", "\"10\"", "640", "360")]
    [InlineData("\" 1920 \"", "\" 1080 \"", "1920", "1080")]
    public async Task GameWindowDimensions_NormalizeClampAndTrimOnRead(string widthJson, string heightJson, string expectedWidth, string expectedHeight)
    {
        var settings = await ReadFromJsonAsync($$"""{"gameWindowWidth":{{widthJson}},"gameWindowHeight":{{heightJson}}}""");

        Assert.Equal((expectedWidth, expectedHeight), (settings.GameWindowWidth, settings.GameWindowHeight));
    }

    [Fact]
    public async Task BooleanScalarAndLanguageSettings_RoundTripAndNormalizeInvalidOrLegacyValues()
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

        var legacy = await ReadFromJsonAsync("""{"language":"ja"}""");
        Assert.Equal((true, false, true), (legacy.EnableHttp2, legacy.AllowBlockedNetworkAddresses, legacy.EnableStartupUpdateCheck));
        AssertDefaultAppearanceEnums(legacy);

        AssertDefaultAppearanceEnums(await ReadFromJsonAsync(
            """{"afterLaunchBehavior":"invalid","motionMode":"invalid","themeColorExtractionAlgorithm":"bogus","themeColorVariant":"bogus","neutralColorStrategy":"bogus"}"""));

        using var service = CreateService();
        foreach (var lang in new[] { LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese })
        {
            await service.SaveAsync(new LauncherSettings { Language = lang });
            Assert.Equal(lang, (await service.ReadAsync()).Language);
        }

        Assert.Equal(LauncherLanguages.Auto, (await ReadFromJsonAsync("""{"language":"invalid"}""")).Language);
    }

    [Fact]
    public async Task ReadAsync_LegacyRemovedAndInvalidFields_PreserveAndNormalizeValues()
    {
        var legacy = await ReadFromJsonAsync("""{"GamePath":"D:\\Games","LaunchCheckMode":"RemoteManifest"}""");
        Assert.Equal((@"D:\Games", LaunchCheckModes.RemoteManifest), (legacy.GamePath, legacy.LaunchCheckMode));

        foreach (var (raw, expected) in new[] { ("LocalManifest", LaunchCheckModes.LocalManifest), ("RemoteManifest", LaunchCheckModes.RemoteManifest), ("None", LaunchCheckModes.None) })
        {
            Assert.Equal(expected, (await ReadFromJsonAsync($$"""{"LaunchCheckMode":"{{raw}}"}""")).LaunchCheckMode);
        }

        Assert.Equal("LEGACY-COMPAT-UID", (await ReadFromJsonAsync("""{"hasCompletedFirstLaunchWizard":true,"resourcePanelUid":"LEGACY-COMPAT-UID"}""")).ResourcePanelUid);

        var s = await ReadFromJsonAsync("""
            {"gamePath":null,"launchCheckMode":"invalid","proxyMode":"invalid","closeBehavior":"invalid","language":"invalid",
             "themeMode":"invalid","themeColorMode":"invalid","customThemeColor":"invalid","themeColorPalette":["#ff112233","invalid","#445566"],
             "selectedThemeColorPaletteIndex":99,"downloadSpeedLimit":"invalid","toastNotificationsEnabled":false,"showRemoteContentCard":false,
             "windowWidth":0,"windowHeight":-1,"patchUrlGroup":"invalid","backgroundSource":"invalid","resourcePanelUid":"  UID123  ","statusDetailMode":"detailed"}
            """);
        Assert.Equal(("", LaunchCheckModes.LocalManifest, ProxyModes.Auto, CloseBehaviors.Minimize, LauncherLanguages.Auto, ThemeModes.System, ThemeColorModes.Default),
            (s.GamePath, s.LaunchCheckMode, s.ProxyMode, s.CloseBehavior, s.Language, s.ThemeMode, s.ThemeColorMode));
        Assert.Equal((LauncherConstants.DefaultThemeColor, 0, DownloadSpeedLimits.Unlimited, false, PatchUrlGroups.Official, BackgroundSources.Bundled),
            (s.CustomThemeColor, s.SelectedThemeColorPaletteIndex, s.DownloadSpeedLimit, s.ShowRemoteContentCard, s.PatchUrlGroup, s.BackgroundSource));
        Assert.Equal(("UID123", StatusDetailModes.Compact, (double?)null, (double?)null), (s.ResourcePanelUid, s.StatusDetailMode, s.WindowWidth, s.WindowHeight));
        Assert.Equal(["#FF112233", "#FF445566"], s.ThemeColorPalette);
    }

    [Fact]
    public async Task SaveAsync_WritesExactCurrentJsonFieldNamesAndHandlesConcurrency()
    {
        using var service = CreateService();
        await service.SaveAsync(new LauncherSettings
        {
            GamePath = @"D:\YostarGames\BlueArchive_JP", LaunchCheckMode = LaunchCheckModes.RemoteManifest, ProxyMode = ProxyModes.System,
            CloseBehavior = CloseBehaviors.Exit, Language = LauncherLanguages.Japanese, ThemeMode = ThemeModes.Dark, ThemeColorMode = ThemeColorModes.Custom,
            CustomThemeColor = "#FF336699", ThemeColorPalette = ["#FF112233", "#FF445566"], SelectedThemeColorPaletteIndex = 1,
            DownloadSpeedLimit = DownloadSpeedLimits.Speed10MBs, EnableStartupUpdateCheck = false, ShowRemoteContentCard = false,
            RememberWindowPositionAndSize = true, WindowPositionX = 120, WindowPositionY = 240, WindowWidth = 1400, WindowHeight = 820,
            PatchUrlGroup = PatchUrlGroups.Cafe, CustomBackgroundPath = tempDir, BackgroundSource = BackgroundSources.Remote,
            BackgroundFit = BackgroundFits.Fill, BackgroundFillColor = "#FF112233", ResourcePanelUid = "UID123"
        });

        using (var doc = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath)))
        {
            var root = doc.RootElement;
            Assert.Equal(((string?)ThemeColorModes.Custom, (string?)"#FF336699", 1, true, 120, 240),
                (root.GetProperty("themeColorMode").GetString(), root.GetProperty("customThemeColor").GetString(),
                 root.GetProperty("selectedThemeColorPaletteIndex").GetInt32(), root.GetProperty("rememberWindowPositionAndSize").GetBoolean(),
                 root.GetProperty("windowPositionX").GetInt32(), root.GetProperty("windowPositionY").GetInt32()));
            Assert.Equal((1400d, 820d, (string?)tempDir.Path, (string?)BackgroundFits.Fill, (string?)"#FF112233", (string?)"UID123"),
                (root.GetProperty("windowWidth").GetDouble(), root.GetProperty("windowHeight").GetDouble(),
                 root.GetProperty("customBackgroundPath").GetString(), root.GetProperty("backgroundFit").GetString(),
                 root.GetProperty("backgroundFillColor").GetString(), root.GetProperty("resourcePanelUid").GetString()));
            Assert.Equal(["#FF112233", "#FF445566"], root.GetProperty("themeColorPalette").EnumerateArray().Select(item => item.GetString()));
            Assert.False(root.TryGetProperty("toastNotificationsEnabled", out _));

            HashSet<string> expectedNames = new(StringComparer.Ordinal)
            {
                "gamePath", "launchCheckMode", "proxyMode", "closeBehavior", "afterLaunchBehavior", "language", "themeMode", "motionMode",
                "gameWindowMode", "gameWindowSizeMode", "gameWindowWidth", "gameWindowHeight",
                "themeColorMode", "themeColorExtractionAlgorithm", "themeColorVariant", "neutralColorStrategy", "customThemeColor",
                "themeColorPalette", "selectedThemeColorPaletteIndex", "downloadSpeedLimit", "enableHttp2", "allowBlockedNetworkAddresses",
                "recordActivity", "enableStartupUpdateCheck", "showRemoteContentCard", "rememberWindowPositionAndSize", "windowPositionX", "windowPositionY",
                "windowWidth", "windowHeight", "patchUrlGroup", "customBackgroundPath", "backgroundSource", "backgroundFit",
                "backgroundFillColor", "backgroundVideoVolume", "backgroundVideoMuted", "resourcePanelUid", "resourcePanelUidSource",
                "gameRuntime", "statusDetailMode", "updateChannel", "logLevel", "acceptedAgreementVersion"
            };
            Assert.True(expectedNames.SetEquals(root.EnumerateObject().Select(p => p.Name)));
            Assert.False(File.Exists($"{settingsPath}.tmp"));
        }

        await Task.WhenAll(Enumerable.Range(0, 32).Select(i => service.SaveAsync(new LauncherSettings { GamePath = $@"D:\Games\{i}", ResourcePanelUid = $"UID{i}" })));
        using var concurrentDoc = JsonDocument.Parse(await File.ReadAllTextAsync(settingsPath));
        var gamePath = concurrentDoc.RootElement.GetProperty("gamePath").GetString();
        var uid = concurrentDoc.RootElement.GetProperty("resourcePanelUid").GetString();
        Assert.NotNull(gamePath);
        Assert.NotNull(uid);
        Assert.Equal(gamePath!["D:\\Games\\".Length..], uid!["UID".Length..]);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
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
        AssertDefaultRuntime(await ReadFromJsonAsync("""{"gameRuntime":null}"""));

        var nullRuntime = JsonSerializer.Deserialize<LauncherSettings>("""{"gameRuntime":null}""")!;
        Assert.Null(nullRuntime.GameRuntime);
        Assert.Equal(GameRuntimeRunners.Auto, nullRuntime.DeepClone().GameRuntime.Runner);
        var nullPalette = JsonSerializer.Deserialize<LauncherSettings>("""{"themeColorPalette":null}""")!;
        Assert.Null(nullPalette.ThemeColorPalette);
        Assert.Empty(nullPalette.DeepClone().ThemeColorPalette);

        await File.WriteAllTextAsync(settingsPath, """{"gameRuntime":{"runner":"native"}}""");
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
        var s = await ReadFromJsonAsync(json, diagnostics);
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

        var nullPalette = await ReadFromJsonAsync("""{"gamePath":"D:\\Games\\BlueArchive_JP","themeMode":"dark","resourcePanelUid":"UID123","themeColorPalette":null}""");
        Assert.Equal((@"D:\Games\BlueArchive_JP", ThemeModes.Dark, "UID123", 0), (nullPalette.GamePath, nullPalette.ThemeMode, nullPalette.ResourcePanelUid, nullPalette.SelectedThemeColorPaletteIndex));
        Assert.Empty(nullPalette.ThemeColorPalette);

        const string wrongFieldJson = """{"gamePath":"D:\\Games\\BlueArchive_JP","themeMode":"dark","resourcePanelUid":"UID123","enableHttp2":"true"}""";
        var fieldDiag = new RecordingDiagnostics();
        var degradedField = await ReadFromJsonAsync(wrongFieldJson, fieldDiag);
        Assert.Equal((true, @"D:\Games\BlueArchive_JP", ThemeModes.Dark, "UID123"), (degradedField.EnableHttp2, degradedField.GamePath, degradedField.ThemeMode, degradedField.ResourcePanelUid));
        Assert.Equal(wrongFieldJson, await File.ReadAllTextAsync(backupPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
        var fieldEntry = Assert.Single(fieldDiag.Errors);
        Assert.Equal("Settings", fieldEntry.Title);
        Assert.Contains("enableHttp2", fieldEntry.Message!);

        const string wrongNestedJson = """{"gamePath":"D:\\Games\\BlueArchive_JP","gameRuntime":{"runner":123},"themeColorPalette":[456]}""";
        var nestedDiag = new RecordingDiagnostics();
        var degradedNested = await ReadFromJsonAsync(wrongNestedJson, nestedDiag);
        Assert.Equal((@"D:\Games\BlueArchive_JP", GameRuntimeRunners.Auto), (degradedNested.GamePath, degradedNested.GameRuntime.Runner));
        Assert.Empty(degradedNested.ThemeColorPalette);
        Assert.Equal(wrongNestedJson, await File.ReadAllTextAsync(backupPath));
        var nestedEntry = Assert.Single(nestedDiag.Errors);
        Assert.Contains("gameRuntime", nestedEntry.Message!, StringComparison.Ordinal);
        Assert.Contains("themeColorPalette", nestedEntry.Message!, StringComparison.Ordinal);

        var defaults = new LauncherSettings();
        var malformedDiag = new RecordingDiagnostics();
        var malformed = await ReadFromJsonAsync("{", malformedDiag);
        Assert.Equal((defaults.Language, defaults.ProxyMode), (malformed.Language, malformed.ProxyMode));
        Assert.Equal("Settings", Assert.Single(malformedDiag.Errors).Title);
        Assert.Equal("{", await File.ReadAllTextAsync(backupPath));

        await File.WriteAllTextAsync(settingsPath, """{"language":"ja"}""");
        await using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(defaults.Language, (await ReadFreshAsync()).Language);
        }

        File.Delete(backupPath);
        Directory.CreateDirectory(backupPath);
        Assert.Equal(LauncherLanguages.Auto, (await ReadFromJsonAsync("{")).Language);
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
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
            TestDataRoot.ForFile(Path.Combine(tempDir, $"{version}-settings.json")),
            buildIdentity: new LauncherBuildIdentity(version, "abc1234", "2026-09-27 17:06", "Release"));
        Assert.Equal(expectedChannel, (await service.ReadAsync()).UpdateChannel);
    }

    [Fact]
    public void Constructor_WhenDataRootIsNull_ThrowsArgumentNullException() =>
        Assert.Throws<ArgumentNullException>(() => new LauncherSettingsService(null!));

    [Fact]
    public async Task GetSavedSnapshot_WhenFirstReadRecoversInvalidField_BacksUpBeforePublishingSnapshot()
    {
        const string Original = """{"enableHttp2":false,"themeMode":42}""";
        await File.WriteAllTextAsync(settingsPath, Original);
        using var service = CreateService();

        var snapshot = service.GetSavedSnapshot();

        Assert.False(snapshot.EnableHttp2);
        Assert.Equal(ThemeModes.System, snapshot.ThemeMode);
        Assert.Equal(Original, await File.ReadAllTextAsync(backupPath));
        Assert.Equal(Original, await File.ReadAllTextAsync(settingsPath));
        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
    }

    [Fact]
    public async Task GetSavedSnapshot_ColdStartConcurrentWithSaveAsync_SerializesHydration()
    {
        for (var i = 0; i < 8; i++)
        {
            var path = Path.Combine(tempDir, $"concurrent-{i}.json");
            using var seed = new LauncherSettingsService(TestDataRoot.ForFile(path));
            await seed.SaveAsync(new LauncherSettings { ProxyMode = ProxyModes.Direct, EnableHttp2 = false });

            using var service = new LauncherSettingsService(TestDataRoot.ForFile(path));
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

            // 无论读还是写先拿到 writeLock，并发读取都应看到真实已落盘值（Direct 或 System），而不是回退默认值（Auto / EnableHttp2=true）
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
        new(TestDataRoot.ForFile(settingsPath), diagnostics, isLinuxPlatform: isLinuxPlatform, isWindowsPlatform: isWindowsPlatform);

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

    private async Task<LauncherSettings> ReadFromJsonAsync(
        string json,
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isWindowsPlatform = null)
    {
        await File.WriteAllTextAsync(settingsPath, json);
        using var service = CreateService(diagnostics, isWindowsPlatform: isWindowsPlatform);
        return await service.ReadAsync();
    }

    public void Dispose() => tempDir.Dispose();
}
