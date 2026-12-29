using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

// Localization contracts: fixed-English-literal scanner over user-facing attributes
// and cross-surface severity wording consistency across .resx locales.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void ViewsAndControls_UserFacingTextHasNoFixedEnglishLiterals()
    {
        var violations = ProjectMarkupFiles()
            .SelectMany(relativePath => FindFixedEnglishLiterals(
                XDocument.Load(TestRepository.FromPresentationRoot(relativePath), LoadOptions.SetLineInfo),
                relativePath))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(violations);
    }

    [Theory]
    [InlineData("Title")]
    [InlineData("OnContent")]
    [InlineData("OffContent")]
    [InlineData("AutomationProperties.Name")]
    [InlineData("Description")]
    [InlineData("Message")]
    [InlineData("CancelText")]
    [InlineData("ConfirmText")]
    [InlineData("CloseToolTip")]
    public void FixedEnglishScanner_UserFacingAttributeLiteral_IsReported(string attributeName)
    {
        var document = XDocument.Parse(
            $"<Control xmlns=\"https://github.com/avaloniaui\" {attributeName}=\"Hardcoded English\" />",
            LoadOptions.SetLineInfo);

        var violation = Assert.Single(FindFixedEnglishLiterals(document, "fixture.axaml"));
        Assert.Contains($"{attributeName}=\"Hardcoded English\"", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void FixedEnglishScanner_BindingsAndDesignNamespacePreview_AreIgnored()
    {
        var document = XDocument.Parse(
            """
            <Panel xmlns="https://github.com/avaloniaui"
                   xmlns:d="http://schemas.microsoft.com/expression/blend/2008">
                <SettingRow Title="{Binding LocalizedTitle}"
                            Description="{Binding LocalizedDescription}" />
                <TextBlock d:Text="English design preview" />
                <d:Preview Text="English preview text"
                           Title="English preview title" />
            </Panel>
            """,
            LoadOptions.SetLineInfo);

        Assert.Empty(FindFixedEnglishLiterals(document, "fixture.axaml"));
    }

    [Theory]
    [InlineData("LauncherStrings.resx")]
    [InlineData("LauncherStrings.ja.resx")]
    [InlineData("LauncherStrings.zh-Hans.resx")]
    [InlineData("LauncherStrings.zh-Hant.resx")]
    public void LogSeverityNames_MatchBetweenViewerFiltersAndSettings(string resxFile)
    {
        var values = TestRepository.ReadResx(TestRepository.FromPresentationRoot($"Resources/{resxFile}"));
        foreach (var (filterKey, settingKey) in new (string, string)[]
        {
            ("logFilterVerbose", "logLevelVerbose"), ("logFilterDebug", "logLevelDebug"),
            ("logFilterInfo", "logLevelInformation"), ("logFilterWarn", "logLevelWarning"),
            ("logFilterError", "logLevelError"), ("logFilterFatal", "logLevelFatal")
        })
            Assert.Equal(values[settingKey], values[filterKey]);
    }
}
