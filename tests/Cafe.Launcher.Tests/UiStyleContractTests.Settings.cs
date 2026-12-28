namespace Cafe.Launcher.Tests;

// Settings workspace contracts: category sections, navigation list, surface
// blueprint, appearance/about sections, and transactional footer actions.
public sealed partial class UiStyleContractTests
{
    [Theory]
    [InlineData("SettingsDownloadNetworkSection",
        "settingsGroupDownload|settingsGroupNetwork",
        "downloadSource|downloadSpeedLimit|proxy|enableHttp2|networkProbe")]
    [InlineData("SettingsAdvancedSection",
        "settingsGroupDiagnostics|settingsGroupNetworkCompatibility|settingsGroupDataRecovery",
        "logLevel|logFiles|allowBlockedNetworkAddresses|preferencesTitle|resetSettingsConfirm")]
    public void SettingsGroups_KeepCommonTasksBeforeConnectionAndRecovery(string section, string groupKeys, string rowKeys)
    {
        var document = LoadPresentationXaml($"Views/{section}.axaml");
        var groups = document.Descendants().Where(element => HasClass(element, "settings-group")).ToArray();
        var expectedGroups = groupKeys.Split('|');
        Assert.Equal(expectedGroups.Length, groups.Length);
        Assert.Equal(expectedGroups.Select(key => $"{{Binding Shell.I18n[{key}]}}"),
            groups.Select(group => group.Elements().First().Attribute("Text")?.Value));
        Assert.Equal(rowKeys.Split('|').Select(key => $"{{Binding Shell.I18n[{key}]}}"),
            groups.SelectMany(group => group.Descendants().Where(element => element.Name.LocalName is "SettingRow" or "SettingSelect" or "SettingSwitch" or "SettingCheckBox"))
                .Select(row => row.Attribute("Title")?.Value));
        foreach (var group in groups)
        {
            var card = Assert.Single(group.Elements(), element => element.Name.LocalName == "Border" && HasClass(element, "settings-section-card"));
            var firstItem = card.Elements().Single().Elements().First();
            if (firstItem.Name.LocalName is "SettingRow" or "SettingSelect" or "SettingSwitch" or "SettingCheckBox")
                Assert.Equal("False", firstItem.Attribute("ShowTopDivider")?.Value);
            else
                Assert.True(firstItem.Name.LocalName == "Button" && HasClass(firstItem, "settings-action-row"));
        }
    }

    [Fact]
    public void SettingsSections_OwnEachBindingExactlyOnceAndUseCompiledBindings()
    {
        Dictionary<string, string[]> expectedBindings = new(StringComparer.Ordinal)
        {
            ["SettingsGeneralSection"] =
            [
                "Settings.Editor.Current.Language", "Settings.Editor.Current.CloseBehavior",
                "Settings.Editor.Current.AfterLaunchBehavior", "Settings.Editor.Current.StatusDetailMode",
                "Settings.Editor.Current.ShowRemoteContentCard", "Settings.Editor.Current.UpdateChannel"
            ],
            ["SettingsGameSection"] =
            [
                "Settings.GamePathDisplay", "Settings.Editor.Current.LaunchCheckMode",
                "Settings.Editor.Current.GameWindowMode", "Settings.Editor.Current.GameWindowSizeMode",
                "Settings.Editor.Current.GameWindowWidth", "Settings.Editor.Current.GameWindowHeight",
                "Settings.IsGameWindowedModeSelected", "Settings.IsGameWindowCustomSizeSelected",
                "Settings.Editor.Current.GameRuntime.RunnerPath", "Settings.Editor.Current.GameRuntime.PrefixPath",
                "Settings.Editor.Current.GameRuntime.ProtonPath", "Settings.GameRuntime.ChoosePrefixPathCommand",
                "Settings.GameRuntime.ChooseProtonPathCommand", "Settings.GameRuntime.HasBuilds",
                "Settings.GameRuntime.Builds", "Settings.GameRuntime.SelectedBuild",
                "Settings.GameRuntime.BuildDiscoveryFailed", "Settings.GameRuntime.IsStatusRefreshing",
                "Settings.GameRuntime.RefreshStatusCommand", "Operations.OpenGameFolderCommand",
                "Operations.RequestRepairCommand", "Operations.RequestUninstallCommand",
                "Settings.Editor.Current.RecordActivity", "Tools.OpenReportPanelCommand"
            ],
            ["SettingsDownloadNetworkSection"] =
            [
                "Settings.Editor.Current.ProxyMode", "Settings.Editor.Current.PatchUrlGroup",
                "Settings.Editor.Current.DownloadSpeedLimit"
            ],
            ["SettingsAppearanceSection"] =
            [
                "Settings.Editor.Current.ThemeMode", "Settings.Editor.Current.MotionMode",
                "Settings.Editor.Current.ThemeColorMode", "Settings.Editor.Current.BackgroundSource",
                "Settings.Editor.Current.BackgroundFit", "Settings.Editor.Current.NeutralColorStrategy",
                "Settings.Appearance.ThemeColorPaletteItems", "Settings.Appearance.SelectedCustomThemeColor",
                "Settings.Appearance.SelectedBackgroundFillColor", "Settings.ChooseBackgroundFileCommand",
                "Settings.ChooseBackgroundFolderCommand", "Settings.ClearBackgroundCommand",
                "Settings.Appearance.IsWallpaperThemeColorSelected",
                "Settings.Appearance.IsCustomThemeColorSelected",
                "Settings.Appearance.IsBackgroundFitSelected",
                "Settings.Appearance.IsCustomBackgroundSelected"
            ],
            ["SettingsAdvancedSection"] =
            [
                "Settings.Editor.Current.LogLevel", "Settings.Editor.Current.AllowBlockedNetworkAddresses",
                "LogViewer.OpenCommand", "LogExport.OpenCommand", "WindowChrome.OpenDataDirectoryCommand"
            ],
            ["SettingsAboutSection"] =
            [
                "Settings.CheckForUpdatesCommand", "WindowChrome.OpenAboutOfficialSiteCommand",
                "WindowChrome.OpenHelpDocsCommand", "WindowChrome.OpenGitHubRepositoryCommand",
                "WindowChrome.OpenIssueTrackerCommand", "WindowChrome.OpenTermsOfServiceCommand",
                "WindowChrome.OpenPrivacyPolicyCommand", "WindowChrome.OpenDefaultBackgroundArtworkCommand",
                "WindowChrome.OpenDecemberEighthBackgroundArtworkCommand"
            ]
        };

        var sectionTexts = expectedBindings.Keys.ToDictionary(
            name => name,
            name => File.ReadAllText(TestRepository.FromPresentationRoot($"Views/{name}.axaml")),
            StringComparer.Ordinal);
        var allSectionText = string.Join(Environment.NewLine, sectionTexts.Values);

        Dictionary<string, int> segmentedBindings = new(StringComparer.Ordinal)
        {
            ["Settings.Editor.Current.CloseBehavior"] = 2,
            ["Settings.Editor.Current.StatusDetailMode"] = 2,
            ["Settings.Editor.Current.UpdateChannel"] = 2,
            ["Settings.Editor.Current.PatchUrlGroup"] = 2,
            ["Settings.Editor.Current.ThemeMode"] = 3,
            ["Settings.Editor.Current.BackgroundSource"] = 3,
            ["Settings.Editor.Current.BackgroundFit"] = 3,
            ["Settings.Appearance.IsWallpaperThemeColorSelected"] = 2,
            ["Settings.Editor.Current.NeutralColorStrategy"] = 2
        };

        foreach (var (sectionName, bindings) in expectedBindings)
        {
            var text = sectionTexts[sectionName];
            Assert.Contains("x:DataType=\"vm:MainWindowViewModel\"", text, StringComparison.Ordinal);
            foreach (var binding in bindings)
            {
                Assert.Contains(binding, text, StringComparison.Ordinal);
                Assert.Equal(
                    segmentedBindings.GetValueOrDefault(binding, 1),
                    Regex.Count(allSectionText, Regex.Escape(binding), RegexOptions.CultureInvariant));
            }
        }
    }

