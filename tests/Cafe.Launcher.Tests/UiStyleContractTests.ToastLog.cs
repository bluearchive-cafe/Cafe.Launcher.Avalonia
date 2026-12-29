using System.Xml.Linq;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

// Toast and log viewer contracts: overlay z-index, hit testing, card layout,
// progress reporting, and the diagnostics log viewer surface.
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
    public void LogViewer_UserFacingTextUsesLocalizationBindings()
    {
        var logViewer = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowLogViewerOverlay.axaml"));
        var settings = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowSettingsOverlay.axaml"));

        foreach (var literal in new[] { "Log Viewer", "Search...", "No matching log entries.", "Export Logs", "View Log", "Open Data Directory" })
        {
            Assert.DoesNotContain($"Text=\"{literal}\"", logViewer, StringComparison.Ordinal);
            Assert.DoesNotContain($"Text=\"{literal}\"", settings, StringComparison.Ordinal);
            Assert.DoesNotContain($"PlaceholderText=\"{literal}\"", logViewer, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LogViewer_EmptyStateUsesExplicitViewModelStateAndContainer()
    {
        var document = LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml");
        var emptyState = FindSingle(document, "Border", "log-empty-state");
        AssertAttributes(emptyState, ("IsVisible", "{Binding LogViewer.IsEmpty}"));
        Assert.Contains(emptyState.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.I18n[logNoMatchingEntries]}");

        AssertStyleSetters(LoadPresentationXaml("Views/Styles/Diagnostics.axaml"),
            "Border.log-empty-state TextBlock.media-placeholder-text",
            ("Foreground", "{DynamicResource Launcher.Text.Secondary}"));
    }

    [Fact]
    public void LogViewer_UsesStableHeightAndBoundedWidth()
    {
        var dialog = FindSingle(LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml"), "DialogSurface");
        AssertAttributes(dialog,
            ("MaxWidth", "{StaticResource Launcher.Layout.LogViewer.Width}"),
            ("MaxHeight", "{StaticResource Launcher.Layout.LogViewer.Height}"),
            ("Height", "{StaticResource Launcher.Layout.LogViewer.Height}"),
            ("Width", null));
        Assert.Contains(dialog.Elements(), e => e.Name.LocalName == "DialogSurface.Toolbar");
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

    [Fact]
    public void ToastPrimaryAction_UsesSnackbarInversePrimaryTextAction()
    {
        var toastView = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        var primaryButton = FindSingle(toastView, "Button", "toast-primary-action");
        Assert.True(HasClass(primaryButton, "primary-action"));

        var toastStyles = LoadPresentationXaml("Views/Styles/Toast.axaml");
        AssertStyleSetters(toastStyles, "Button.toast-primary-action",
            ("MinWidth", "{StaticResource Launcher.Control.Size.None}"),
            ("MinHeight", "{StaticResource Launcher.Component.Toast.Action.MinHeight}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Horizontal.Md}"),
            ("Margin", "{StaticResource Launcher.Spacing.Thickness.Right.Sm}"),
            ("Background", "{StaticResource Launcher.Color.Transparent}"),
            ("Foreground", "{DynamicResource Launcher.Color.InversePrimary}"));
    }

    [Fact]
    public void ToastSecondaryAction_UsesSnackbarInverseOnSurfaceTextAction()
    {
        var toastStyles = LoadPresentationXaml("Views/Styles/Toast.axaml");
        AssertStyleSetters(toastStyles, "Button.toast-secondary-action",
            ("Theme", "{StaticResource Launcher.Component.Button.Theme}"),
            ("Background", "{StaticResource Launcher.Color.Transparent}"),
            ("Foreground", "{DynamicResource Launcher.Color.InverseOnSurface}"),
            ("MinWidth", "{StaticResource Launcher.Control.Size.None}"),
            ("MinHeight", "{StaticResource Launcher.Component.Toast.Action.MinHeight}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Horizontal.Md}"),
            ("BorderBrush", null));

        AssertStyleSetters(toastStyles, "Button.toast-secondary-action:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.InverseOnSurface}"));
    }

    [Fact]
    public void LogViewer_FilterControlsShareHeightAndSingleBottomGap()
    {
        var document = LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml");
        var filterList = Assert.Single(document.Descendants(), e =>
            e.Name.LocalName == "ItemsControl" && e.Attribute("ItemsSource")?.Value == "{Binding LogViewer.SeverityFilters}");
        Assert.Single(filterList.Descendants(), e => e.Name.LocalName == "WrapPanel");
        var filterButton = Assert.Single(filterList.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "log-filter"));
        AssertAttributes(filterButton,
            ("Classes.active", "{Binding IsActive}"),
            ("Command", "{Binding SelectCommand}"),
            ("AutomationProperties.Name", "{Binding Label}"));
        AssertAttributes(FindSingle(document, "TextBox", "log-search"),
            ("MinHeight", "{StaticResource Launcher.Control.Height.Setting}"),
            ("Height", null));

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        Assert.Equal("{StaticResource Launcher.Control.Height.Chip}",
            GetControlThemeSetters(styles, "Launcher.Component.FilterChip.Theme")["MinHeight"]);
        AssertStyleSetters(styles, "Grid.log-filter-bar", ("Margin", "{StaticResource Launcher.Component.LogViewer.FilterBar.Margin}"));

        var app = LoadHostXaml("App.axaml");
        var filterMargin = GetResourceValue(app, "Launcher.Component.LogViewer.FilterBar.Margin").Split(',');
        var bodyPadding = GetResourceValue(app, "Launcher.Component.Dialog.Panel.Body.Padding").Split(',');
        Assert.Equal(bodyPadding[0], filterMargin[0]);
        Assert.Equal(bodyPadding[2], filterMargin[2]);
    }

    [Fact]
    public void LogViewer_ContentUsesSingleDialogBodyInset()
    {
        var loadEarlier = FindSingle(LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml"), "Button", "log-load-earlier");
        AssertAttributes(loadEarlier, ("Margin", "{StaticResource Launcher.Component.Dialog.Content.BottomMargin}"));

        var styles = LoadPresentationXaml("Views/Styles/Diagnostics.axaml");
        AssertStyleSetters(styles, "ListBox.log-entry-list", ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "Border.log-empty-state", ("Margin", "{StaticResource Launcher.Spacing.Thickness.None}"));
    }

    [Fact]
    public void LogViewer_ListTopIsFlush_GapLivesInFixedFilterBarRow()
    {
        var logDoc = LoadPresentationXaml("Views/MainWindowLogViewerOverlay.axaml");
        var surface = FindSingle(logDoc, "DialogSurface");
        Assert.True(HasClass(surface, "log-surface"));
        Assert.Equal("True", surface.Attribute("UseDirectContent")?.Value);
        AssertAttributes(FindSingle(logDoc, "Grid", "log-content"),
            ("Margin", "{StaticResource Launcher.Component.LogViewer.Body.Padding}"));
        // The template ScrollViewer is collapsed under UseDirectContent=True; its padding override was dead.
        Assert.DoesNotContain(LoadPresentationXaml("Views/Styles/DialogSurface.axaml").Descendants(),
            e => e.Name.LocalName == "Style" && (e.Attribute("Selector")?.Value?.Contains("log-surface", StringComparison.Ordinal) ?? false));

        var app = LoadHostXaml("App.axaml");
        var bodyPadding = GetResourceValue(app, "Launcher.Component.LogViewer.Body.Padding").Split(',');
        var filterMargin = GetResourceValue(app, "Launcher.Component.LogViewer.FilterBar.Margin").Split(',');
        Assert.Equal("0", bodyPadding[1]);
        Assert.Equal(bodyPadding[0], filterMargin[0]);
        Assert.Equal(bodyPadding[2], filterMargin[2]);
        Assert.Equal(bodyPadding[3], filterMargin[3]);
    }

    [Fact]
    public void ToastOverlay_NewMeasurements_UseLauncherTokens()
    {
        var toastStyles = File.ReadAllText(TestRepository.FromPresentationRoot("Views/Styles/Toast.axaml"));
        Assert.DoesNotContain("MinHeight\" Value=\"30\"", toastStyles, StringComparison.Ordinal);
        Assert.DoesNotContain("Padding\" Value=\"12,8\"", toastStyles, StringComparison.Ordinal);
    }

    [Fact]
    public void ToastCards_UseM3SnackbarInverseSurfaceAndElevationShadow() =>
        AssertStyleSetters(LoadPresentationXaml("Views/Styles/Toast.axaml"), "Border.toast-card",
            ("Background", "{DynamicResource Launcher.Color.InverseSurface}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Xs}"),
            ("BoxShadow", "{helpers:BoxShadows {StaticResource Launcher.Elevation.Shadow.Snackbar}}"));

    [Fact]
    public void ToastActions_UseTitleAlignedGridAndPrimaryFirstLeftAlignedLayout()
    {
        var document = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        AssertAttributes(document.Descendants().Single(e => HasClass(e, "toast-layout")), ("ColumnDefinitions", "Auto,*,Auto"), ("RowDefinitions", "Auto,Auto,Auto"));
        AssertAttributes(document.Descendants().Single(e => HasClass(e, "toast-title")), ("Text", "{Binding Title}"), ("Grid.Row", "0"), ("Grid.Column", "1"));
        AssertAttributes(document.Descendants().Single(e => HasClass(e, "toast-icon")), ("Grid.Row", "0"), ("Grid.Column", "0"), ("VerticalAlignment", "Center"), ("Margin", null));
        Assert.DoesNotContain(document.Descendants(), e => HasClass(e, "toast-rail"));

        var actions = document.Descendants().Single(e => HasClass(e, "toast-actions"));
        AssertAttributes(actions, ("Grid.Row", "2"), ("Grid.Column", "1"), ("HorizontalAlignment", "Left"));
        var buttons = actions.Elements().Where(e => e.Name.LocalName == "Button").ToArray();
        Assert.Equal(2, buttons.Length);
        Assert.True(HasClass(buttons[0], "toast-primary-action"));
        Assert.True(HasClass(buttons[1], "toast-secondary-action"));
        AssertAttributes(buttons[0],
            ("Command", "{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Toasts.ExecutePrimaryToastActionCommand}"),
            ("CommandParameter", "{Binding Id}"), ("AutomationProperties.Name", "{Binding PrimaryActionLabel}"));
        AssertAttributes(buttons[1],
            ("Command", "{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Toasts.ExecuteSecondaryToastActionCommand}"),
            ("CommandParameter", "{Binding Id}"), ("AutomationProperties.Name", "{Binding SecondaryActionLabel}"));

        AssertStyleSetters(LoadPresentationXaml("Views/Styles/Toast.axaml"),
            "TextBlock.toast-title", ("FontSize", "{StaticResource Launcher.Typography.FontSize.Body.Md}"));
    }

    [Fact]
    public void ToastProgress_ShowsOnlyActionExecutingIndeterminateBar()
    {
        var document = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        var bar = Assert.Single(document.Descendants(), e => HasClass(e, "toast-progress"));
        AssertAttributes(bar, ("Grid.Row", "1"), ("IsVisible", "{Binding IsActionExecuting}"), ("IsIndeterminate", "True"));

        var styles = LoadPresentationXaml("Views/Styles/Toast.axaml");
        AssertStyleSetters(styles, "ProgressBar.toast-progress", ("Height", "{StaticResource Launcher.Component.Toast.Action.Progress.Height}"));
        var progressStyle = styles.Descendants().Single(e => e.Name.LocalName == "Style" && e.Attribute("Selector")?.Value == "ProgressBar.toast-progress");
        Assert.DoesNotContain(progressStyle.Descendants(), e => e.Name.LocalName == "DoubleTransition" && e.Attribute("Property")?.Value == "Value");
        AssertStyleSetters(styles, "Border.toast-card",
            ("MinWidth", "{StaticResource Launcher.Component.Toast.Width}"),
            ("MaxWidth", "{StaticResource Launcher.Component.Toast.Width}"));
    }

}
