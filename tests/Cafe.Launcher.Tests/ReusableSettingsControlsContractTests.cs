using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Controls;
using Material.Icons;

namespace Cafe.Launcher.Tests;

public sealed class ReusableSettingsControlsContractTests
{
    private static readonly string[] SettingsSections =
    [
        "SettingsGeneralSection.axaml",
        "SettingsGameSection.axaml",
        "SettingsDownloadNetworkSection.axaml",
        "SettingsAppearanceSection.axaml",
        "SettingsAdvancedSection.axaml"
    ];

    [Fact]
    public void SettingsSections_UseSettingSelectForSimpleOptionRows()
    {
        var documents = SettingsSections
            .Select(file => XDocument.Load(TestRepository.FromPresentationRoot($"Views/{file}")))
            .ToArray();

        Assert.All(
            documents,
            document => Assert.Contains(
                document.Descendants(),
                element => element.Name.LocalName == "SettingSelect"));

        var directSettingCombos = documents
            .SelectMany(document => document.Descendants())
            .Where(element => element.Name.LocalName == "ComboBox")
            .Where(element => element.Attribute("Classes")?.Value == "setting-control")
            .ToArray();

        // The appearance page keeps one direct ComboBox for the four theme-color sources,
        // whose items need a resolved-color dot; shorter enumerations use segmented buttons.
        var themeColorCombo = Assert.Single(directSettingCombos);
        Assert.Equal(
            "{Binding Code, DataType={x:Type models:SelectableOption}}",
            themeColorCombo.Attribute("SelectedValueBinding")?.Value);
        Assert.Contains(
            themeColorCombo.Descendants(),
            element => element.Name.LocalName == "DataTemplate"
                && element.Attribute(XName.Get("DataType", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "models:ThemeColorOption");
        Assert.Contains(
            documents.SelectMany(document => document.Descendants()),
            element => element.Name.LocalName == "RadioButton"
                && element.Attribute("Classes")?.Value == "segment-option");
    }

    [Fact]
    public void SettingRowSubclasses_InheritSettingRowDirectlyWithoutWrapperMarkup()
    {
        Assert.True(typeof(SettingSelect).IsSubclassOf(typeof(SettingRow)));
        Assert.True(typeof(SettingSwitch).IsSubclassOf(typeof(SettingRow)));
        Assert.True(typeof(SettingCheckBox).IsSubclassOf(typeof(SettingRow)));
        Assert.True(typeof(SettingActionRow).IsSubclassOf(typeof(Button)));

        Assert.False(File.Exists(TestRepository.FromPresentationRoot("Controls/SettingSelect.axaml")));
        Assert.False(File.Exists(TestRepository.FromPresentationRoot("Controls/SettingSwitch.axaml")));
        Assert.False(File.Exists(TestRepository.FromPresentationRoot("Controls/SettingCheckBox.axaml")));
    }

    [Fact]
    public void SettingCheckBox_UsedByLogExportForm()
    {
        var logExportView = XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowLogExportOverlay.axaml"));
        Assert.Contains(logExportView.Descendants(), e => e.Name.LocalName == "SettingCheckBox");
    }

    [Fact]
    public void SettingSwitch_UsedAcrossSettingsSections()
    {
        var viewsUsingSettingSwitch = new[]
        {
            "Views/SettingsGeneralSection.axaml",
            "Views/SettingsGameSection.axaml",
            "Views/SettingsDownloadNetworkSection.axaml",
            "Views/SettingsAdvancedSection.axaml"
        };
        foreach (var path in viewsUsingSettingSwitch)
        {
            var view = XDocument.Load(TestRepository.FromPresentationRoot(path));
            Assert.Contains(view.Descendants(), e => e.Name.LocalName == "SettingSwitch");
        }
    }

    [Fact]
    public void SettingActionRow_UsedAcrossSettingsAndAboutNavigationRows()
    {
        var viewsUsingActionRow = new[]
        {
            "Views/SettingsGameSection.axaml",
            "Views/SettingsAdvancedSection.axaml",
            "Views/SettingsAboutSection.axaml"
        };
        foreach (var path in viewsUsingActionRow)
        {
            var view = XDocument.Load(TestRepository.FromPresentationRoot(path));
            var rows = view.Descendants().Where(e => e.Name.LocalName == "SettingActionRow").ToArray();
            Assert.NotEmpty(rows);
            Assert.All(rows, row =>
            {
                Assert.False(string.IsNullOrWhiteSpace(row.Attribute("IconKind")?.Value));
                Assert.False(string.IsNullOrWhiteSpace(row.Attribute("Title")?.Value));
                Assert.False(string.IsNullOrWhiteSpace(row.Attribute("Command")?.Value));
                Assert.False(string.IsNullOrWhiteSpace(row.Attribute("AutomationProperties.Name")?.Value));
            });
        }
    }
}