    [Fact]
    public void SettingsOverlay_ReferencesSixCategorySectionsAndResponsiveWorkspace()
    {
        var overlay = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowSettingsOverlay.axaml"));
        var document = XDocument.Parse(overlay);

        foreach (var (sectionName, visibility) in new (string, string)[]
        {
            ("SettingsGeneralSection", "Settings.IsGeneralCategorySelected"),
            ("SettingsGameSection", "Settings.IsGameCategorySelected"),
            ("SettingsDownloadNetworkSection", "Settings.IsDownloadNetworkCategorySelected"),
            ("SettingsAppearanceSection", "Settings.IsAppearanceCategorySelected"),
            ("SettingsAdvancedSection", "Settings.IsAdvancedCategorySelected"),
            ("SettingsAboutSection", "Settings.IsAboutCategorySelected")
        })
        {
            Assert.Single(document.Descendants(), element =>
                element.Name.LocalName == sectionName
                && element.Attribute("IsVisible")?.Value == $"{{Binding {visibility}}}");
        }

        Assert.DoesNotContain("Settings.Editor.Current", overlay, StringComparison.Ordinal);
        Assert.DoesNotContain("settings-row", overlay, StringComparison.Ordinal);

        var surface = document.Descendants().Single(e => e.Name.LocalName == "DialogSurface");
        Assert.True(HasClass(surface, "settings-surface"));
        Assert.True(HasClass(surface, "motion-surface"));
        AssertAttributes(surface,
            ("Form", "Panel"), ("Width", null), ("Height", null), ("Title", null), ("HeaderIcon", null),
            ("MaxWidth", "{StaticResource Launcher.Layout.Settings.MaxWidth}"),
            ("MaxHeight", "{StaticResource Launcher.Layout.Settings.MaxHeight}"));

        var workspace = document.Descendants().Single(e => e.Name.LocalName == "Grid" && HasClass(e, "settings-workspace"));
        AssertAttributes(workspace, ("ColumnDefinitions", "Auto,*"));

        var navigationPane = workspace.Descendants().Single(e => e.Name.LocalName == "Grid" && HasClass(e, "settings-navigation-pane"));
        AssertAttributes(navigationPane, ("Width", "{StaticResource Launcher.Component.Settings.Navigation.Width}"));

        var navigation = workspace.Descendants().Single(e => e.Name.LocalName == "ListBox" && HasClass(e, "settings-navigation"));
        AssertAttributes(navigation,
            ("ItemsSource", "{Binding Settings.Options.SettingsCategories}"),
            ("SelectedValue", "{Binding Settings.SelectedCategory, Mode=TwoWay}"),
            ("FocusAdorner", "{x:Null}"),
            ("SelectedValueBinding", "{Binding Code}"),
            ("ScrollViewer.VerticalScrollBarVisibility", "Hidden"),
            ("ScrollViewer.HorizontalScrollBarVisibility", "Disabled"),
            ("IsEnabled", "{Binding Settings.IsSaving, Converter={x:Static BoolConverters.Not}}"));

        var categoryName = navigation.Descendants().Single(e => e.Name.LocalName == "DataTemplate")
            .Descendants().Single(e => e.Name.LocalName == "TextBlock");
        AssertAttributes(categoryName, ("Text", "{Binding DisplayName}"), ("AutomationProperties.Name", "{Binding DisplayName}"));

        var navigationHeader = document.Descendants().Single(e => HasClass(e, "settings-navigation-header"));
        Assert.DoesNotContain(navigationHeader.Descendants(), e => e.Name.LocalName == "MaterialIcon");

        foreach (var (kind, cls) in new[] { ("{Binding IconKind}", "settings-navigation-icon-outline"), ("{Binding SelectedIconKind}", "settings-navigation-icon-filled") })
        {
            var icon = document.Descendants().Single(e => e.Name.LocalName == "MaterialIcon" && e.Attribute("Kind")?.Value == kind);
            AssertAttributes(icon, ("Width", "{StaticResource Launcher.Icon.Md}"), ("Height", "{StaticResource Launcher.Icon.Md}"), ("Classes", cls));
        }

        var content = workspace.Descendants().Single(e => e.Name.LocalName == "Grid" && HasClass(e, "settings-content"));
        AssertAttributes(content, ("RowDefinitions", "*,Auto"));

        var contentHeading = content.Descendants().Single(e => HasClass(e, "settings-content-heading"));
        AssertAttributes(contentHeading.Parent!, ("RowDefinitions", "Auto,*"));
        Assert.Single(contentHeading.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "content-header-action"));

