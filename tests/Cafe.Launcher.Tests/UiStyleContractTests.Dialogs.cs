using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

// Dialog surface and overlay invariants: z-order stacking, focus trapping,
// ADR-010 default sync, ADR-040 action ordering, and keyboard-only focus rings.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void OverlayOrder_IsBaseThenSettingsThenDialogsThenToast()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.axaml");
        var all = doc.Descendants().ToList();
        var overlays = new[] { "MainWindowSettingsOverlay", "MainWindowLogViewerOverlay", "MainWindowDialogsOverlay", "MainWindowToastOverlay" }
            .Select(name => FindSingle(doc, name))
            .ToArray();

        for (var i = 0; i < overlays.Length - 1; i++)
            Assert.True(all.IndexOf(overlays[i]) < all.IndexOf(overlays[i + 1]));

        AssertAttributes(overlays[0], ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexSettings}"));
        AssertAttributes(overlays[2], ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexDialog}"));
        AssertAttributes(overlays[3], ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexToast}"));
    }

    [Fact]
    public void DialogLayer_DeclaresLayerZIndexOnEachSurfaceNotInStyles()
    {
        var doc = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml");
        AssertAttributes(FindSingle(doc, "SetupWizardOverlay"), ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexSetupWizard}"));

        var exitConfirmation = doc.Descendants().Single(e =>
            e.Name.LocalName == "ConfirmDialog" && e.Attribute("IsOpen")?.Value == "{Binding Dialogs.SetupWizardExitConfirm.IsVisible}");
        AssertAttributes(exitConfirmation, ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexSetupWizardConfirmation}"));

        var dialogSurfaces = doc.Descendants()
            .Where(e => !ReferenceEquals(e, exitConfirmation))
            .Where(e => e.Name.LocalName is "ConfirmDialog" or "UninstallDialog" or "ResourcePanelOverlay"
                || (e.Name.LocalName == "Grid" && HasClass(e, "dialog-overlay")))
            .ToArray();

        Assert.NotEmpty(dialogSurfaces);
        Assert.All(dialogSurfaces, e => AssertAttributes(e, ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexDialog}")));
    }

    [Fact]
    public void AppDialogSurfaceTokens_MatchGeneratorDeclaredDefaults() // ADR-010
    {
        var doc = LoadHostXaml("App.axaml");
        foreach (var (key, light, dark) in MaterialSchemeGenerator.DialogSurfaceDefaults.Concat(MaterialSchemeGenerator.NeutralContentDefaults))
        {
            Assert.Equal(light, ReadThemeBrushColor(doc, "Light", key));
            Assert.Equal(dark, ReadThemeBrushColor(doc, "Dark", key));
        }
    }

    [Fact]
    public void OverlayStyles_LeaveLayerOrderToUseSites()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        foreach (var selector in new[] { "Grid.settings-overlay", "Grid.dialog-overlay", "Grid.setup-wizard-overlay" })
            AssertStyleSetters(styles, selector, ("ZIndex", null));
    }

    [Fact]
    public void OverlayLayerConstants_AreStrictlyOrdered()
    {
        Assert.True(LauncherConstants.ZIndexSettings < LauncherConstants.ZIndexDialog);
        Assert.True(LauncherConstants.ZIndexDialog < LauncherConstants.ZIndexSetupWizard);
        Assert.True(LauncherConstants.ZIndexSetupWizard < LauncherConstants.ZIndexSetupWizardConfirmation);
        Assert.True(LauncherConstants.ZIndexSetupWizardConfirmation < LauncherConstants.ZIndexToast);
    }

    [Fact]
    public void OverlayStyles_TrapAndRestoreKeyboardFocus()
    {
        var styles = string.Join("\n", StyleFiles.Select(f => File.ReadAllText(TestRepository.FromPresentationRoot(f))));
        var behavior = File.ReadAllText(TestRepository.FromPresentationRoot("Views/OverlayFocusBehavior.cs"));

        Assert.Equal(1, Regex.Count(styles, "KeyboardNavigation.TabNavigation\" Value=\"Cycle", RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(styles, "OverlayFocusBehavior.IsEnabled\" Value=\"True", RegexOptions.CultureInvariant));
        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"),
            "Grid.settings-overlay, Grid.dialog-overlay, Grid.setup-wizard-overlay",
            ("Background", "{StaticResource Launcher.Color.Overlay.Scrim.Md}"),
            ("KeyboardNavigation.TabNavigation", "Cycle"),
            ("views:OverlayFocusBehavior.IsEnabled", "True"));
        Assert.Contains("previousFocus = focusManager.GetFocusedElement()", behavior, StringComparison.Ordinal);
        Assert.Contains("?.Focus(NavigationMethod.Unspecified)", behavior, StringComparison.Ordinal);
        Assert.Contains("focus?.Focus(NavigationMethod.Unspecified)", behavior, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Controls/ConfirmDialog.axaml")]
    [InlineData("Views/MainWindowDialogsOverlay.axaml")]
    [InlineData("Views/MainWindowLogExportOverlay.axaml")]
    [InlineData("Views/MainWindowLogViewerOverlay.axaml")]
    [InlineData("Views/ResourcePanelOverlay.axaml")]
    public void DialogActionBands_PutDoItActionsBeforeSafeActions(string relativePath)
    {
        var bands = LoadPresentationXaml(relativePath).Descendants()
            .Where(e => e.Name.LocalName == "StackPanel" && HasClass(e, "confirm-actions")).ToArray();
        Assert.NotEmpty(bands);

        foreach (var band in bands)
        {
            var buttons = band.Descendants().Where(e => e.Name.LocalName == "Button").ToList();
            var lastDoIt = buttons.FindLastIndex(b => HasClass(b, "primary-action") || HasClass(b, "danger-action"));
            var firstSafe = buttons.FindIndex(b => HasClass(b, "flat-action"));
            if (lastDoIt >= 0 && firstSafe >= 0)
                Assert.True(lastDoIt < firstSafe, $"{relativePath}: do-it 动作必须在安全动作之前（do-it #{lastDoIt}, safe #{firstSafe}）。");
        }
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
    public void FocusVisual_IsKeyboardOnly()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");

        AssertStyleSetters(doc, "Control", ("FocusAdorner", "{x:Null}"));
        AssertStyleSetters(doc, "Button:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"));
        var actionTheme = GetActionThemeSetters(doc);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", actionTheme["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Focus}", actionTheme["BorderThickness"]);
        Assert.Equal("{DynamicResource Launcher.Color.OnSecondaryContainer}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:focus-visible")["BorderBrush"]);
        AssertStyleSetters(doc, "Button.primary-action:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.OnPrimary}"));
        AssertStyleSetters(doc, "Button.danger-action:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.OnError}"));

        foreach (var path in new[] { "Views/OverlayFocusBehavior.cs", "Controls/ConfirmDialog.axaml.cs" })
            Assert.DoesNotContain("Focus(NavigationMethod.Tab)", File.ReadAllText(TestRepository.FromPresentationRoot(path)), StringComparison.Ordinal);
    }
}
