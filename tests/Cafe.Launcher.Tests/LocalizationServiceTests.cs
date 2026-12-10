using Cafe.Launcher.UI.Constants;
using System.Collections.Generic;
using System.Globalization;
using System.Resources;
using System.IO;
using System.Text.RegularExpressions;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LocalizationServiceTests
{
    [Fact]
    public void T_WhenCurrentLanguageKeyIsMissing_DoesNotFallbackToEnglish()
    {
        var service = new LocalizationService(new LocalizationTestSource(
            new Dictionary<string, Dictionary<string, string>>
            {
                [LauncherLanguages.English] = new(StringComparer.Ordinal)
                {
                    ["onlyEnglish"] = "English only"
                },
                [LauncherLanguages.Japanese] = new(StringComparer.Ordinal)
            }));

        service.SetLanguage(LauncherLanguages.Japanese);

        Assert.Equal("Localization unavailable.", service.Lookup("onlyEnglish"));
    }

    [Fact]
    public void T_WhenRegionalAutoCultureRequested_UsesResourceManagerFallback()
    {
        var savedCulture = CultureInfo.CurrentCulture;
        var savedUiCulture = CultureInfo.CurrentUICulture;
        var savedDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-GB");
            CultureInfo.CurrentUICulture = new CultureInfo("zh-HK");
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;

            var service = new LocalizationService();
            service.SetLanguage(LauncherLanguages.Auto);

            Assert.Equal(
                Cafe.Launcher.UI.Resources.LauncherStrings.ResourceManager.GetString(
                    "languageAuto", CultureInfo.CurrentUICulture),
                service.T(LocalizationKeys.LanguageAuto));
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
            CultureInfo.CurrentUICulture = savedUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = savedDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
        }
    }

    [Fact]
    public void SetLanguage_RaisesLanguageChanged()
    {
        var service = new LocalizationService();
        var changeCount = 0;
        service.LanguageChanged += (_, _) => changeCount++;

        var resolvedLanguage = service.SetLanguage(LauncherLanguages.SimplifiedChinese);

        Assert.Equal(LauncherLanguages.SimplifiedChinese, resolvedLanguage);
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
    public void T_WhenTrayKeysRequested_ReturnsLocalizedText(
        string language,
        string expectedOpenText,
        string expectedExitText)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedOpenText, service.T(LocalizationKeys.TrayOpenLauncher));
        Assert.Equal(expectedExitText, service.T(LocalizationKeys.TrayExitLauncher));
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "GitHub Repository", "Check for Updates", "Privacy Policy")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "GitHub 仓库", "检查更新", "隐私政策")]
    [InlineData(LauncherLanguages.TraditionalChinese, "GitHub 儲存庫", "檢查更新", "隱私政策")]
    [InlineData(LauncherLanguages.Japanese, "GitHub リポジトリ", "更新を確認", "プライバシーポリシー")]
    public void T_WhenAboutActionKeysRequested_ReturnsLocalizedText(
        string language,
        string expectedRepositoryText,
        string expectedCheckUpdatesText,
        string expectedPrivacyPolicyText)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedRepositoryText, service.T(LocalizationKeys.GitHubRepository));
        Assert.Equal(expectedCheckUpdatesText, service.T(LocalizationKeys.CheckUpdates));
        Assert.Equal(expectedPrivacyPolicyText, service.T(LocalizationKeys.PrivacyPolicy));
    }

    [Theory]
    [InlineData(
        LauncherLanguages.English,
        "Cafe Launcher source code Copyright © 2026 BlueArchive.Cafe. Licensed under the MIT License.")]
    [InlineData(
        LauncherLanguages.SimplifiedChinese,
        "Cafe Launcher 源代码版权所有 © 2026 蔚蓝咖啡厅，采用 MIT 许可证授权。")]
    [InlineData(
        LauncherLanguages.TraditionalChinese,
        "Cafe Launcher 原始碼版權所有 © 2026 蔚藍咖啡廳，採用 MIT 授權條款。")]
    [InlineData(
        LauncherLanguages.Japanese,
        "Cafe Launcher のソースコード Copyright © 2026 BlueArchive.Cafe。MIT License に基づいて提供されています。")]
    public void T_WhenAboutCopyrightRequested_ReturnsLocalizedText(
        string language,
        string expectedCopyrightText)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedCopyrightText, service.T(LocalizationKeys.AboutCopyrightText));
    }

    [Theory]
    [InlineData(
        LauncherLanguages.English,
        "View Original Artwork",
        "The default background is cropped from \"初めてのゲーム\" by Pixiv artist めるき (Meruki). The artwork copyright belongs to the original artist.")]
    [InlineData(
        LauncherLanguages.SimplifiedChinese,
        "查看原始作品",
        "默认背景图裁剪自 Pixiv 画师 めるき（Meruki）的作品《初めてのゲーム》，插画版权归原作者所有。")]
    [InlineData(
        LauncherLanguages.TraditionalChinese,
        "查看原始作品",
        "預設背景圖裁剪自 Pixiv 畫師 めるき（Meruki）的作品《初めてのゲーム》，插畫版權歸原作者所有。")]
    [InlineData(
        LauncherLanguages.Japanese,
        "元作品を見る",
        "デフォルト背景画像は、Pixiv 作家 めるき（Meruki）による「初めてのゲーム」をトリミングしたものです。イラストの著作権は原作者に帰属します。")]
    public void T_WhenDefaultBackgroundCreditRequested_ReturnsLocalizedText(
        string language,
        string expectedArtworkLinkText,
        string expectedCopyrightText)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedArtworkLinkText, service.T(LocalizationKeys.DefaultBackgroundArtwork));
        Assert.Equal(expectedCopyrightText, service.T(LocalizationKeys.DefaultBackgroundCopyrightText));
    }

    [Theory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void T_WhenPreflightAndVerificationKeysRequested_ReturnsLocalizedFormattedText(string language)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.NotEqual("diskSpaceCheck", service.F(LocalizationKeys.DiskSpaceCheck, "10B", "20B"));
        Assert.NotEqual("diskSpaceInsufficientDetail", service.F(LocalizationKeys.DiskSpaceInsufficientDetail, "10B", "--"));
        Assert.NotEqual("verificationRetry", service.F(LocalizationKeys.VerificationRetry, 2, 1, 3));
        Assert.NotEqual("verificationFailed", service.F(LocalizationKeys.VerificationFailed, 2));
        using var strings = new LocalizedTextCatalog(service);
        Assert.Equal(service.T(LocalizationKeys.DiskSpaceCheck), strings["diskSpaceCheck"]);
        Assert.Equal(service.T(LocalizationKeys.VerificationFailed), strings["verificationFailed"]);
    }

    [Theory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void LocalizedTextCatalog_WhenLogFileKeysRequested_MapsLocalizedValues(string language)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);
        using var strings = new LocalizedTextCatalog(service);
        var suffix = language == LauncherLanguages.English ? "" : "." + language;
        var expected = TestRepository.ReadResx(Path.Combine(TestRepository.ResourcesPath, $"LauncherStrings{suffix}.resx"));

        foreach (var key in new[] { "logFiles", "logFilesDescription", "settingsDataDirectory", "settingsDataDirectoryDescription", "settingsGroupDataRecovery", "settingsSaving" })
            Assert.Equal(expected[key], strings[key]);
    }

    [Theory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void LocalizedTextCatalog_WhenGamePathStatusKeysRequested_MapsLocalizedValues(string language)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);
        using var strings = new LocalizedTextCatalog(service);

        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathAvailable), strings["setupWizardGamePathAvailable"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathChecking), strings["setupWizardGamePathChecking"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathCorrupted), strings["setupWizardGamePathCorrupted"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInaccessible), strings["setupWizardGamePathInaccessible"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInstalled), strings["setupWizardGamePathInstalled"]);
    }

    [Fact]
    public void LocalizedTextCatalog_WhenLanguageChanges_NotifiesIndexerBindings()
    {
        var service = new LocalizationService();
        service.SetLanguage(LauncherLanguages.English);
        using var strings = new LocalizedTextCatalog(service);
        var indexerChanged = false;
        strings.PropertyChanged += (_, eventArgs) => indexerChanged |= eventArgs.PropertyName == "Item[]";

        service.SetLanguage(LauncherLanguages.SimplifiedChinese);

        Assert.True(indexerChanged);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathAvailable), strings["setupWizardGamePathAvailable"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathChecking), strings["setupWizardGamePathChecking"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathCorrupted), strings["setupWizardGamePathCorrupted"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInaccessible), strings["setupWizardGamePathInaccessible"]);
        Assert.Equal(service.T(LocalizationKeys.SetupWizardGamePathInstalled), strings["setupWizardGamePathInstalled"]);
    }

    [Fact]
    public void T_WhenEnglishDisclaimerRequested_ReturnsQuotesWithoutEscapeCharacters()
    {
        var values = TestLocalizationHelper.ReadResx(
            Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources", "LauncherStrings.resx"));

        var disclaimer = values["aboutDisclaimerText"];

        Assert.Contains("\"Cafe Launcher\"", disclaimer, StringComparison.Ordinal);
        Assert.Contains("\"BlueArchive.Cafe\"", disclaimer, StringComparison.Ordinal);
        Assert.Contains("\"Blue Archive\"", disclaimer, StringComparison.Ordinal);
        Assert.DoesNotContain("\\\"", disclaimer, StringComparison.Ordinal);
    }

    [Fact]
    public void LocaleFiles_HaveMatchingKeys()
    {
        var resxDir = Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources");
        var english = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.resx"));
        var simplifiedChinese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.zh-Hans.resx"));
        var traditionalChinese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.zh-Hant.resx"));
        var japanese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.ja.resx"));

        Assert.Equal(
            english.Keys.OrderBy(key => key, StringComparer.Ordinal),
            simplifiedChinese.Keys.OrderBy(key => key, StringComparer.Ordinal));
        Assert.Equal(
            english.Keys.OrderBy(key => key, StringComparer.Ordinal),
            traditionalChinese.Keys.OrderBy(key => key, StringComparer.Ordinal));
        Assert.Equal(
            english.Keys.OrderBy(key => key, StringComparer.Ordinal),
            japanese.Keys.OrderBy(key => key, StringComparer.Ordinal));
    }

    [Fact]
    public void LocaleFiles_HaveMatchingFormatPlaceholders()
    {
        var resxDir = Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources");
        var english = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.resx"));
        var simplifiedChinese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.zh-Hans.resx"));
        var traditionalChinese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.zh-Hant.resx"));
        var japanese = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, "LauncherStrings.ja.resx"));

        foreach (var key in english.Keys)
        {
            var expected = GetFormatPlaceholders(english[key]);
            Assert.Equal(expected, GetFormatPlaceholders(simplifiedChinese[key]));
            Assert.Equal(expected, GetFormatPlaceholders(traditionalChinese[key]));
            Assert.Equal(expected, GetFormatPlaceholders(japanese[key]));
        }
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "Remote Manifest", "Download Source", "Resource Panel")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "远程文件清单", "下载源", "资源面板")]
    [InlineData(LauncherLanguages.TraditionalChinese, "遠端檔案清單", "下載來源", "資源面板")]
    [InlineData(LauncherLanguages.Japanese, "リモートマニフェスト", "ダウンロードソース", "リソースパネル")]
    public void T_WhenCanonicalTermsRequested_ReturnsConsistentTerminology(
        string language,
        string expectedManifest,
        string expectedDownloadSource,
        string expectedResourcePanel)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedManifest, service.T(LocalizationKeys.LaunchCheckRemoteManifest));
        Assert.Equal(expectedDownloadSource, service.T(LocalizationKeys.DownloadSource));
        Assert.Equal(expectedResourcePanel, service.T(LocalizationKeys.ResourcePanel));
    }

    [Fact]
    public void LocaleFiles_KeepKeysSortedOrdinal()
    {
        var resxDir = Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources");

        foreach (var fileName in new[] { "LauncherStrings.resx", "LauncherStrings.zh-Hans.resx", "LauncherStrings.zh-Hant.resx", "LauncherStrings.ja.resx" })
        {
            var keys = TestLocalizationHelper.ReadResx(Path.Combine(resxDir, fileName)).Keys.ToArray();

            Assert.Equal(keys.OrderBy(key => key, StringComparer.Ordinal), keys);
        }
    }

    [Fact]
    public void T_WhenChineseLocalizationItemsRequested_ReturnsEstablishedTerminology()
    {
        var service = new LocalizationService();
        service.SetLanguage(LauncherLanguages.SimplifiedChinese);
        var values = TestLocalizationHelper.ReadResx(Path.Combine(
            TestLocalizationHelper.FindProjectRoot(), "Resources", "LauncherStrings.zh-Hans.resx"));

        Assert.Equal(values["resourcePanelLocalizedVersion"], service.T(LocalizationKeys.ResourcePanelLocalizedVersion));
        Assert.Equal(values["resourcePanelMainVoice"], service.T(LocalizationKeys.ResourcePanelMainVoice));
        Assert.Equal(values["resourcePanelMedia"], service.T(LocalizationKeys.ResourcePanelMedia));
    }

    [Fact]
    public void T_WhenResourceKeyIsMissing_ReturnsSafeFallbackText()
    {
        var service = new LocalizationService();
        service.SetLanguage(LauncherLanguages.English);

        var value = service.Lookup("nonexistentLocalizationKey");

        Assert.Equal("Localization unavailable.", value);
    }

    [Fact]
    public void T_WhenResourceKeyIsMissing_RaisesApplicationFailureEvent()
    {
        var service = new LocalizationService();
        LocalizationFailureEventArgs? failure = null;
        service.LocalizationFailure += (_, eventArgs) => failure = eventArgs;

        _ = service.Lookup("nonexistentLocalizationKey");

        Assert.NotNull(failure);
        Assert.IsType<MissingManifestResourceException>(failure!.Exception);
    }

    [Fact]
    public void SetLanguage_AutoAfterManual_RestoresStartupCulture()
    {
        var savedCulture = CultureInfo.CurrentCulture;
        var savedUiCulture = CultureInfo.CurrentUICulture;
        var savedDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-GB");
            CultureInfo.CurrentUICulture = new CultureInfo("zh-HK");
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;

            var snapshot = new SystemCultureSnapshot();
            snapshot.Capture();

            var service = new LocalizationService(snapshot, new LocalDiagnostics());

            service.SetLanguage(LauncherLanguages.Japanese);

            service.SetLanguage(LauncherLanguages.Auto);
            Assert.Equal(LauncherLanguages.TraditionalChinese, service.CurrentLanguage);
            Assert.Equal("en-GB", CultureInfo.CurrentCulture.Name);
            Assert.Equal("zh-HK", CultureInfo.CurrentUICulture.Name);
            Assert.Equal("en-GB", CultureInfo.DefaultThreadCurrentCulture!.Name);
            Assert.Equal("zh-HK", CultureInfo.DefaultThreadCurrentUICulture!.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
            CultureInfo.CurrentUICulture = savedUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = savedDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
        }
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "en-US")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "zh-CN")]
    [InlineData(LauncherLanguages.TraditionalChinese, "zh-TW")]
    [InlineData(LauncherLanguages.Japanese, "ja-JP")]
    public void SetLanguage_ManualSelection_AppliesAllProcessCultureSettings(string language, string cultureName)
    {
        var savedCulture = CultureInfo.CurrentCulture;
        var savedUiCulture = CultureInfo.CurrentUICulture;
        var savedDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
        var savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            var service = new LocalizationService();

            service.SetLanguage(language);

            Assert.Equal(cultureName, CultureInfo.CurrentCulture.Name);
            Assert.Equal(cultureName, CultureInfo.CurrentUICulture.Name);
            Assert.Equal(cultureName, CultureInfo.DefaultThreadCurrentCulture!.Name);
            Assert.Equal(cultureName, CultureInfo.DefaultThreadCurrentUICulture!.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
            CultureInfo.CurrentUICulture = savedUiCulture;
            CultureInfo.DefaultThreadCurrentCulture = savedDefaultCulture;
            CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
        }
    }

    [Theory]
    [InlineData(LauncherLanguages.English, "3 files need repair (12 MB)", "ETA 1 minute")]
    [InlineData(LauncherLanguages.SimplifiedChinese, "需要修复 3 个文件（12 MB）", "预计剩余时间 1 minute")]
    [InlineData(LauncherLanguages.TraditionalChinese, "需要修復 3 個檔案（12 MB）", "預計剩餘時間 1 minute")]
    [InlineData(LauncherLanguages.Japanese, "3 個のファイルを修復する必要があります（12 MB）", "残り時間 1 minute")]
    public void F_WhenOperationProgressRequested_ReturnsLocalizedText(
        string language,
        string expectedRepairText,
        string expectedEstimatedText)
    {
        var service = new LocalizationService();
        service.SetLanguage(language);

        Assert.Equal(expectedRepairText, service.F(LocalizationKeys.RepairFilesNeeded, 3, "12 MB"));
        Assert.Equal(expectedEstimatedText, service.F(LocalizationKeys.EstimatedTimeRemaining, "1 minute"));
    }

    [Fact]
    public async Task T_WhenLanguageAppliedOffUIThread_ResolvesBySelectedLanguage()
    {
        // 生产路径回归：启动序列可能在非 UI 线程调用 SetLanguage。T() 必须按
        // CurrentLanguage 解析，而不是调用线程的 CurrentUICulture（否则 XAML 目录
        // 绑定会按系统文化回退，导致界面语言混杂、法务信息等按错误语言显示）。
        var savedUiCulture = CultureInfo.CurrentUICulture;
        var savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("zh-CN");
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;

            var service = new LocalizationService();
            await Task.Run(() => service.SetLanguage(LauncherLanguages.Japanese));

            Assert.Equal("設定", service.T(LocalizationKeys.Settings));
        }
        finally
        {
            CultureInfo.CurrentUICulture = savedUiCulture;
            CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
        }
    }

    private static string[] GetFormatPlaceholders(string value)
    {
        return Regex.Matches(value, @"\{\d+(?:[^}]*)\}")
            .Select(m => m.Value)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
    }
}