        var categoryHeadingCopy = content.Descendants().Single(e => HasClass(e, "settings-content-heading-copy"));
        AssertAttributes(categoryHeadingCopy, ("DataContext", "{Binding SelectedItem, ElementName=SettingsNavigation}"));
        Assert.Equal("models:SettingOption", categoryHeadingCopy.Attributes().Single(a => a.Name.LocalName == "DataType").Value);

        var categoryTitle = content.Descendants().Single(e => e.Name.LocalName == "TextBlock" && HasClass(e, "category-title"));
        AssertAttributes(categoryTitle, ("Text", "{Binding DisplayName}"), ("AutomationProperties.Name", "{Binding DisplayName}"));

        var scrollViewer = content.Descendants().Single(e => e.Name.LocalName == "ScrollViewer");
        Assert.True(HasClass(scrollViewer, "settings-content-scroll"));
        AssertAttributes(scrollViewer, ("VerticalScrollBarVisibility", "Auto"), ("HorizontalScrollBarVisibility", "Disabled"));
        Assert.Single(scrollViewer.Descendants(), e => HasClass(e, "settings-sections"));
        Assert.DoesNotContain(scrollViewer.Descendants(), e => HasClass(e, "settings-content-heading"));
        Assert.DoesNotContain(scrollViewer.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "dialog-close"));

        foreach (var forbiddenClass in new[] { "category-subtitle", "settings-status-summary", "settings-content-header", "dialog-header" })
        {
            Assert.DoesNotContain(document.Descendants(), e => HasClass(e, forbiddenClass));
        }
    }

    [Fact]
    public void SettingsWorkspaceStyles_UseSemanticBrushesAndDesignTokens()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var dialogSurfaceStyles = LoadPresentationXaml("Views/Styles/DialogSurface.axaml");

        AssertStyleSetters(styles, "Grid.settings-workspace",
            ("ColumnSpacing", "{StaticResource Launcher.Spacing.None}"),
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "ListBox.settings-navigation",
            ("Background", "{DynamicResource Launcher.Color.Surface}"),
            ("BorderBrush", "{StaticResource Launcher.Color.Transparent}"),
            ("BorderThickness", "{StaticResource Launcher.Spacing.Thickness.None}"),
            ("Padding", "{StaticResource Launcher.Component.Settings.Navigation.List.Padding}"));
        AssertStyleSetters(styles, "Grid.settings-navigation-pane",
            ("Background", "{DynamicResource Launcher.Color.Surface}"));
        AssertStyleSetters(styles, "Border.settings-navigation-header",
            ("Background", "{DynamicResource Launcher.Color.Surface}"),
            ("Padding", "{StaticResource Launcher.Component.Settings.Navigation.Header.Padding}"));
        AssertStyleSetters(styles, "Border.settings-content-padding",
            ("Padding", "{StaticResource Launcher.Component.Settings.Content.Padding}"));
        AssertStyleSetters(styles, "Border.settings-content-actions",
            ("Padding", "{StaticResource Launcher.Component.Settings.Footer.Padding}"));
        AssertStyleSetters(dialogSurfaceStyles, "controls|DialogSurface.settings-surface:panel /template/ Border#PART_FooterBand",
            ("IsVisible", "False"));
        AssertStyleSetters(styles, "Button.dialog-close.content-header-action",
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "Border.settings-navigation-header > StackPanel.dialog-title-row",
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "ListBox.settings-navigation > ListBoxItem",
            ("Theme", "{StaticResource Launcher.Component.Settings.NavItem.Theme}"));
        AssertStyleSetters(styles, "ListBox.settings-navigation > ListBoxItem materialIcons|MaterialIcon.settings-navigation-icon-filled", ("IsVisible", "False"));
        AssertStyleSetters(styles, "ListBox.settings-navigation > ListBoxItem:selected materialIcons|MaterialIcon.settings-navigation-icon-outline", ("IsVisible", "False"));
        AssertStyleSetters(styles, "ListBox.settings-navigation > ListBoxItem:selected materialIcons|MaterialIcon.settings-navigation-icon-filled", ("IsVisible", "True"));

        var navTheme = GetControlThemeSetters(styles, "Launcher.Component.Settings.NavItem.Theme");
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.None}", navTheme["BorderThickness"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", navTheme["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Radius.Full}", navTheme["CornerRadius"]);
        Assert.Equal("{StaticResource Launcher.Component.Settings.Navigation.Item.Margin}", navTheme["Margin"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", navTheme["MinHeight"]);
        Assert.Equal("{StaticResource Launcher.Component.Settings.Navigation.Item.Padding}", navTheme["Padding"]);
        Assert.Equal("{StaticResource Launcher.Typography.FontWeight.Strong}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.NavItem.Theme", "^:selected")["FontWeight"]);
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.NavItem.Theme", "^:focus-visible /template/ Border#NavItemFocus")["BorderBrush"]);
        Assert.Equal("{DynamicResource Launcher.Color.OnSecondaryContainer}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.NavItem.Theme", "^:selected:focus-visible /template/ Border#NavItemFocus")["BorderBrush"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.NavItem.Theme", "^:disabled")["Foreground"]);
        AssertStyleSetters(styles, "Grid.settings-content",
            ("RowSpacing", null),
            ("Background", "{DynamicResource Launcher.Color.Dialog.Background}"));
        AssertStyleSetters(styles, "Border.control-panel", ("Background", "{StaticResource Launcher.Color.ControlPanel.Gradient}"));
        AssertStyleSetters(styles, "StackPanel.settings-content-heading-copy", ("Spacing", "{StaticResource Launcher.Spacing.Xs}"));
        AssertStyleSetters(styles, "StackPanel.settings-sections", ("Spacing", "{StaticResource Launcher.Spacing.None}"));
        AssertStyleSetters(styles, "StackPanel.settings-group", ("MaxWidth", null), ("HorizontalAlignment", null));
        AssertStyleSetters(styles, "TextBlock.group-title", ("FontSize", "{StaticResource Launcher.Typography.FontSize.Body.Md}"));
        AssertStyleSetters(styles, "Grid.settings-row",
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"),
            ("MinHeight", "{StaticResource Launcher.Component.Settings.Row.MinHeight}"));
        AssertStyleSetters(styles, "Border.settings-row-divider",
            ("BorderBrush", "{DynamicResource Launcher.Color.Card.Border}"),
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
        Assert.DoesNotContain(styles.Descendants(), e => HasClass(e, "settings-content-divider"));

        var app = LoadHostXaml("App.axaml");
        Assert.Equal("16,16,16,4", GetResourceValue(app, "Launcher.Component.Settings.Navigation.Header.Padding"));
        Assert.Equal("16,16,0,16", GetResourceValue(app, "Launcher.Component.Settings.Content.Padding"));
        Assert.Equal("0,0,16,0", GetResourceValue(app, "Launcher.Component.Settings.Content.Scroll.Padding"));
        Assert.Equal("24,8,16,20", GetResourceValue(app, "Launcher.Component.Settings.Footer.Padding"));

        foreach (var (state, bg, fg) in new (string, string, string)[]
        {
            ("^:pointerover", "{DynamicResource Launcher.Color.Button.Flat.Hover}", "{DynamicResource Launcher.Text.Primary}"),
            ("^:pressed", "{DynamicResource Launcher.Color.Button.Flat.Pressed}", "{DynamicResource Launcher.Text.Primary}"),
            ("^:selected", "{DynamicResource Launcher.Color.SecondaryContainer}", "{DynamicResource Launcher.Color.OnSecondaryContainer}"),
            ("^:selected:pointerover", "{DynamicResource Launcher.Color.SecondaryContainer.Hover}", "{DynamicResource Launcher.Color.OnSecondaryContainer.Hover}"),
            ("^:selected:pressed", "{DynamicResource Launcher.Color.SecondaryContainer.Pressed}", "{DynamicResource Launcher.Color.OnSecondaryContainer.Pressed}")
        })
        {
            var setters = GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.NavItem.Theme", state);
            Assert.Equal(bg, setters["Background"]);
            Assert.Equal(fg, setters["Foreground"]);
        }
    }

    [Fact]
    public void GeneralAndAppearanceSections_KeepGroupOrderAndColorControls()
    {
        var general = LoadPresentationXaml("Views/SettingsGeneralSection.axaml");
        var generalGroups = general.Descendants().Where(e => e.Name.LocalName == "StackPanel" && HasClass(e, "settings-group")).ToArray();
        Assert.Equal(
            ["{Binding Shell.I18n[settingsGroupAppPreferences]}", "{Binding Shell.I18n[settingsGroupDisplay]}", "{Binding Shell.I18n[settingsGroupUpdates]}"],
            generalGroups.Select(g => g.Elements().First(e => e.Name.LocalName == "TextBlock").Attribute("Text")?.Value));

        var appearance = LoadPresentationXaml("Views/SettingsAppearanceSection.axaml");
        var appearanceGroups = appearance.Descendants().Where(e => e.Name.LocalName == "StackPanel" && HasClass(e, "settings-group")).ToArray();
        Assert.Equal(4, appearanceGroups.Length);
        Assert.Equal(
            ["{Binding Shell.I18n[settingsGroupThemeMotion]}", "{Binding Shell.I18n[settingsGroupBackground]}", "{Binding Shell.I18n[settingsGroupThemeColor]}"],
            appearanceGroups.Take(3).Select(g => g.Elements().First().Attribute("Text")?.Value));

        var advanced = appearanceGroups[3].Descendants().Single(e => e.Name.LocalName == "Expander");
        AssertAttributes(advanced, ("IsExpanded", "{Binding Settings.Appearance.IsAdvancedColorExpanded, Mode=TwoWay}"));
        Assert.Equal(2, advanced.Descendants().Count(e => e.Name.LocalName == "SettingSelect"));
        var neutralRow = Assert.Single(advanced.Descendants(), e =>
            e.Name.LocalName == "SettingRow" && e.Attribute("Title")?.Value == "{Binding Shell.I18n[neutralColorStrategy]}");
        AssertAttributes(neutralRow,
            ("Hint", "{Binding Shell.I18n[neutralColorStrategySeedFollowingHint]}"),
            ("IsHintVisible", "{Binding Settings.Appearance.IsSeedFollowingNeutralStrategySelected}"));
        Assert.DoesNotContain(appearance.Descendants(), e => HasClass(e, "settings-neutral-hint"));
        Assert.Single(appearance.Descendants(), e => e.Name.LocalName == "Expander");
        Assert.Single(appearance.Descendants(), e => e.Name.LocalName == "Image");

        var palette = appearance.Descendants().Single(e =>
            e.Name.LocalName == "ItemsControl" && e.Attribute("ItemsSource")?.Value == "{Binding Settings.Appearance.ThemeColorPaletteItems}");
        AssertAttributes(palette, ("Width", "{StaticResource Launcher.Layout.Appearance.Preview.Width}"));
    }

    [Theory]
    [InlineData("Views/SettingsAppearanceSection.axaml", 11, 4, "SettingsThemeMode|SettingsBackgroundSource|SettingsBackgroundFit|SettingsNeutralColorStrategy")]
    [InlineData("Views/SettingsGeneralSection.axaml", 6, 3, "SettingsCloseBehavior|SettingsStatusDetailMode|SettingsUpdateChannel")]
    [InlineData("Views/SettingsDownloadNetworkSection.axaml", 2, 1, "SettingsDownloadSource")]
    public void SettingsSections_ShortEnumsUseSharedSegmentedButtons(
        string sectionPath,
        int expectedSegments,
        int expectedGroups,
        string expectedGroupNames)
    {
        var segmentedStyles = LoadPresentationXaml("Views/Styles/Segmented.axaml");
        var template = segmentedStyles.Descendants().Single(e =>
            e.Name.LocalName == "ControlTemplate" && e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "SegmentedOptionTemplate"));
        Assert.Contains(template.Descendants(), e => HasClass(e, "segment-content"));
        Assert.Contains(template.Descendants(), e => e.Name.LocalName == "MaterialIcon" && HasClass(e, "segment-check"));

        var document = LoadPresentationXaml(sectionPath);
        var segments = document.Descendants()
            .Where(e => e.Name.LocalName == "RadioButton" && HasClass(e, "segment-option"))
            .ToArray();

        Assert.Equal(expectedSegments, segments.Length);
        Assert.Equal(expectedGroupNames.Split('|'), segments.Select(s => s.Attribute("GroupName")?.Value).Distinct());
        Assert.All(segments, segment =>
        {
            Assert.Contains("SegmentOptionConverter.Instance", segment.Attribute("IsChecked")?.Value ?? "", StringComparison.Ordinal);
            Assert.Contains("Shell.I18n[", segment.Attribute("Content")?.Value ?? "", StringComparison.Ordinal);
            Assert.Contains("Shell.I18n[", segment.Attribute("AutomationProperties.Name")?.Value ?? "", StringComparison.Ordinal);
        });
        Assert.Equal(expectedGroups, document.Descendants().Count(e => e.Name.LocalName == "SegmentedGroup"));
        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "segmented"));
        Assert.DoesNotContain(document.Descendants(), e => HasClass(e, "segmented-divider"));
        Assert.All(segments, segment => Assert.Equal("SegmentedGroup", segment.Parent?.Name.LocalName));

        if (sectionPath == "Views/SettingsAppearanceSection.axaml")
        {
            var themeColorCombo = document.Descendants().Single(e => e.Name.LocalName == "ComboBox");
            Assert.Contains(themeColorCombo.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "theme-color-dot"));
        }
        else if (sectionPath == "Views/SettingsGeneralSection.axaml")
        {
            Assert.Contains(document.Descendants(), e =>
                e.Name.LocalName == "SettingSelect" && e.Attribute("ItemsSource")?.Value == "{Binding Settings.Options.AfterLaunchBehavior}");
        }
        else
        {
            Assert.Equal(2, document.Descendants().Count(e => e.Name.LocalName == "SettingSelect"));
        }
    }

    [Fact]
    public void AboutSection_LayoutLegalLinksAndIdentityCard_MatchContract()
    {
        var document = LoadPresentationXaml("Views/SettingsAboutSection.axaml");
        var root = document.Root?.Elements().Single(e => e.Name.LocalName == "StackPanel");
        Assert.True(HasClass(root!, "settings-group"));

        var legalRows = document.Descendants()
            .Where(e => e.Name.LocalName == "Button" && HasClass(e, "about-legal-row"))
            .ToList();
        Assert.Equal(4, legalRows.Count);
        Assert.All(legalRows, row =>
        {
            Assert.True(HasClass(row, "about-link-item"));
            Assert.Contains(row.Descendants(), e =>
                e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value.Contains("Shell.I18n[", StringComparison.Ordinal) == true);
        });
        Assert.Equal(
            [
                "{Binding WindowChrome.OpenTermsOfServiceCommand}",
                "{Binding WindowChrome.OpenPrivacyPolicyCommand}",
                "{Binding WindowChrome.OpenDefaultBackgroundArtworkCommand}",
                "{Binding WindowChrome.OpenDecemberEighthBackgroundArtworkCommand}"
            ],
            legalRows.Select(row => row.Attribute("Command")?.Value));
        Assert.Equal("{Binding Shell.IsDecemberEighthEasterEggActive}", Assert.IsType<XElement>(legalRows[^1].Parent).Attribute("IsVisible")?.Value);
        Assert.Null(legalRows[0].Parent!.Attribute("IsVisible"));
        Assert.Equal(
            ["{Binding Shell.I18n[userAgreement]}", "{Binding Shell.I18n[privacyPolicy]}", "{Binding Shell.I18n[defaultBackgroundArtwork]}", "{Binding Shell.I18n[decemberEighthBackgroundArtwork]}"],
            legalRows.Select(row => row.Attribute("AutomationProperties.Name")?.Value));

        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Button.about-product-name:pressed", ("RenderTransform", "none"));

        Assert.Single(document.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "about-identity-card"));
        Assert.Single(document.Descendants(), e => e.Name.LocalName == "Image" && HasClass(e, "about-app-icon"));
        Assert.Single(document.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "about-product-name"));
        Assert.Equal(5, document.Descendants().Count(e => e.Name.LocalName == "Border" && HasClass(e, "about-section-card")));

        var kvRows = document.Descendants().Where(e => e.Name.LocalName == "Grid" && HasClass(e, "about-kv-row")).ToList();
        Assert.Equal(5, kvRows.Count);
        Assert.All(kvRows, row => Assert.Single(row.Elements(), e => HasClass(e, "about-kv-value")));
        Assert.Equal(
            ["{Binding Shell.CommitShaValue}", "{Binding Shell.BuildConfigValue}", "{Binding Shell.FrameworkVersionText}", "{Binding Shell.AvaloniaVersionText}", "{Binding Shell.PlatformValue}"],
            kvRows.SelectMany(r => r.Elements()).Where(e => HasClass(e, "about-kv-value")).Select(e => e.Attribute("Text")?.Value));
    }

    [Fact]
    public void SettingsRuntimePaths_OnLinux_LiveOnlyInGameSection()
    {
        var gameDocument = LoadPresentationXaml("Views/SettingsGameSection.axaml");
        var advancedDocument = LoadPresentationXaml("Views/SettingsAdvancedSection.axaml");
        var runtimeBindings = new[]
        {
            "{Binding Settings.Editor.Current.GameRuntime.RunnerPath, Mode=TwoWay}",
            "{Binding Settings.Editor.Current.GameRuntime.PrefixPath, Mode=TwoWay}",
            "{Binding Settings.Editor.Current.GameRuntime.ProtonPath, Mode=TwoWay}"
        };

        foreach (var binding in runtimeBindings)
        {
            Assert.DoesNotContain(advancedDocument.Descendants(), e => e.Attribute("Text")?.Value == binding);
            Assert.Contains(gameDocument.Descendants(), e => e.Attribute("Text")?.Value == binding);
        }

        var runnerPathInput = gameDocument.Descendants().Single(e => e.Name.LocalName == "TextBox" && e.Attribute("Text")?.Value == runtimeBindings[0]);
        AssertAttributes(runnerPathInput, ("IsEnabled", "{Binding Settings.GameRuntime.IsRunnerPathEnabled}"));

        var runtimeInputs = gameDocument.Descendants()
            .Where(e => e.Name.LocalName == "TextBox" && runtimeBindings.Contains(e.Attribute("Text")?.Value))
            .ToArray();
        Assert.Equal(3, runtimeInputs.Length);
        Assert.All(runtimeInputs, input =>
        {
            AssertAttributes(input, ("Width", "{StaticResource Launcher.Component.Settings.Control.MinWidth}"));
            Assert.True(HasClass(input, "field-input"));
            Assert.False(HasClass(input, "uid-input"));
        });

        var runtimeGroup = runnerPathInput.Ancestors().Single(e => e.Name.LocalName == "StackPanel" && HasClass(e, "settings-group"));
        Assert.Contains(runtimeGroup.Descendants(), e =>
            e.Name.LocalName == "SettingSelect" && e.Attribute("Title")?.Value == "{Binding Shell.I18n[gameRuntimeRunner]}");

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "TextBox.field-input", ("MinHeight", "{StaticResource Launcher.Control.Height.Field}"), ("VerticalAlignment", "Center"));
        AssertStyleSetters(styles, "TextBox.uid-input", ("FontFamily", "{StaticResource Launcher.Typography.FontFamily.Monospace}"), ("FontSize", "{StaticResource Launcher.Typography.FontSize.Title.Md}"));
    }

    [Fact]
    public void SettingRowAndSettingSelect_ForwardFlexibleWrappingAndSharedDefaults()
    {
        var rowDoc = LoadPresentationXaml("Controls/SettingRow.axaml");
        var layout = rowDoc.Descendants().Single(e => e.Name.LocalName == "Grid" && HasClass(e, "settings-row"));
        var copy = layout.Elements().Single(e => e.Name.LocalName == "StackPanel");
        var textBlocks = copy.Elements().Where(e => e.Name.LocalName == "TextBlock").ToList();
        var action = layout.Elements().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == "ActionPresenter"));

        AssertAttributes(layout, ("ColumnDefinitions", "*,Auto"));
        AssertAttributes(copy,
            ("Grid.Column", null),
            ("MinWidth", "{StaticResource Launcher.Component.Settings.Row.Content.MinWidth}"),
            ("HorizontalAlignment", "Stretch"),
            ("Margin", "{StaticResource Launcher.Component.Settings.Row.Content.Padding}"));
        Assert.Equal(0, double.Parse(GetResourceValue(LoadHostXaml("App.axaml"), "Launcher.Component.Settings.Row.Content.MinWidth"), CultureInfo.InvariantCulture));
        Assert.Equal(3, textBlocks.Count);
        Assert.All(textBlocks, text => Assert.Equal("Wrap", text.Attribute("TextWrapping")?.Value));
        AssertAttributes(action, ("Grid.Column", "1"));
        Assert.DoesNotContain(layout.Descendants(), e => e.Name.LocalName == "MaterialIcon");

        var selectRow = LoadPresentationXaml("Controls/SettingSelect.axaml").Descendants().Single(e => e.Name.LocalName == "SettingRow");
        AssertAttributes(selectRow,
            ("MinimumCopyWidth", "{Binding MinimumCopyWidth, ElementName=Root}"),
            ("ContentSpacing", "{Binding ContentSpacing, ElementName=Root}"));

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        Assert.Equal(GetStyleSetters(styles, "controls|SettingRow")["MinimumCopyWidth"], GetStyleSetters(styles, "controls|SettingSelect")["MinimumCopyWidth"]);
        Assert.Equal(GetStyleSetters(styles, "controls|SettingRow")["ContentSpacing"], GetStyleSetters(styles, "controls|SettingSelect")["ContentSpacing"]);
    }

    [Fact]
    public void SettingsPanel_UsesTransactionalSaveAndCancelActions()
    {
        var settingsOverlay = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowSettingsOverlay.axaml"));
        var gameSection = File.ReadAllText(TestRepository.FromPresentationRoot("Views/SettingsGameSection.axaml"));
        var mainWindowCodeBehind = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindow.axaml.cs"));

        Assert.Contains("Description=\"{Binding Settings.GamePathDisplay}\"", gameSection, StringComparison.Ordinal);
        Assert.Contains("Command=\"{Binding WindowChrome.ToggleSettingsCommand}\"", settingsOverlay, StringComparison.Ordinal);
        Assert.Contains("IsEnabled=\"{Binding Settings.CanSaveSettings}\"", settingsOverlay, StringComparison.Ordinal);
        Assert.DoesNotContain("Kind=\"ContentSave\" Width=\"{StaticResource Launcher.Icon.Md}\" Height=\"{StaticResource Launcher.Icon.Md}\" Foreground=", settingsOverlay, StringComparison.Ordinal);

        var settingsDocument = XDocument.Parse(settingsOverlay);
        var settingsFooterButtons = settingsDocument.Descendants()
            .Where(e => e.Name.LocalName == "Button" && HasClass(e, "dialog-action")
                && e.Attribute("Command")?.Value is "{Binding WindowChrome.ToggleSettingsCommand}" or "{Binding Settings.SaveSettingsCommand}")
            .ToList();
        Assert.Equal(
            ["{Binding WindowChrome.ToggleSettingsCommand}", "{Binding Settings.SaveSettingsCommand}"],
            settingsFooterButtons.Select(b => b.Attribute("Command")?.Value));
        Assert.DoesNotContain(settingsDocument.Descendants(), e => e.Name.LocalName == "DialogSurface.Footer");

        var settingsContentActions = settingsDocument.Descendants().Single(e => e.Name.LocalName == "Border" && HasClass(e, "settings-content-actions"));
        AssertAttributes(settingsContentActions, ("Grid.Row", "1"));
        Assert.DoesNotContain(settingsContentActions.Ancestors(), e => HasClass(e, "settings-content-padding"));
        Assert.Equal(2, settingsContentActions.Descendants().Count(e => e.Name.LocalName == "Button" && HasClass(e, "dialog-action")));

        var modalCatalog = File.ReadAllText(TestRepository.FromPresentationRoot("Features/Shell/ShellModalCatalog.cs"));
        Assert.Contains("ModalKind.Settings,", modalCatalog, StringComparison.Ordinal);
        Assert.Contains("WindowChrome.ToggleSettingsCommand", modalCatalog, StringComparison.Ordinal);
        Assert.DoesNotContain("vm.WindowChrome.IsSettingsVisible", mainWindowCodeBehind, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Views/SettingsGameSection.axaml", "{Binding Operations.RequestUninstallCommand}")]
    [InlineData("Views/SettingsAdvancedSection.axaml", "{Binding Settings.RequestResetSettingsCommand}")]
    [InlineData("Views/MainWindowPlayTimeReportOverlay.axaml", "{Binding Tools.ClearActivityCommand}")]
    public void SettingsDangerActions_WithDestructiveCommands_UseDangerActionStyle(string sectionPath, string command)
    {
        var button = LoadPresentationXaml(sectionPath).Descendants()
            .Single(e => e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == command);
        Assert.False(HasClass(button, "flat-action"), $"{command} must not duplicate flat-action on danger-action.");
        Assert.True(HasClass(button, "danger-action"), $"{command} must use danger-action.");
    }

    [Fact]
    public void SettingsDangerActionStyle_WithDangerOverrides_RestoresFlatActionGeometry()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        Assert.Equal(GetStyleSetters(styles, "Button.flat-action")["Theme"], GetStyleSetters(styles, "Button.danger-action")["Theme"]);
        AssertStyleSetters(styles, "Button.danger-action", ("Background", "{DynamicResource Launcher.Color.Error}"));
        Assert.Equal("{StaticResource Launcher.Control.Height.Dialog}", GetActionThemeSetters(styles)["MinHeight"]);
        Assert.DoesNotContain(styles.Descendants(), e => e.Attribute("Selector")?.Value == "Button.flat-action.danger-action");
    }

    [Fact]
    public void GameSection_ProtonDiscoveryWarning_ReusesSharedWarningRowContract()
    {
        var section = LoadPresentationXaml("Views/SettingsGameSection.axaml");
        var warning = section.Descendants().Single(e =>
            e.Name.LocalName == "Border" && e.Attribute("IsVisible")?.Value == "{Binding Settings.GameRuntime.BuildDiscoveryFailed}");
        Assert.True(HasClass(warning, "settings-inline-warning"));
        var styles = LoadPresentationXaml("Views/Styles/Settings.axaml");
        AssertStyleSetters(styles, "Border.settings-inline-warning",
            ("Background", "{DynamicResource Launcher.Color.Warning.Background}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Padding", "{StaticResource Launcher.Component.Settings.InlineBanner.Padding}"),
            ("Margin", "{StaticResource Launcher.Component.Settings.InlineBanner.Margin}"),
            ("TextElement.Foreground", "{DynamicResource Launcher.Color.Warning}"));
    }

    [Fact]
    public void SettingsSections_InteractiveControlsHaveLocalizedAutomationNames()
    {
        HashSet<string> interactiveControlNames = new(StringComparer.Ordinal)
            { "Button", "ColorPicker", "ComboBox", "RadioButton", "SettingSelect", "TextBox", "ToggleSwitch" };

        foreach (var sectionPath in new[]
        {
            "Views/SettingsGeneralSection.axaml", "Views/SettingsGameSection.axaml",
            "Views/SettingsDownloadNetworkSection.axaml", "Views/SettingsAppearanceSection.axaml",
            "Views/SettingsAdvancedSection.axaml", "Views/SettingsAboutSection.axaml"
        })
        {
            var controls = LoadPresentationXaml(sectionPath).Descendants()
                .Where(e => interactiveControlNames.Contains(e.Name.LocalName))
                .ToList();
            Assert.NotEmpty(controls);
            Assert.All(controls, control =>
            {
                var automationName = control.Attributes()
                    .SingleOrDefault(a => a.Name.LocalName == (control.Name.LocalName == "SettingSelect" ? "AutomationName" : "AutomationProperties.Name"))
                    ?.Value;
                Assert.False(string.IsNullOrWhiteSpace(automationName), $"{sectionPath}: {control.Name.LocalName} is missing AutomationProperties.Name.");
                Assert.True(
                    automationName.Contains("Shell.I18n[", StringComparison.Ordinal) || automationName.StartsWith("{Binding ", StringComparison.Ordinal),
                    $"{sectionPath}: {control.Name.LocalName} AutomationProperties.Name is neither localized nor item-bound.");
            });
        }
    }

    [Fact]
    public void AdvancedSettings_KeepsLogActionsInDiagnosticsRow()
    {
        var document = LoadPresentationXaml("Views/SettingsAdvancedSection.axaml");
        var group = document.Descendants().Single(e =>
            e.Name.LocalName == "StackPanel" && HasClass(e, "settings-group")
            && e.Elements().Any(c => c.Name.LocalName == "TextBlock" && c.Attribute("Text")?.Value == "{Binding Shell.I18n[settingsGroupDiagnostics]}"));
        var rows = group.Descendants().Where(e => e.Name.LocalName is "SettingRow" or "SettingSelect").ToList();
        Assert.Equal(2, rows.Count);

        var logFilesRow = Assert.Single(rows, r => r.Attribute("Title")?.Value == "{Binding Shell.I18n[logFiles]}");
        AssertAttributes(logFilesRow, ("Description", "{Binding Shell.I18n[logFilesDescription]}"));

        var actionPanel = logFilesRow.Elements().Single(e => e.Name.LocalName == "SettingRow.Action")
            .Elements().Single(e => e.Name.LocalName == "WrapPanel");
        AssertAttributes(actionPanel,
            ("ItemSpacing", "{StaticResource Launcher.Spacing.Sm}"),
            ("LineSpacing", "{StaticResource Launcher.Spacing.Sm}"),
            ("MaxWidth", "{StaticResource Launcher.Component.Settings.Row.Action.MaxWidth}"));
        Assert.Equal("440", GetResourceValue(LoadHostXaml("App.axaml"), "Launcher.Component.Settings.Row.Action.MaxWidth"));
        Assert.Equal(
            ["{Binding LogViewer.OpenCommand}", "{Binding LogExport.OpenCommand}"],
            actionPanel.Elements().Where(e => e.Name.LocalName == "Button").Select(e => e.Attribute("Command")?.Value));
        Assert.DoesNotContain(group.Elements(), e => e.Name.LocalName == "WrapPanel");
    }

    [Fact]
    public void SettingsAboutAndAdvancedActions_UsePurposeBasedOrderAndExclusiveOwnership()
    {
        var aboutText = File.ReadAllText(TestRepository.FromPresentationRoot("Views/SettingsAboutSection.axaml"));
        var advancedText = File.ReadAllText(TestRepository.FromPresentationRoot("Views/SettingsAdvancedSection.axaml"));

        AssertOrdered(
            aboutText,
            "Shell.VersionCaptionText", "Settings.CheckForUpdatesCommand",
            "WindowChrome.OpenAboutOfficialSiteCommand", "WindowChrome.OpenHelpDocsCommand",
            "Shell.I18n[aboutBuildInformation]", "Shell.CommitShaValue",
            "Shell.BuildConfigValue", "Shell.FrameworkVersionText",
            "Shell.AvaloniaVersionText", "Shell.PlatformValue");
        AssertOrdered(
            aboutText,
            "Settings.CheckForUpdatesCommand", "WindowChrome.OpenAboutOfficialSiteCommand",
            "WindowChrome.OpenHelpDocsCommand", "WindowChrome.OpenGitHubRepositoryCommand",
            "WindowChrome.OpenIssueTrackerCommand",
            "Shell.I18n[aboutContributors]", "Shell.I18n[aboutSpecialThanks]",
            "Shell.I18n[aboutCommunityThanks]", "Shell.I18n[aboutBuildInformation]",
            "WindowChrome.OpenTermsOfServiceCommand", "Shell.I18n[userAgreement]",
            "WindowChrome.OpenPrivacyPolicyCommand", "Shell.I18n[privacyPolicy]",
            "WindowChrome.OpenDefaultBackgroundArtworkCommand", "Shell.I18n[defaultBackgroundCopyrightText]",
            "WindowChrome.OpenDecemberEighthBackgroundArtworkCommand", "Shell.I18n[decemberEighthBackgroundCopyrightText]",
            "Shell.I18n[aboutCopyrightText]", "Shell.I18n[aboutDisclaimerText]");
        AssertOrdered(advancedText, "LogViewer.OpenCommand", "LogExport.OpenCommand", "WindowChrome.OpenDataDirectoryCommand");

        var aboutDoc = LoadPresentationXaml("Views/SettingsAboutSection.axaml");
        var githubButton = Assert.Single(aboutDoc.Descendants(), e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding WindowChrome.OpenGitHubRepositoryCommand}");
        Assert.Equal("{Binding Shell.I18n[gitHubRepository]}", GetLocalAttribute(githubButton, "AutomationProperties.Name"));

        Assert.DoesNotContain("LogViewer.OpenCommand", aboutText, StringComparison.Ordinal);
        Assert.DoesNotContain("LogExport.OpenCommand", aboutText, StringComparison.Ordinal);
        Assert.DoesNotContain("WindowChrome.OpenDataDirectoryCommand", aboutText, StringComparison.Ordinal);
        Assert.Contains("Shell.I18n[settingsGroupDiagnostics]", advancedText, StringComparison.Ordinal);
    }
}
