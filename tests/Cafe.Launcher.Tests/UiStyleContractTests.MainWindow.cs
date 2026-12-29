namespace Cafe.Launcher.Tests;

// MainWindow shell invariants: application-scoped styles, compiled typed
// DataTemplate bindings, viewport resize constraints, and draft-path isolation.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void SharedLauncherStyles_AreApplicationScopedForSplitViews()
    {
        const string source = "avares://Cafe.Launcher.UI/Views/MainWindow.Styles.axaml";
        Assert.Contains(LoadHostXaml("App.axaml").Descendants(), e => e.Name.LocalName == "StyleInclude" && e.Attribute("Source")?.Value == source);
        Assert.DoesNotContain(LoadPresentationXaml("Views/MainWindow.axaml").Descendants(), e => e.Name.LocalName == "StyleInclude" && e.Attribute("Source")?.Value == source);
    }

    [Fact]
    public void LauncherSettings_JsonProperties_AreExplicitNonGeneratedDeclarations()
    {
        var source = File.ReadAllText(TestRepository.FromCoreRoot("Models/LauncherSettings.cs"));
        Assert.DoesNotContain("[property:", source, StringComparison.Ordinal);
        Assert.DoesNotContain("[ObservableProperty]", source, StringComparison.Ordinal);
        Assert.Contains("public sealed class LauncherSettings", source, StringComparison.Ordinal);
        Assert.DoesNotContain("partial class LauncherSettings", source, StringComparison.Ordinal);
        Assert.Contains("[JsonPropertyName(\"gamePath\")]", source, StringComparison.Ordinal);
        Assert.Contains("public string GamePath", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SplitViewDataTemplates_UseTypedRootBindings()
    {
        foreach (var path in new[] { "Views/MainWindowDialogsOverlay.axaml", "Views/MainWindowToastOverlay.axaml", "Views/SettingsAppearanceSection.axaml" })
        {
            var markup = File.ReadAllText(TestRepository.FromPresentationRoot(path));
            Assert.DoesNotContain("DataContext.", markup, StringComparison.Ordinal);
            Assert.DoesNotContain("$parent[UserControl].DataContext.", markup, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MainWindow_IsResizableWithMinimumViewportConstraints()
    {
        var window = Assert.IsType<XElement>(LoadPresentationXaml("Views/MainWindow.axaml").Root);
        AssertAttributes(window,
            ("CanResize", "True"),
            ("MinWidth", "{StaticResource Launcher.Layout.Window.MinWidth}"),
            ("MinHeight", "{StaticResource Launcher.Layout.Window.MinHeight}"));
    }

    [Fact]
    public void GameTaskDialog_PathDoesNotBindSettingsEditor()
    {
        var view = File.ReadAllText(TestRepository.FromPresentationRoot("Views/GameTaskDialog.axaml"));
        var card = File.ReadAllText(TestRepository.FromPresentationRoot("Views/GameTaskCard.axaml"));
        Assert.Contains("Operations.InstallPathDraft", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Settings.Editor", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Settings.Editor", view, StringComparison.Ordinal);
    }
}
