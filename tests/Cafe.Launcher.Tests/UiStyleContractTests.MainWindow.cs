namespace Cafe.Launcher.Tests;

// MainWindow shell contracts: operation panels, title bar actions, game manage
// flyouts, news tabs, and carousel/banner navigation anatomy.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void LauncherIcons_UserFacingActions_UseApprovedSemanticMappings()
    {
        var mainWindow = LoadPresentationXaml("Views/MainWindow.axaml");
        var settingsOverlay = LoadPresentationXaml("Views/MainWindowSettingsOverlay.axaml");
        var actions = LoadPresentationXaml("Controls/GameOperationsSplitButton.axaml");

        Assert.Contains(actions.Descendants(), e => e.Name.LocalName == "MaterialIcon" && e.Attribute("Kind")?.Value == "{Binding Operations.PrimaryActionIcon}");

        var resourcePanelButton = mainWindow.Descendants().Single(e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding ResourcePanel.OpenResourcePanelCommand}");
        Assert.Equal("ClipboardText", FindSingle(resourcePanelButton, "MaterialIcon").Attribute("Kind")?.Value);

        var settingsFooterIcons = settingsOverlay.Descendants()
            .Where(e => e.Name.LocalName is "MaterialIcon" or "IconLabel")
            .Select(e => e.Attribute("Kind")?.Value ?? e.Attribute("IconKind")?.Value)
            .ToArray();
        Assert.Contains("CloseCircleOutline", settingsFooterIcons);
        Assert.Contains("ContentSave", settingsFooterIcons);
    }

    [Fact]
    public void MainWindow_OperationPanel_HasOneStableLayout()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var panel = Assert.Single(doc.Descendants(), e => HasClass(e, "bottom-panel"));
        Assert.Null(panel.Attribute("IsVisible"));
        var layout = Assert.Single(panel.Elements(), e => e.Name.LocalName == "Grid");
        Assert.Equal("*,Auto", layout.Attribute("ColumnDefinitions")?.Value);
        Assert.Single(layout.Elements(), e => e.Name.LocalName == "GameOperationsSplitButton");
        Assert.DoesNotContain(panel.Descendants(), e => e.Name.LocalName == "ProgressBar");
    }

    [Fact]
    public void GameTaskDialog_PreparationUsesDraftActions()
    {
        var doc = LoadPresentationXaml("Views/GameTaskDialog.axaml");
        foreach (var command in new[] { "ChooseInstallPath", "ConfirmInstall", "IdentifyInstalledGame" })
            Assert.Single(doc.Descendants(), e => e.Attribute("Command")?.Value == "{Binding Operations." + command + "Command}");
        Assert.DoesNotContain(doc.Descendants().Attributes(), a => a.Value.Contains("ChangePersistedGamePath", StringComparison.Ordinal));
    }

    [Fact]
    public void GameTaskDialog_ActionsHaveLocalizedAccessibleNames()
    {
        var buttons = LoadPresentationXaml("Views/GameTaskDialog.axaml").Descendants().Where(e => e.Name.LocalName == "Button").ToArray();
        Assert.NotEmpty(buttons);
        Assert.All(buttons, b =>
        {
            Assert.Equal(b.Attribute("Content")?.Value, b.Attribute("AutomationProperties.Name")?.Value);
            Assert.True(HasClass(b, "dialog-action"));
        });
    }

    [Fact]
    public void MainWindow_ControlPanel_ExplainsTheStartAction()
    {
        var controlPanel = FindSingle(LoadPresentationXaml("Views/MainWindow.axaml"), "Border", "control-panel");
        Assert.Contains(controlPanel.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.LaunchCheckText}");
    }

    [Fact]
    public void MainWindow_StatusCaptions_ExposeDownloadSource()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        Assert.Single(doc.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.DownloadSourceText}");
    }

    [Theory]
    [InlineData("OperationControlState", new[] { "Operations.GameSessionStateText", "Shell.LaunchCheckText", "Shell.NetworkText", "Shell.DownloadSourceText", "Shell.VersionText" })]
    public void MainWindow_StatusCaptions_UseStatusFirstOrder(string panelName, string[] expectedBindings)
    {
        var panel = FindByName(LoadPresentationXaml("Views/MainWindow.axaml"), panelName);
        var statusRow = panel.Descendants().Single(e =>
            e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.DownloadSourceText}").Parent!;
        Assert.Equal(expectedBindings.Select(b => "{Binding " + b + "}"), statusRow.Elements().Select(e => e.Attribute("Text")?.Value));
    }

    [Fact]
    public void MainWindow_SettingsAdvancedSection_ExposesLauncherSettingsReset()
    {
        var resetButton = LoadPresentationXaml("Views/SettingsAdvancedSection.axaml").Descendants().Single(e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding Settings.RequestResetSettingsCommand}");
        AssertAttributes(resetButton, ("AutomationProperties.Name", "{Binding Shell.I18n[resetSettingsTitle]}"));
        Assert.Contains(resetButton.Descendants(), e =>
            (e.Name.LocalName == "TextBlock" || e.Name.LocalName == "IconLabel")
            && e.Attribute("Text")?.Value == "{Binding Shell.I18n[resetSettingsConfirm]}");

        var dialog = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml").Descendants().Single(e =>
            e.Name.LocalName == "ConfirmDialog" && e.Attribute("IsOpen")?.Value == "{Binding Dialogs.SettingsResetConfirm.IsVisible}");
        AssertAttributes(dialog,
            ("Title", "{Binding Shell.I18n[resetSettingsTitle]}"),
            ("ConfirmText", "{Binding Shell.I18n[resetSettingsConfirm]}"),
            ("ConfirmCommand", "{Binding Dialogs.SettingsResetConfirm.ConfirmCommand}"),
            ("CancelCommand", "{Binding Dialogs.SettingsResetConfirm.CancelCommand}"));
    }

    [Fact]
    public void MainWindow_GameOperationsSplitButtons_ReuseOneExtractedControl()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        Assert.Single(doc.Descendants(), e => e.Name.LocalName == "GameOperationsSplitButton");
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "MenuFlyout");
    }

    [Fact]
    public void GameOperationsSplitButton_ExposesFlyoutMenuWithOperationBindings()
    {
        var button = FindSingle(LoadPresentationXaml("Controls/GameOperationsSplitButton.axaml"), "SplitButton");
        Assert.True(HasClass(button, "primary-operation"));
        AssertAttributes(button,
            ("Command", "{Binding Operations.PrimaryActionCommand}"),
            ("AutomationProperties.Name", "{Binding Operations.PrimaryActionText}"),
            ("IsEnabled", "{Binding Operations.CanUsePrimaryAction}"));

        var flyout = FindSingle(button, "MenuFlyout");
        AssertAttributes(flyout,
            ("Placement", "TopEdgeAlignedRight"),
            ("VerticalOffset", "{StaticResource Launcher.Component.LaunchSplit.Menu.VerticalOffset}"));
        Assert.Equal("Separator", flyout.Elements().Last().PreviousNode is XElement sep ? sep.Name.LocalName : "");

        (string Command, string Header)[] expectedItems =
        [
            ("{Binding Operations.CheckForGameUpdateCommand}", "{Binding Shell.I18n[gameCheckUpdate]}"),
            ("{Binding Operations.CreateGameShortcutCommand}", "{Binding Shell.I18n[gameCreateShortcut]}"),
            ("{Binding Operations.OpenGameFolderCommand}", "{Binding Shell.I18n[gameOpenFolder]}"),
            ("{Binding Operations.RequestRepairCommand}", "{Binding Shell.I18n[repair]}"),
            ("{Binding Operations.RequestTerminateGameCommand}", "{Binding Shell.I18n[terminateGame]}"),
            ("{Binding Operations.RequestUninstallCommand}", "{Binding Shell.I18n[uninstall]}")
        ];

        var menuItems = flyout.Elements().Where(e => e.Name.LocalName == "MenuItem").ToArray();
        Assert.Equal(expectedItems.Length, menuItems.Length);
        foreach (var (command, header) in expectedItems)
        {
            var item = menuItems.Single(e => e.Attribute("Command")?.Value == command);
            Assert.Equal(header, item.Attribute("Header")?.Value);
            Assert.Equal(header, GetLocalAttribute(item, "AutomationProperties.Name"));
            Assert.Equal("{StaticResource Launcher.Icon.Md}", FindSingle(item, "MaterialIcon").Attribute("Width")?.Value);
        }
    }

    [Fact]
    public void GameTaskSurfaces_KeepPreparationModalAndExecutionProgressFloating()
    {
        Assert.DoesNotContain(LoadPresentationXaml("Views/GameTaskDialog.axaml").Descendants(), e => e.Name.LocalName == "ProgressBar");
        var progress = Assert.Single(LoadPresentationXaml("Views/GameTaskCard.axaml").Descendants(),
            e => e.Name.LocalName == "ProgressBar" && e.Attribute("Value")?.Value == "{Binding Operations.ProgressValue}");
        AssertAttributes(progress,
            ("Value", "{Binding Operations.ProgressValue}"),
            ("IsIndeterminate", "{Binding Operations.IsProgressIndeterminate}"));
    }

    [Fact]
    public void MainWindow_TitleBarActions_ExposeAccessibleTokenizedPointerAndKeyboardFeedback()
    {
        var view = LoadPresentationXaml("Views/MainWindow.axaml");
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        (string Command, string Name)[] expectedActions =
        [
            ("{Binding ResourcePanel.OpenResourcePanelCommand}", "{Binding Shell.I18n[resourcePanel]}"),
            ("{Binding WindowChrome.ToggleSettingsCommand}", "{Binding Shell.I18n[settings]}"),
            ("{Binding WindowChrome.MinimizeCommand}", "{Binding Shell.I18n[minimize]}"),
            ("{Binding WindowChrome.CloseCommand}", "{Binding Shell.I18n[close]}")
        ];

        var brandRow = view.Descendants().Single(e => HasClass(e, "titlebar-brand-row"));
        Assert.Equal(["{Binding Shell.ProductName}", "{Binding Shell.TitleBarVersionText}"],
            brandRow.Descendants().Where(e => e.Name.LocalName == "TextBlock").Select(e => e.Attribute("Text")?.Value ?? "").ToArray());
        Assert.DoesNotContain(brandRow.Descendants(), e => e.Name.LocalName == "Image");

        var actionButtons = brandRow.Parent!.Descendants().Where(e => e.Name.LocalName == "Button" && HasClass(e, "chrome")).ToArray();
        Assert.Equal(expectedActions.Length, actionButtons.Length);
        foreach (var (command, expectedName) in expectedActions)
        {
            var button = actionButtons.Single(e => e.Attribute("Command")?.Value == command);
            Assert.True(HasClass(button, "chrome"));
            Assert.Equal(expectedName, button.Attribute("ToolTip.Tip")?.Value);
            Assert.Equal(expectedName, GetLocalAttribute(button, "AutomationProperties.Name"));
        }

        AssertStyleSetters(styles, "Button.chrome",
            ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"),
            ("Foreground", "{StaticResource Launcher.Text.OnChrome}"));
        var iconTheme = GetControlThemeSetters(styles, "Launcher.Component.IconButton.Theme");
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", iconTheme["Width"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", iconTheme["Height"]);
        AssertStyleSetters(styles, "Button.chrome:pointerover", ("Background", "{StaticResource Launcher.Color.Chrome.Hover}"));
        AssertStyleSetters(styles, "Button.chrome.close:pointerover", ("Background", "{StaticResource Launcher.Color.Danger}"));
        AssertStyleSetters(styles, "Button.chrome.close:pressed", ("Background", "{StaticResource Launcher.Color.Danger.Pressed}"));
        AssertStyleSetters(styles, "Button:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"));
    }

    [Fact]
    public void MainWindow_DataTemplateRootBindings_UseTypedNamedElementSyntax()
    {
        var values = LoadPresentationXaml("Views/MainWindow.axaml").Descendants()
            .SelectMany(e => e.Attributes()).Select(a => a.Value)
            .Where(v => v.Contains("Root", StringComparison.Ordinal)).ToArray();

        Assert.DoesNotContain(values, v => v.Contains("ElementName=Root", StringComparison.Ordinal));
        Assert.Equal(7, values.Count(v => v.Contains("#Root.((vm:MainWindowViewModel)DataContext).", StringComparison.Ordinal)));
    }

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
    public void SettingsResetDialogMembers_AreExplicitlyDeclared()
    {
        Assert.Contains("public ConfirmationDialogViewModel SettingsResetConfirm { get; }",
            File.ReadAllText(TestRepository.FromPresentationRoot("ViewModels/DialogsViewModel.cs")), StringComparison.Ordinal);
        var module = File.ReadAllText(TestRepository.FromPresentationRoot("ViewModels/ConfirmationDialogViewModel.cs"));
        Assert.Contains("public IRelayCommand CancelCommand", module, StringComparison.Ordinal);
        Assert.Contains("public IAsyncRelayCommand ConfirmCommand", module, StringComparison.Ordinal);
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
    public void MainWindow_SemanticContractClasses_HaveDeclaredStyleSelectors()
    {
        var selectors = new[] { "Views/MainWindow.Styles.axaml", "Views/Styles/RemoteContent.axaml" }
            .Select(LoadPresentationXaml).SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName == "Style").Select(e => e.Attribute("Selector")?.Value ?? "").ToArray();

        foreach (var cls in new[] { "news-row", "news-viewport", "operation-layout", "primary-operation" })
            Assert.Contains(selectors, s => Regex.IsMatch(s, $@"\.{Regex.Escape(cls)}(?:[^A-Za-z0-9_-]|$)", RegexOptions.CultureInvariant));
    }

    [Fact]
    public void MainWindow_RemoteContent_UsesIndependentCardsWithOuterVerticalScroll()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var remoteSurface = FindSingle(doc, "Border", "remote-surface");
        var layoutHost = FindSingle(remoteSurface, "ScrollViewer", "remote-content-layout-host");
        var cards = layoutHost.Descendants().Where(e => e.Name.LocalName == "Border" && HasClass(e, "remote-content-card")).ToArray();

        Assert.False(HasClass(remoteSurface, "surface"));
        Assert.Equal(2, cards.Length);
        Assert.All(new[] { "notice-card", "news-card" }, c => Assert.Single(cards, card => HasClass(card, c)));
        Assert.DoesNotContain(cards, card => HasClass(card, "social-media-card"));

        var bannerStage = FindSingle(layoutHost, "Grid", "banner-stage");
        Assert.DoesNotContain(bannerStage.Ancestors(), e => HasClass(e, "remote-content-card"));
        Assert.DoesNotContain(layoutHost.Elements().Single(e => e.Name.LocalName == "StackPanel").Elements(), e => e.Name.LocalName == "ScrollViewer");

        var newsCard = cards.Single(c => HasClass(c, "news-card"));
        var nestedScrollViewers = layoutHost.Descendants().Where(e => e.Name.LocalName == "ScrollViewer").ToArray();
        var newsViewport = Assert.Single(nestedScrollViewers);
        Assert.True(HasClass(newsViewport, "news-viewport"));
        Assert.Contains(newsCard.Descendants(), e => e == newsViewport);
        AssertAttributes(newsViewport, ("VerticalScrollBarVisibility", "Auto"), ("HorizontalScrollBarVisibility", "Disabled"));

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "Border.remote-content-card",
            ("Background", "{DynamicResource Launcher.Color.Panel.Background}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Md}"));
        AssertStyleSetters(styles, "ScrollViewer.remote-content-layout-host",
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Md}"),
            ("VerticalScrollBarVisibility", "Auto"),
            ("HorizontalScrollBarVisibility", "Disabled"));
    }

    [Fact]
    public void MainWindow_RemoteContentLoadError_CarriesTheCardBackground()
    {
        var errorCard = FindSingle(LoadPresentationXaml("Views/MainWindow.axaml"), "Border", "remote-content-load-error");
        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Border.remote-content-load-error",
            ("Background", "{DynamicResource Launcher.Color.Panel.Background}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"));

        var retryButton = errorCard.Descendants().Single(e => e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding RefreshCommand}");
        AssertAttributes(retryButton, ("AutomationProperties.Name", "{Binding Shell.I18n[retry]}"));
        Assert.Single(retryButton.Descendants(), icon => icon.Name.LocalName == "MaterialIcon" && icon.Attribute("Kind")?.Value == "Refresh");
    }

    [Fact]
    public void MainWindow_NewsTabs_UseNativeSelectionAndScrollableReadableRows()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var newsCard = doc.Descendants().Single(e => HasClass(e, "news-card"));
        var tabs = FindSingle(newsCard, "TabControl", "news-tabs");
        var viewport = FindSingle(doc, "ScrollViewer", "news-viewport");
        var newsList = viewport.Elements().Single(e => e.Name.LocalName == "ItemsControl");
        var itemsPanel = FindSingle(newsList.Elements().Single(e => e.Name.LocalName == "ItemsControl.ItemsPanel"), "StackPanel");
        var rowButton = FindSingle(newsList, "Button", "news-row");
        var rowBorder = rowButton.Elements().Single(e => e.Name.LocalName == "Border");
        var title = rowButton.Descendants().Single(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Title}");
        var date = rowButton.Descendants().Single(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Subtitle}");

        AssertAttributes(tabs,
            ("ItemsSource", "{Binding RemoteContent.NewsCategories}"),
            ("SelectedItem", "{Binding RemoteContent.SelectedNewsCategory, Mode=TwoWay}"),
            ("PageTransition", "{x:Null}"));

        var remoteStyles = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        var tabControlTheme = remoteStyles.Descendants().Single(e => e.Name.LocalName == "ControlTheme" && GetLocalAttribute(e, "Key") == "Launcher.RemoteContent.NewsTabControlTheme");
        var tabHeaderScroll = tabControlTheme.Descendants().Single(e => e.Name.LocalName == "ScrollViewer" && e.Attribute("Classes") is null);
        AssertAttributes(tabHeaderScroll, ("HorizontalScrollBarVisibility", "Auto"), ("VerticalScrollBarVisibility", "Disabled"));
        AssertAttributes(FindSingle(tabControlTheme, "StackPanel"), ("Orientation", "Horizontal"), ("Spacing", "{StaticResource Launcher.Spacing.Xs}"));

        var tabItemTheme = remoteStyles.Descendants().Single(e => e.Name.LocalName == "ControlTheme" && GetLocalAttribute(e, "Key") == "Launcher.RemoteContent.NewsTabItemTheme");
        AssertAttributes(tabItemTheme, ("TargetType", "TabItem"), ("BasedOn", "{StaticResource {x:Type TabItem}}"));
        Assert.Equal("{StaticResource Launcher.Color.Transparent}",
            tabItemTheme.Elements().Single(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "Background").Attribute("Value")?.Value);

        string TabItemStyleSetter(string selector, string? property = null) => tabItemTheme.Elements()
            .Single(e => e.Name.LocalName == "Style" && e.Attribute("Selector")?.Value == selector).Elements()
            .Single(e => e.Name.LocalName == "Setter" && (property is null || e.Attribute("Property")?.Value == property))
            .Attribute("Value")!.Value;

        Assert.Equal("{StaticResource Launcher.Color.Transparent}", TabItemStyleSetter("^:selected", "Background"));
        Assert.Equal("{DynamicResource Launcher.Color.Primary}", TabItemStyleSetter("^:selected /template/ Border#PART_SelectedPipe"));
        Assert.Equal("{StaticResource Launcher.Component.Tabs.Indicator.Margin}", TabItemStyleSetter("^[TabStripPlacement=Top] /template/ Border#PART_SelectedPipe"));

        AssertResourceValues(LoadHostXaml("App.axaml"),
            ("Launcher.Component.Tabs.Indicator.Margin", "0,4,0,0"),
            ("Launcher.Component.Tabs.Header.Margin", "0,0,0,4"));

        Assert.DoesNotContain(newsCard.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.I18n[news]}");
        Assert.DoesNotContain(newsCard.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "news-tab"));
        AssertAttributes(viewport, ("Height", null), ("MaxHeight", "{StaticResource Launcher.Layout.News.Viewport.Height}"),
            ("VerticalScrollBarVisibility", "Auto"), ("HorizontalScrollBarVisibility", "Disabled"));
        AssertAttributes(itemsPanel, ("Spacing", "{StaticResource Launcher.Spacing.Sm}"));
        AssertAttributes(rowButton, ("Height", null), ("MinHeight", "{StaticResource Launcher.Control.Height.Setting}"), ("ToolTip.Tip", "{Binding Title}"));
        Assert.True(HasClass(rowButton, "content-link"));
        Assert.True(HasClass(rowBorder, "content-row"));
        Assert.True(HasClass(rowBorder, "news-content-row"));
        AssertAttributes(title, ("MaxLines", "1"), ("TextWrapping", "NoWrap"), ("TextTrimming", "CharacterEllipsis"));
        AssertAttributes(date, ("HorizontalAlignment", "Right"), ("TextAlignment", "Right"));

        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Border.content-row.news-content-row",
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Sm}"),
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
    }

    [Fact]
    public void MainWindow_CarouselNavigation_UsesTokenizedHitTargetsAndLocalizedNames()
    {
        var view = LoadPresentationXaml("Views/MainWindow.axaml");
        foreach (var (command, expectedName) in new[]
        {
            ("{Binding RemoteContent.SelectPreviousBannerCommand}", "{Binding Shell.I18n[previousBanner]}"),
            ("{Binding RemoteContent.SelectNextBannerCommand}", "{Binding Shell.I18n[nextBanner]}")
        })
        {
            var button = view.Descendants().Single(e => e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == command);
            var icon = button.Elements().Single(e => e.Name.LocalName == "MaterialIcon");
            Assert.True(HasClass(button, "carousel-navigation"));
            Assert.Equal(expectedName, button.Attribute("ToolTip.Tip")?.Value);
            Assert.Equal(expectedName, GetLocalAttribute(button, "AutomationProperties.Name"));
            AssertAttributes(icon, ("Width", "{StaticResource Launcher.Icon.Xxl}"), ("Height", "{StaticResource Launcher.Icon.Xxl}"));
        }

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "Button.icon-button.carousel-navigation",
            ("Width", "{StaticResource Launcher.Control.Height.Setting}"),
            ("Height", "{StaticResource Launcher.Control.Height.Setting}"));
        AssertStyleSetters(styles, "Button.icon-button.carousel-navigation:pointerover", ("Background", "{StaticResource Launcher.Color.Chrome.Hover}"));
        AssertStyleSetters(styles, "Button.icon-button.carousel-navigation:pressed", ("Background", "{StaticResource Launcher.Color.Chrome.Pressed}"));
    }

    [Fact]
    public void MainWindow_CarouselControls_OverlayNavigationWithoutPageText()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var stage = FindSingle(doc, "Grid", "banner-stage");
        Assert.Equal("Border", stage.Parent!.Name.LocalName);
        Assert.True(HasClass(stage.Parent, "banner-frame"));

        var navButtons = stage.Descendants().Where(e => e.Name.LocalName == "Button" && HasClass(e, "carousel-navigation")).ToArray();
        var edgeGradients = stage.Descendants().Where(e => e.Name.LocalName == "Border" && HasClass(e, "banner-edge-gradient")).ToArray();
        var dots = stage.Descendants().Where(e => e.Name.LocalName == "Border" && HasClass(e, "banner-dot")).ToArray();

        AssertAttributes(FindSingle(stage, "Button", "banner-link"),
            ("AutomationProperties.Name", "{Binding #Root.((vm:MainWindowViewModel)DataContext).Shell.I18n[banner]}"));
        Assert.DoesNotContain(stage.Descendants(), e => HasClass(e, "banner-page-indicator"));
        Assert.Equal(2, navButtons.Length);
        Assert.Equal(2, edgeGradients.Length);
        Assert.All(navButtons, b =>
        {
            AssertAttributes(b, ("IsEnabled", "{Binding RemoteContent.HasMultipleBanners}"));
            Assert.NotNull(b.Attribute("ToolTip.Tip"));
            Assert.NotNull(b.Attribute("AutomationProperties.Name"));
        });
        Assert.NotEmpty(dots);
        Assert.DoesNotContain(stage.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "dot"));
        Assert.DoesNotContain(stage.Descendants(), e => e.Attributes().Any(a => a.Value.Contains("SelectBannerCommand", StringComparison.Ordinal)));
        AssertAttributes(FindSingle(stage, "Grid", "banner-indicators"),
            ("IsHitTestVisible", "False"),
            ("Margin", "{StaticResource Launcher.Component.Banner.Indicator.Margin}"));
        Assert.DoesNotContain(doc.Descendants(), e => e.Attributes().Any(a =>
            a.Value.Contains("ToggleCarouselLoop", StringComparison.Ordinal) || a.Value.Contains("CarouselPause", StringComparison.Ordinal)));

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var remoteStyles = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        AssertStyleSetters(styles, "Button.banner-link", ("Background", "{StaticResource Launcher.Color.Transparent}"));
        Assert.DoesNotContain(styles.Descendants(), e =>
            e.Name.LocalName == "Style" && e.Attribute("Selector")?.Value is "Button.banner-link:pointerover" or "Button.banner-link:pressed");
        AssertStyleSetters(styles, "Border.banner-frame", ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"), ("ClipToBounds", "True"));
        AssertStyleSetters(styles, "Button.banner-control",
            ("Background", "{StaticResource Launcher.Color.Transparent}"),
            ("Foreground", "{StaticResource Launcher.Text.OnChrome}"),
            ("Opacity", "0"),
            ("IsHitTestVisible", "False"));
        AssertStyleSetters(styles, "Button.banner-control.carousel-navigation", ("Margin", "{StaticResource Launcher.Spacing.Thickness.Sm}"));
        AssertStyleSetters(styles, "Border.banner-edge-gradient",
            ("Width", "{StaticResource Launcher.Layout.Banner.EdgeGradient.Width}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Opacity", "0"));
        AssertStyleSetters(styles, "Grid.banner-stage.active > Border.banner-edge-gradient", ("Opacity", "1"));
        AssertStyleSetters(remoteStyles, "Border.banner-dot",
            ("Background", "{DynamicResource Launcher.Color.Carousel.Dot.Inactive}"),
            ("Width", "{StaticResource Launcher.Spacing.Xs}"),
            ("Height", "{StaticResource Launcher.Spacing.Xs}"),
            ("CornerRadius", "{StaticResource Launcher.Component.Banner.Indicator.CornerRadius}"));
        AssertStyleSetters(remoteStyles, "Border.banner-dot.active",
            ("Background", "{DynamicResource Launcher.Color.Carousel.Dot.Active}"),
            ("Width", "{StaticResource Launcher.Spacing.Md}"));
        AssertStyleSetters(styles, "Grid.banner-stage.active > Button.banner-control", ("Opacity", "1"), ("IsHitTestVisible", "True"));
        AssertStyleSetters(styles, "Grid.banner-stage.active > Grid.banner-control", ("IsHitTestVisible", "True"));
        AssertStyleSetters(styles, "Grid.banner-stage.active > Button.banner-control:disabled", ("Opacity", "{StaticResource Launcher.StateLayer.Disabled.Content}"));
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
        Assert.Contains("{Binding Operations.CompactTaskSummary}", card, StringComparison.Ordinal);
        Assert.DoesNotContain("ToggleTaskDetails", card, StringComparison.Ordinal);
        Assert.DoesNotContain("ScrollViewer", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Settings.Editor", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Settings.Editor", view, StringComparison.Ordinal);
    }

    [Fact]
    public void MainWindow_SocialActions_AddTopRightVerticalIconButtonsAndUseRemoteContentVisibilitySetting()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var actions = FindSingle(doc, "StackPanel", "social-actions");
        var official = actions.Elements().Single(e => e.Name.LocalName == "Button" && HasClass(e, "official-site"));
        var items = actions.Elements().Single(e => e.Name.LocalName == "ItemsControl");
        var actionButton = FindSingle(items, "Button", "social-action");
        var layoutPanel = doc.Descendants().Single(e =>
            e.Name.LocalName == "Panel"
            && e.Elements().Any(c => c.Name.LocalName == "Border" && HasClass(c, "remote-surface"))
            && e.Elements().Any(c => c.Name.LocalName == "StackPanel" && HasClass(c, "social-actions")));

        Assert.Contains(layoutPanel.Elements(), e => e.Name.LocalName == "Border" && HasClass(e, "remote-surface"));
        AssertAttributes(items, ("IsVisible", "{Binding RemoteContent.HasRemoteContent}"), ("ItemsSource", "{Binding RemoteContent.SocialMediaItems}"));
        AssertAttributes(FindSingle(items, "StackPanel"), ("Orientation", "Vertical"));
        Assert.True(HasClass(actionButton, "social-chip"));
        AssertAttributes(actionButton, ("ToolTip.Tip", "{Binding Title}"), ("AutomationProperties.Name", "{Binding Title}"));
        Assert.DoesNotContain(actionButton.Descendants(), e => e.Name.LocalName == "TextBlock");

        Assert.True(HasClass(official, "social-chip"));
        Assert.True(HasClass(official, "social-action"));
        AssertAttributes(official,
            ("IsVisible", "{Binding RemoteContent.HasRemoteContent}"),
            ("ToolTip.Tip", "{Binding Shell.I18n[officialSite]}"),
            ("AutomationProperties.Name", "{Binding Shell.I18n[officialSite]}"),
            ("Command", "{Binding WindowChrome.OpenOfficialSiteCommand}"));
        Assert.DoesNotContain(official.Descendants(), e => e.Name.LocalName == "TextBlock");
        Assert.Equal("Web", FindSingle(official, "MaterialIcon").Attribute("Kind")?.Value);
        Assert.Equal("Button", actions.Elements().First().Name.LocalName);
        Assert.True(HasClass(actions.Elements().First(), "official-site"));

        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "StackPanel.social-actions",
            ("HorizontalAlignment", "Right"),
            ("VerticalAlignment", "Top"),
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.Xl}"));
        AssertStyleSetters(LoadPresentationXaml("Views/Styles/RemoteContent.axaml"), "Button.social-chip.social-action",
            ("Width", "{StaticResource Launcher.Control.Height.Setting}"),
            ("Height", "{StaticResource Launcher.Control.Height.Setting}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.None}"));
    }
}
