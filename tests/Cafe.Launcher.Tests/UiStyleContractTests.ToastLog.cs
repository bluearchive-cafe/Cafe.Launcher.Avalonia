using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

// Toast and log viewer invariants: severity localization consistency,
// list virtualization, toast z-index ownership, and hit-testing.
public sealed partial class UiStyleContractTests
{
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

    [Fact]
    public void LogViewer_UsesVirtualizedListBox()
    {
        var list = FindSingle(LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml"), "ListBox", "log-entry-list");
        AssertAttributes(list, ("ItemsSource", "{Binding LogViewer.FilteredEntries}"));
        Assert.DoesNotContain(list.Elements(), e => e.Name.LocalName == "ListBox.ItemsPanel");
    }

    [Fact]
    public void ToastLayer_UsesLauncherConstantsZIndex()
    {
        var mainWindow = LoadPresentationXaml("Views/MainWindow.axaml");
        AssertAttributes(FindSingle(mainWindow, "MainWindowToastOverlay"), ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexToast}"));
        Assert.DoesNotContain("ZIndex=", File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowToastOverlay.axaml")), StringComparison.Ordinal);
        Assert.DoesNotContain("ZIndex=\"1000\"", mainWindow.Root!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ToastHost_AllowsHitTestingSoDismissButtonCanReceiveClicks()
    {
        var styles = LoadPresentationXaml("Views/Styles/Toast.axaml");
        AssertStyleSetters(styles, "Grid.toast-host", ("IsHitTestVisible", "True"));
        AssertStyleSetters(styles, "Button.toast-close", ("Opacity", "1"));
    }
}
