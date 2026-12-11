using System.Resources;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LocalizationServiceTests
{
    private static readonly string[] LocaleFiles =
        ["LauncherStrings.resx", "LauncherStrings.zh-Hans.resx", "LauncherStrings.zh-Hant.resx", "LauncherStrings.ja.resx"];

    public static TheoryData<string> AllLanguages => new()
    {
        LauncherLanguages.English,
        LauncherLanguages.SimplifiedChinese,
        LauncherLanguages.TraditionalChinese,
        LauncherLanguages.Japanese
    };

    [Fact]
    public void T_WhenCurrentLanguageKeyIsMissing_DoesNotFallbackToEnglish()
    {
        var service = new LocalizationService(new LocalizationTestSource(new Dictionary<string, Dictionary<string, string>>
        {
            [LauncherLanguages.English] = new(StringComparer.Ordinal) { ["onlyEnglish"] = "English only" },
            [LauncherLanguages.Japanese] = new(StringComparer.Ordinal)
        }));
        service.SetLanguage(LauncherLanguages.Japanese);

        Assert.Equal("Localization unavailable.", service.Lookup("onlyEnglish"));
    }

    [Fact]
    public void T_WhenRegionalAutoCultureRequested_UsesResourceManagerFallback()
    {
        using var _ = UseCulture("en-GB", "zh-HK");
        var service = CreateService(LauncherLanguages.Auto);

        Assert.Equal(
            Cafe.Launcher.UI.Resources.LauncherStrings.ResourceManager.GetString("languageAuto", CultureInfo.CurrentUICulture),
            service.T(LocalizationKeys.LanguageAuto));
    }

    [Fact]
    public void SetLanguage_RaisesLanguageChanged()
    {
        var service = new LocalizationService();
        var changeCount = 0;
        service.LanguageChanged += (_, _) => changeCount++;

        Assert.Equal(LauncherLanguages.SimplifiedChinese, service.SetLanguage(LauncherLanguages.SimplifiedChinese));
        Assert.Equal(1, changeCount);
    }

    [Fact]
    public void SetLanguage_SameEffectiveLanguage_DoesNotRaiseLanguageChangedAgain()
    {
        var service = new LocalizationService();
        var changeCount = 0;
        service.LanguageChanged += (_, _) => changeCount++;

        service.SetLanguage(LauncherLanguages.SimplifiedChinese);
        service.SetLanguage(LauncherLanguages.SimplifiedChinese);
        Assert.Equal(1, changeCount);

        service.SetLanguage(LauncherLanguages.English);
        service.SetLanguage(LauncherLanguages.English);
        Assert.Equal(2, changeCount);
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "Open the launcher window", "Close the launcher process")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "打开启动器窗口", "关闭启动器进程")]
    [InlineData(LauncherLanguages.TraditionalChinese, "開啟啟動器視窗", "關閉啟動器處理程序")]
    [InlineData(LauncherLanguages.Japanese, "ランチャーウィンドウを開く", "ランチャープロセスを終了")]
    public void T_WhenTrayKeysRequested_ReturnsLocalizedText(string language, string expectedOpen, string expectedExit)
    {
        var service = CreateService(language);
        Assert.Equal(expectedOpen, service.T(LocalizationKeys.TrayOpenLauncher));
        Assert.Equal(expectedExit, service.T(LocalizationKeys.TrayExitLauncher));
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "GitHub Repository", "Check for Updates", "Privacy Policy")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "GitHub 仓库", "检查更新", "隐私政策")]
    [InlineData(LauncherLanguages.TraditionalChinese, "GitHub 儲存庫", "檢查更新", "隱私政策")]
    [InlineData(LauncherLanguages.Japanese, "GitHub リポジトリ", "更新を確認", "プライバシーポリシー")]
    public void T_WhenAboutActionKeysRequested_ReturnsLocalizedText(string language, string expectedRepo, string expectedUpdates, string expectedPrivacy)
    {
        var service = CreateService(language);
        Assert.Equal(expectedRepo, service.T(LocalizationKeys.GitHubRepository));
        Assert.Equal(expectedUpdates, service.T(LocalizationKeys.CheckUpdates));
        Assert.Equal(expectedPrivacy, service.T(LocalizationKeys.PrivacyPolicy));
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "Cafe Launcher source code Copyright © 2026 BlueArchive.Cafe. Licensed under the MIT License.")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "Cafe Launcher 源代码版权所有 © 2026 蔚蓝咖啡厅，采用 MIT 许可证授权。")]
    [InlineData(LauncherLanguages.TraditionalChinese, "Cafe Launcher 原始碼版權所有 © 2026 蔚藍咖啡廳，採用 MIT 授權條款。")]
    [InlineData(LauncherLanguages.Japanese, "Cafe Launcher のソースコード Copyright © 2026 BlueArchive.Cafe。MIT License に基づいて提供されています。")]
    public void T_WhenAboutCopyrightRequested_ReturnsLocalizedText(string language, string expectedCopyright) =>
        Assert.Equal(expectedCopyright, CreateService(language).T(LocalizationKeys.AboutCopyrightText));

    [Theory]
    [InlineData(LauncherLanguages.English, "View Original Artwork", "The default background is cropped from \"初めてのゲーム\" by Pixiv artist めるき (Meruki). The artwork copyright belongs to the original artist.")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "查看原始作品", "默认背景图裁剪自 Pixiv 画师 めるき（Meruki）的作品《初めてのゲーム》，插画版权归原作者所有。")]
    [InlineData(LauncherLanguages.TraditionalChinese, "查看原始作品", "預設背景圖裁剪自 Pixiv 畫師 めるき（Meruki）的作品《初めてのゲーム》，插畫版權歸原作者所有。")]
    [InlineData(LauncherLanguages.Japanese, "元作品を見る", "デフォルト背景画像は、Pixiv 作家 めるき（Meruki）による「初めてのゲーム」をトリミングしたものです。イラストの著作権は原作者に帰属します。")]
    public void T_WhenDefaultBackgroundCreditRequested_ReturnsLocalizedText(string language, string expectedLink, string expectedCopyright)
    {
        var service = CreateService(language);
        Assert.Equal(expectedLink, service.T(LocalizationKeys.DefaultBackgroundArtwork));
        Assert.Equal(expectedCopyright, service.T(LocalizationKeys.DefaultBackgroundCopyrightText));
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void T_WhenPreflightAndVerificationKeysRequested_ReturnsLocalizedFormattedText(string language)
    {
        var service = CreateService(language);
        Assert.NotEqual("diskSpaceCheck", service.F(LocalizationKeys.DiskSpaceCheck, "10B", "20B"));
        Assert.NotEqual("diskSpaceInsufficientDetail", service.F(LocalizationKeys.DiskSpaceInsufficientDetail, "10B", "--"));
        Assert.NotEqual("verificationRetry", service.F(LocalizationKeys.VerificationRetry, 2, 1, 3));
        Assert.NotEqual("verificationFailed", service.F(LocalizationKeys.VerificationFailed, 2));

        using var strings = new LocalizedTextCatalog(service);
        Assert.Equal(service.T(LocalizationKeys.DiskSpaceCheck), strings["diskSpaceCheck"]);
        Assert.Equal(service.T(LocalizationKeys.VerificationFailed), strings["verificationFailed"]);
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void LocalizedTextCatalog_WhenLogFileKeysRequested_MapsLocalizedValues(string language)
    {
        var service = CreateService(language);
        using var strings = new LocalizedTextCatalog(service);
        var suffix = language == LauncherLanguages.English ? "" : "." + language;
        var expected = TestRepository.ReadResx(Path.Combine(TestRepository.ResourcesPath, $"LauncherStrings{suffix}.resx"));

        foreach (var key in new[] { "logFiles", "logFilesDescription", "settingsDataDirectory", "settingsDataDirectoryDescription", "settingsGroupDataRecovery", "settingsSaving" })
        {
            Assert.Equal(expected[key], strings[key]);
        }
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void LocalizedTextCatalog_WhenGamePathStatusKeysRequested_MapsLocalizedValues(string language)
    {
        var service = CreateService(language);
        using var strings = new LocalizedTextCatalog(service);
        AssertGamePathStatusKeys(service, strings);
    }

    [Fact]
    public void LocalizedTextCatalog_WhenLanguageChanges_NotifiesIndexerBindings()
    {
        var service = CreateService(LauncherLanguages.English);
        using var strings = new LocalizedTextCatalog(service);
        var indexerChanged = false;
        strings.PropertyChanged += (_, e) => indexerChanged |= e.PropertyName == "Item[]";

        service.SetLanguage(LauncherLanguages.SimplifiedChinese);

        Assert.True(indexerChanged);
        AssertGamePathStatusKeys(service, strings);
    }

    [Fact]
    public void T_WhenEnglishDisclaimerRequested_ReturnsQuotesWithoutEscapeCharacters()
    {
        var disclaimer = ReadResx("LauncherStrings.resx")["aboutDisclaimerText"];
        Assert.Contains("\"Cafe Launcher\"", disclaimer, StringComparison.Ordinal);
        Assert.Contains("\"BlueArchive.Cafe\"", disclaimer, StringComparison.Ordinal);
        Assert.Contains("\"Blue Archive\"", disclaimer, StringComparison.Ordinal);
        Assert.DoesNotContain("\\\"", disclaimer, StringComparison.Ordinal);
    }

    [Fact]
    public void LocaleFiles_HaveMatchingKeys()
    {
        var expected = ReadResx(LocaleFiles[0]).Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        foreach (var file in LocaleFiles[1..])
        {
            Assert.Equal(expected, ReadResx(file).Keys.OrderBy(k => k, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void LocaleFiles_HaveMatchingFormatPlaceholders()
    {
        var english = ReadResx(LocaleFiles[0]);
        var others = LocaleFiles[1..].Select(ReadResx).ToArray();
        foreach (var key in english.Keys)
        {
            var expected = GetFormatPlaceholders(english[key]);
            foreach (var locale in others)
            {
                Assert.Equal(expected, GetFormatPlaceholders(locale[key]));
            }
        }
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "Remote Manifest", "Download Source", "Resource Panel")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "远程文件清单", "下载源", "资源面板")]
    [InlineData(LauncherLanguages.TraditionalChinese, "遠端檔案清單", "下載來源", "資源面板")]
    [InlineData(LauncherLanguages.Japanese, "リモートマニフェスト", "ダウンロードソース", "リソースパネル")]
    public void T_WhenCanonicalTermsRequested_ReturnsConsistentTerminology(string language, string expectedManifest, string expectedSource, string expectedPanel)
    {
        var service = CreateService(language);
        Assert.Equal(expectedManifest, service.T(LocalizationKeys.LaunchCheckRemoteManifest));
        Assert.Equal(expectedSource, service.T(LocalizationKeys.DownloadSource));
        Assert.Equal(expectedPanel, service.T(LocalizationKeys.ResourcePanel));
    }

    [Fact]
    public void LocaleFiles_KeepKeysSortedOrdinal()
    {
        foreach (var file in LocaleFiles)
        {
            var keys = ReadResx(file).Keys.ToArray();
            Assert.Equal(keys.OrderBy(k => k, StringComparer.Ordinal), keys);
        }
    }

    [Fact]
    public void T_WhenChineseLocalizationItemsRequested_ReturnsEstablishedTerminology()
    {
        var service = CreateService(LauncherLanguages.SimplifiedChinese);
        var values = ReadResx("LauncherStrings.zh-Hans.resx");
        Assert.Equal(values["resourcePanelLocalizedVersion"], service.T(LocalizationKeys.ResourcePanelLocalizedVersion));
        Assert.Equal(values["resourcePanelMainVoice"], service.T(LocalizationKeys.ResourcePanelMainVoice));
        Assert.Equal(values["resourcePanelMedia"], service.T(LocalizationKeys.ResourcePanelMedia));
    }

    [Fact]
    public void T_WhenResourceKeyIsMissing_ReturnsSafeFallbackText() =>
        Assert.Equal("Localization unavailable.", CreateService(LauncherLanguages.English).Lookup("nonexistentLocalizationKey"));

    [Fact]
    public void T_WhenResourceKeyIsMissing_RaisesApplicationFailureEvent()
    {
        var service = new LocalizationService();
        LocalizationFailureEventArgs? failure = null;
        service.LocalizationFailure += (_, e) => failure = e;

        _ = service.Lookup("nonexistentLocalizationKey");

        Assert.NotNull(failure);
        Assert.IsType<MissingManifestResourceException>(failure!.Exception);
    }

    [Fact]
    public void SetLanguage_AutoAfterManual_RestoresStartupCulture()
    {
        using var _ = UseCulture("en-GB", "zh-HK");
        var snapshot = new SystemCultureSnapshot();
        snapshot.Capture();
        var service = new LocalizationService(snapshot, new LocalDiagnostics());

        service.SetLanguage(LauncherLanguages.Japanese);
        service.SetLanguage(LauncherLanguages.Auto);

        Assert.Equal(LauncherLanguages.TraditionalChinese, service.CurrentLanguage);
        AssertProcessCultures("en-GB", "zh-HK");
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "en-US")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "zh-CN")]
    [InlineData(LauncherLanguages.TraditionalChinese, "zh-TW")]
    [InlineData(LauncherLanguages.Japanese, "ja-JP")]
    public void SetLanguage_ManualSelection_AppliesAllProcessCultureSettings(string language, string cultureName)
    {
        using var _ = UseCulture();
        CreateService(language);
        AssertProcessCultures(cultureName, cultureName);
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "3 files need repair (12 MB)", "ETA 1 minute")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "需要修复 3 个文件（12 MB）", "预计剩余时间 1 minute")]
    [InlineData(LauncherLanguages.TraditionalChinese, "需要修復 3 個檔案（12 MB）", "預計剩餘時間 1 minute")]
    [InlineData(LauncherLanguages.Japanese, "3 個のファイルを修復する必要があります（12 MB）", "残り時間 1 minute")]
    public void F_WhenOperationProgressRequested_ReturnsLocalizedText(string language, string expectedRepair, string expectedEta)
    {
        var service = CreateService(language);
        Assert.Equal(expectedRepair, service.F(LocalizationKeys.RepairFilesNeeded, 3, "12 MB"));
        Assert.Equal(expectedEta, service.F(LocalizationKeys.EstimatedTimeRemaining, "1 minute"));
    }

    [Fact]
    public async Task T_WhenLanguageAppliedOffUIThread_ResolvesBySelectedLanguage()
    {
        // 生产路径回归：启动序列可能在非 UI 线程调用 SetLanguage；T() 必须按 CurrentLanguage 解析。
        using var _ = UseCulture(uiCulture: "zh-CN");
        var service = new LocalizationService();
        await Task.Run(() => service.SetLanguage(LauncherLanguages.Japanese));

        Assert.Equal("設定", service.T(LocalizationKeys.Settings));
    }

    private static LocalizationService CreateService(string language)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);
        return service;
    }

    private static Dictionary<string, string> ReadResx(string fileName) =>
        TestLocalizationHelper.ReadResx(Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources", fileName));

    private static void AssertGamePathStatusKeys(LocalizationService service, LocalizedTextCatalog strings)
    {
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathAvailable), strings["setupWizardGamePathAvailable"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathChecking), strings["setupWizardGamePathChecking"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathCorrupted), strings["setupWizardGamePathCorrupted"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInaccessible), strings["setupWizardGamePathInaccessible"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInstalled), strings["setupWizardGamePathInstalled"]);
    }

    private static void AssertProcessCultures(string cultureName, string uiCultureName)
    {
        Assert.Equal(cultureName, CultureInfo.CurrentCulture.Name);
        Assert.Equal(uiCultureName, CultureInfo.CurrentUICulture.Name);
        Assert.Equal(cultureName, CultureInfo.DefaultThreadCurrentCulture!.Name);
        Assert.Equal(uiCultureName, CultureInfo.DefaultThreadCurrentUICulture!.Name);
    }

    private static string[] GetFormatPlaceholders(string value) =>
        Regex.Matches(value, @"\{\d+(?:[^}]*)\}").Select(m => m.Value).OrderBy(p => p, StringComparer.Ordinal).ToArray();

    private static CultureScope UseCulture(string? culture = null, string? uiCulture = null) => new(culture, uiCulture);

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo savedCulture = CultureInfo.CurrentCulture;
        private readonly CultureInfo savedUi = CultureInfo.CurrentUICulture;
        private readonly CultureInfo? savedDefault = CultureInfo.DefaultThreadCurrentCulture;
        private readonly CultureInfo? savedDefaultUi = CultureInfo.DefaultThreadCurrentUICulture;

        public CultureScope(string? culture, string? uiCulture)
        {
            if (culture is not null) { CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(culture); }
            if (uiCulture is not null) { CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(uiCulture); }
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = savedCulture;
            CultureInfo.CurrentUICulture = savedUi;
            CultureInfo.DefaultThreadCurrentCulture = savedDefault;
            CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUi;
        }
    }
}
