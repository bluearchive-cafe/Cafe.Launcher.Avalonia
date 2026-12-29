using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

// Dialog surface and overlay contracts: z-order, hairline footers, confirm
// dialog anatomy, critical action naming, and DialogSurface theme internals.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void UpdateProgressArea_UsesTopDividerAndShowsDownloadSpeed()
    {
        var doc = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml");
        var divider = FindSingle(doc, "Border", "update-progress-divider");
        var speed = doc.Descendants().Single(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Dialogs.LauncherUpdate.DownloadSpeedText}");

        Assert.True(HasClass(divider, "m3-divider"));
        AssertAttributes(divider, ("IsVisible", "{Binding Dialogs.LauncherUpdate.IsApplying}"));
        AssertAttributes(speed, ("IsVisible", "{Binding Dialogs.LauncherUpdate.IsDownloading}"));
    }

    [Fact]
    public void DialogAlert_LeftAccentBar_IsNotClippedByARoundedCorner()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "Border.inline-banner",
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Md}"));
    }

    [Fact]
    public void UpdateReleaseNotesPreview_UsesGfmCompatibleParserProfile()
    {
        var doc = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml");
        XNamespace controls = "using:Cafe.Launcher.UI.Controls";
        Assert.Single(doc.Descendants(controls + "RemoteMarkdownView"));

        var styles = File.ReadAllText(TestRepository.FromPresentationRoot("Views/Styles/Markdown.axaml"));
        foreach (var expected in new[]
        {
            "controls|RemoteMarkdownView",
            "{DynamicResource Launcher.Text.Primary}",
            "{DynamicResource Launcher.Color.Content.Row}",
            "{DynamicResource Launcher.Color.Card.Border}"
        })
        {
            Assert.Contains(expected, styles, StringComparison.Ordinal);
        }

        Assert.Contains(
            "avares://MarkView.Avalonia/Themes/MarkdownTheme.axaml",
            File.ReadAllText(TestRepository.FromHostRoot("App.axaml")),
            StringComparison.Ordinal);
    }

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
    public void SecondaryOverlays_CriticalActionsExposeLocalizedAutomationNames()
    {
        (string Path, (string Command, string ExpectedName)[] Actions)[] cases =
        [
            ("Views/ResourcePanelOverlay.axaml",
            [
                ("{Binding ResourcePanel.SaveManualResourcePanelUidCommand}", "{Binding Shell.I18n[resourcePanelSaveUid]}"),
                ("{Binding ResourcePanel.CancelEditResourcePanelUidCommand}", "{Binding Shell.I18n[cancel]}"),
                ("{Binding ResourcePanel.BeginEditResourcePanelUidCommand}", "{Binding Shell.I18n[resourcePanelChangeUid]}"),
                ("{Binding ResourcePanel.RefreshResourcePanelCommand}", "{Binding Shell.I18n[resourcePanelRefresh]}"),
                ("{Binding ResourcePanel.SaveResourcePanelCommand}", "{Binding Shell.I18n[resourcePanelSave]}")
            ]),
            ("Views/MainWindowLogViewerOverlay.axaml",
            [
                ("{Binding LogViewer.CloseCommand}", "{Binding Shell.I18n[close]}"),
                ("{Binding LogExport.OpenCommand}", "{Binding Shell.I18n[exportLogs]}")
            ]),
            ("Views/MainWindowLogExportOverlay.axaml",
            [
                ("{Binding LogExport.CloseCommand}", "{Binding Shell.I18n[cancel]}"),
                ("{Binding LogExport.ExportCommand}", "{Binding Shell.I18n[logExportConfirm]}")
            ]),
            ("Views/MainWindowToastOverlay.axaml",
            [
                ("{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Toasts.DismissToastCommand}",
                 "{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Shell.I18n[close]}")
            ]),
            ("Views/SetupWizardOverlay.axaml",
            [
                ("{Binding Dialogs.ShowSetupWizardExitConfirmCommand}", "{Binding Shell.I18n[setupWizardSkip]}"),
                ("{Binding Dialogs.SetupWizard.BrowseGamePathCommand}", "{Binding Shell.I18n[setupWizardBrowse]}"),
                ("{Binding Dialogs.SetupWizard.PreviousCommand}", "{Binding Shell.I18n[setupWizardPrevious]}"),
                ("{Binding Dialogs.SetupWizard.NextCommand}", "{Binding Shell.I18n[setupWizardNext]}"),
                ("{Binding Dialogs.SetupWizard.CompleteCommand}", "{Binding Shell.I18n[setupWizardFinish]}")
            ])
        ];

        foreach (var (path, actions) in cases)
        {
            var doc = LoadPresentationXaml(path);
            foreach (var (command, expectedName) in actions)
            {
                var buttons = doc.Descendants().Where(e => e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == command).ToList();
                Assert.NotEmpty(buttons);
                Assert.All(buttons, b => Assert.Equal(expectedName, GetLocalAttribute(b, "AutomationProperties.Name")));
            }
        }
    }

    [Fact]
    public void ResourcePanel_InputsAndResourceChoicesExposeMeaningfulAutomationNames()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        var panel = FindMotionOverlay(doc, "{Binding ResourcePanel.IsResourcePanelVisible}");
        var uidInputs = panel.Descendants().Where(e =>
            e.Name.LocalName == "TextBox" && e.Attribute("Text")?.Value == "{Binding ResourcePanel.ManualResourcePanelUid, Mode=TwoWay}").ToList();
        var segments = panel.Descendants().Where(e => e.Name.LocalName == "RadioButton" && HasClass(e, "segment-option")).ToList();
        var resourceSwitch = FindSingle(doc, "CheckBox");

        Assert.Equal(2, uidInputs.Count);
        Assert.All(uidInputs, input => Assert.Equal("{Binding Shell.I18n[resourcePanelUid]}", GetLocalAttribute(input, "AutomationProperties.Name")));
        Assert.Equal(2, segments.Count);
        string[] expectedSources = ["{Binding Shell.I18n[resourcePanelUidSourceAuto]}", "{Binding Shell.I18n[resourcePanelUidSourceCustom]}"];
        Assert.All(segments, s => Assert.Contains(GetLocalAttribute(s, "AutomationProperties.Name"), expectedSources));
        Assert.Equal("{Binding DisplayName}", GetLocalAttribute(resourceSwitch, "AutomationProperties.Name"));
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
    public void ToastCloseButton_WhenRendered_UsesLocalizedAutomationNameAndToolTip()
    {
        var doc = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        var closeButton = doc.Descendants().Single(e =>
            e.Name.LocalName == "Button"
            && e.Attribute("Command")?.Value == "{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Toasts.DismissToastCommand}");
        const string expected = "{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).Shell.I18n[close]}";

        Assert.Equal(expected, GetLocalAttribute(closeButton, "AutomationProperties.Name"));
        Assert.Equal(expected, GetLocalAttribute(closeButton, "ToolTip.Tip"));
    }

    [Fact]
    public void ConfirmDialog_LongContentScrollsWhileActionsRemainFixed()
    {
        var doc = LoadPresentationXaml("Controls/ConfirmDialog.axaml");
        AssertAttributes(FindSingle(doc, "DialogSurface"),
            ("Form", "Basic"),
            ("MaxHeight", "{StaticResource Launcher.Component.Dialog.Confirm.MaxHeight}"),
            ("MinWidth", "{StaticResource Launcher.Component.Dialog.Confirm.MinWidth}"),
            ("VerticalAlignment", "Center"),
            ("Subtitle", null));
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "dialog-footer"));
        Assert.Equal("480", GetResourceValue(LoadHostXaml("App.axaml"), "Launcher.Component.Dialog.Confirm.MaxHeight"));
        Assert.Equal(3, FindSingle(doc, "StackPanel", "confirm-actions").Elements().Count(e => e.Name.LocalName == "Button"));
    }

    [Fact]
    public void DialogsOverlay_DialogsUseHairlineFooterForActions()
    {
        var text = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowDialogsOverlay.axaml"));
        Assert.Equal(1, Regex.Count(text, @"Form=""Panel""", RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(text, @"Form=""Basic""", RegexOptions.CultureInvariant));
        Assert.Equal(2, Regex.Count(text, @"Classes=""motion-surface""", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("dialog-footer", text, StringComparison.Ordinal);

        var panels = Regex.Matches(text, @"<controls:DialogSurface\b[^>]*>", RegexOptions.CultureInvariant)
            .Count(m => m.Value.Contains(@"Form=""Panel""", StringComparison.Ordinal));
        Assert.Equal(1, panels);

        var overlayDoc = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml");
        var noticeSurface = Assert.Single(overlayDoc.Descendants(), e =>
            e.Name.LocalName == "DialogSurface" && e.Attribute("Form")?.Value == "Basic");
        var noticeConfirm = Assert.Single(noticeSurface.Descendants(), e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding Dialogs.DismissNoticeCommand}");
        Assert.Equal("{Binding Dialogs.NoticeDialogConfirmText}", GetLocalAttribute(noticeConfirm, "AutomationProperties.Name"));

        var resourcePanelText = File.ReadAllText(TestRepository.FromPresentationRoot("Views/ResourcePanelOverlay.axaml"));
        Assert.Equal(1, Regex.Count(resourcePanelText, @"Form=""Panel""", RegexOptions.CultureInvariant));
        Assert.Equal(1, Regex.Count(resourcePanelText, @"Classes=""motion-surface""", RegexOptions.CultureInvariant));
        Assert.DoesNotContain("dialog-footer", resourcePanelText, StringComparison.Ordinal);
    }

    [Fact]
    public void CriticalDialogActions_ExposeMatchingLocalizedTooltipsAndAutomationNames()
    {
        var confirmDialog = LoadPresentationXaml("Controls/ConfirmDialog.axaml");
        foreach (var (cls, expected) in new[]
        {
            ("flat-action", "{Binding CancelText, ElementName=Root}"),
            ("primary-action", "{Binding ConfirmText, ElementName=Root}"),
            ("danger-action", "{Binding ConfirmText, ElementName=Root}")
        })
        {
            var button = confirmDialog.Descendants().Single(e => e.Name.LocalName == "Button" && HasClass(e, "dialog-action") && HasClass(e, cls));
            Assert.Equal(expected, button.Attribute("ToolTip.Tip")?.Value);
            Assert.Equal(expected, GetLocalAttribute(button, "AutomationProperties.Name"));
        }

        var settingsOverlay = LoadPresentationXaml("Views/MainWindowSettingsOverlay.axaml");
        foreach (var (command, expected) in new[]
        {
            ("{Binding WindowChrome.ToggleSettingsCommand}", "{Binding Shell.I18n[cancel]}"),
            ("{Binding Settings.SaveSettingsCommand}", "{Binding Settings.SaveButtonText}")
        })
        {
            var button = settingsOverlay.Descendants().Single(e =>
                e.Name.LocalName == "Button" && HasClass(e, "dialog-action") && e.Attribute("Command")?.Value == command);
            Assert.Equal(expected, button.Attribute("ToolTip.Tip")?.Value);
            Assert.Equal(expected, GetLocalAttribute(button, "AutomationProperties.Name"));
        }
    }

    [Fact]
    public void LocalizationManagement_UsesFixedDialogDimensions()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        var dialog = FindMotionOverlay(doc, "{Binding ResourcePanel.IsResourcePanelVisible}")
            .Elements().Single(e => e.Name.LocalName == "DialogSurface");

        AssertAttributes(dialog,
            ("MaxWidth", "{StaticResource Launcher.Layout.ResourcePanel.Width}"),
            ("MaxHeight", "{StaticResource Launcher.Layout.ResourcePanel.Height}"),
            ("Width", null),
            ("Height", null));
    }

    [Fact]
    public void DialogClose_UsesSharedIconButtonFocusRing()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(doc, "Button.dialog-close",
            ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"));
        Assert.DoesNotContain(doc.Descendants(), element =>
            element.Name.LocalName == "Style"
            && element.Attribute("Selector")?.Value == "Button.dialog-close:focus-visible");
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.IconButton.Theme", "^:focus-visible")["BorderBrush"]);
    }

    [Fact]
    public void ConfirmDialogs_UseBasicMessageAndFilledPrimaryActions()
    {
        var control = LoadPresentationXaml("Controls/ConfirmDialog.axaml");
        AssertAttributes(FindSingle(control, "TextBlock", "dialog-message"), ("Text", "{Binding Message, ElementName=Root}"));
        Assert.DoesNotContain(control.Descendants(), e => e.Name.LocalName == "MaterialIcon");
        Assert.DoesNotContain(control.Descendants(), e => e.Name.LocalName == "Button" && HasClass(e, "dialog-close"));
        Assert.Equal(3, control.Descendants().Count(e => e.Name.LocalName == "Button" && HasClass(e, "confirm-dialog-action")));

        AssertAttributes(FindSingle(control, "CheckBox"),
            ("IsChecked", "{Binding IsOptionChecked, ElementName=Root, Mode=TwoWay}"),
            ("Content", "{Binding OptionText, ElementName=Root}"),
            ("AutomationProperties.Name", "{Binding OptionText, ElementName=Root}"));

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        Assert.Equal("{DynamicResource Launcher.Color.OnSecondaryContainer}", GetActionThemeSetters(styles)["Foreground"]);

        AssertStyleSetters(styles, "Button.primary-action",
            ("Background", "{DynamicResource Launcher.Color.Primary}"),
            ("Foreground", "{DynamicResource Launcher.Color.OnPrimary}"));
        AssertStyleSetters(styles, "Button.primary-action:pointerover", ("Background", "{DynamicResource Launcher.Color.Primary.Hover}"));
        AssertStyleSetters(styles, "Button.primary-action:pressed", ("Background", "{DynamicResource Launcher.Color.Primary.Pressed}"));

        AssertStyleSetters(styles, "Button.danger-action",
            ("Background", "{DynamicResource Launcher.Color.Error}"),
            ("Foreground", "{DynamicResource Launcher.Color.OnError}"));
        AssertStyleSetters(styles, "Button.danger-action:pointerover", ("Background", "{DynamicResource Launcher.Color.Error.Hover}"));
        AssertStyleSetters(styles, "Button.danger-action:pressed", ("Background", "{DynamicResource Launcher.Color.Error.Pressed}"));
    }

    [Fact]
    public void ConfirmDialogUsages_ExposeNoDeadAnatomyProperties()
    {
        string[] deadProps = ["IconKind", "AlertTitle", "IsWarningAlert", "IsDangerAlert", "ConfirmIconKind", "CloseToolTip", "DialogMaxWidth", "Description"];
        var usages = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml")
            .Descendants().Where(e => e.Name.LocalName == "ConfirmDialog").ToArray();
        Assert.Equal(9, usages.Length);

        foreach (var usage in usages)
        {
            foreach (var dead in deadProps) Assert.Null(usage.Attribute(dead));
            foreach (var req in new[] { "Title", "Message", "CancelCommand", "ConfirmCommand" }) Assert.NotNull(usage.Attribute(req));
        }
    }

    [Fact]
    public void ResourcePanel_ChangeUidAction_RemainsVisibleForAutoSource()
    {
        var button = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml").Descendants().Single(e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding ResourcePanel.BeginEditResourcePanelUidCommand}");
        Assert.Null(button.Attribute("IsVisible"));
    }

    [Fact]
    public void ResourcePanel_StatusStripHasVisibleSurfaceAndBorder()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        var banners = doc.Descendants().Where(e => e.Name.LocalName == "InlineBanner").ToArray();
        Assert.Equal(3, banners.Length);
        Assert.Contains(banners, b => b.Attribute("Severity")?.Value == "Info"
            && b.Attribute("Message")?.Value == "{Binding Shell.I18n[resourcePanelUidGenerationHint]}");
        Assert.Contains(banners, b => b.Attribute("Message")?.Value == "{Binding ResourcePanel.ResourcePanelMessage}"
            && b.Attribute("IsVisible")?.Value == "{Binding !ResourcePanel.IsResourcePanelMessageError}");
        Assert.Contains(banners, b => b.Attribute("Severity")?.Value == "Danger"
            && b.Attribute("Message")?.Value == "{Binding ResourcePanel.ResourcePanelMessage}"
            && b.Attribute("IsVisible")?.Value == "{Binding ResourcePanel.IsResourcePanelMessageError}");

        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "Border.inline-banner",
            ("Background", "{DynamicResource Launcher.Color.SurfaceContainer}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Md}"));
        AssertStyleSetters(styles, "Border.inline-banner.danger",
            ("Background", "{DynamicResource Launcher.Color.Danger.Soft}"));
    }

    [Fact]
    public void ResourcePanel_UidCard_IsSingleCardWithThreeMutuallyExclusiveStates()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        var uidCard = FindSingle(doc, "Border", "uid-card");
        Assert.True(HasClass(uidCard, "dialog-card"));
        foreach (var state in new[]
        {
            "{Binding ResourcePanel.IsResourcePanelUidMissing}",
            "{Binding ResourcePanel.IsResourcePanelUidEditing}",
            "{Binding ResourcePanel.IsResourcePanelUidPresent}"
        })
        {
            Assert.Single(uidCard.Descendants(), e => e.Attribute("IsVisible")?.Value == state);
        }

        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Border.dialog-card",
            ("Background", "{DynamicResource Launcher.Color.SurfaceContainerLow}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Md}"));
    }

    [Fact]
    public void ResourcePanel_UidSource_IsSegmentedPairWithoutComboBox()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "ComboBox");
        Assert.DoesNotContain(doc.Descendants(), e => e.Attribute("MinWidth")?.Value == "{StaticResource Launcher.Component.ResourcePanel.UidSource.MinWidth}");

        var segments = doc.Descendants().Where(e => e.Name.LocalName == "RadioButton" && HasClass(e, "segment-option")).ToArray();
        Assert.Equal(2, segments.Length);
        Assert.All(segments, s => Assert.Equal("ResourcePanelUidSource", s.Attribute("GroupName")?.Value));
        Assert.Contains(segments, s => s.Attribute("IsChecked")?.Value.Contains(":ResourcePanelUidSources.Auto}", StringComparison.Ordinal) == true);
        Assert.Contains(segments, s => s.Attribute("IsChecked")?.Value.Contains(":ResourcePanelUidSources.Custom}", StringComparison.Ordinal) == true);
        Assert.All(segments, s => Assert.True(
            s.Attribute("IsChecked")?.Value.Contains("Converter={x:Static converters:SegmentOptionConverter.Instance}", StringComparison.Ordinal) == true
            && s.Attribute("IsChecked")?.Value.EndsWith(", Mode=TwoWay}", StringComparison.Ordinal) == true));

        AssertAttributes(FindSingle(doc, "SegmentedGroup"),
            ("Grid.Column", "1"),
            ("IsEnabled", "{Binding ResourcePanel.IsResourcePanelBusy, Converter={x:Static BoolConverters.Not}}"));
        AssertStyleSetters(doc, "RadioButton.segment-option:checked",
            ("Background", "{DynamicResource Launcher.Color.SecondaryContainer}"),
            ("Foreground", "{DynamicResource Launcher.Color.OnSecondaryContainer}"));
    }

    [Fact]
    public void ResourcePanel_ResourceEntries_UseSingleCardRowsWithCheckboxAndChip()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        var card = FindSingle(doc, "Border", "resource-card");
        Assert.True(HasClass(card, "dialog-card"));
        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Border.dialog-card", ("CornerRadius", "{StaticResource Launcher.Radius.Md}"));

        var template = doc.Descendants().Single(e => e.Name.LocalName == "DataTemplate" && GetLocalAttribute(e, "Key") == "ResourcePanelItemRowTemplate");
        Assert.DoesNotContain(template.Descendants(), e => e.Name.LocalName == "ToggleSwitch");
        AssertAttributes(FindSingle(template, "CheckBox"),
            ("IsChecked", "{Binding IsEnabled, Mode=TwoWay}"),
            ("IsEnabled", "{Binding IsOperable}"));
        AssertAttributes(FindSingle(template, "Border", "status-chip"),
            ("Classes.loading", "{Binding IsStatusLoading}"),
            ("Classes.ready", "{Binding IsStatusReady}"),
            ("Classes.waiting", "{Binding IsStatusWaiting}"),
            ("Classes.failed", "{Binding IsStatusFailed}"));

        Assert.Equal(3, card.Descendants().Count(e => e.Name.LocalName == "ContentControl"));
        Assert.Equal(2, card.Descendants().Count(e => e.Name.LocalName == "Border" && HasClass(e, "resource-row-divider")));
    }

    [Fact]
    public void ResourcePanel_StatusChipStyles_MapStatusClassesToSemanticColors()
    {
        var doc = LoadPresentationXaml("Views/ResourcePanelOverlay.axaml");
        AssertStyleSetters(doc, "Border.status-chip",
            ("Background", "{DynamicResource Launcher.Color.Content.Row}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Full}"));
        AssertStyleSetters(doc, "Border.status-chip.ready", ("Background", "{DynamicResource Launcher.Color.Success.Soft}"));
        AssertStyleSetters(doc, "Border.status-chip.ready materialIcons|MaterialIcon.status-chip-icon", ("Foreground", "{DynamicResource Launcher.Color.Success.OnSoft}"));
        AssertStyleSetters(doc, "Border.status-chip.failed", ("Background", "{DynamicResource Launcher.Color.Danger.Soft}"));
        AssertStyleSetters(doc, "Border.status-chip.failed TextBlock.status-chip-text", ("Foreground", "{DynamicResource Launcher.Color.Danger.OnSoft}"));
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

    [Fact]
    public void DialogSurface_ControlTheme_CarriesAnatomyPartsAndProfileTokens()
    {
        var doc = LoadPresentationXaml("Views/Styles/DialogSurface.axaml");
        var theme = GetControlTheme(doc, "Launcher.Component.DialogSurface.Theme");
        Assert.Equal("controls:DialogSurface", theme.Attribute("TargetType")?.Value);
        AssertStyleSetters(doc, "controls|DialogSurface",
            ("Theme", "{StaticResource Launcher.Component.DialogSurface.Theme}"));
        Assert.DoesNotContain(
            doc.Root!.Elements().Where(e => e.Name.LocalName == "Style"),
            style => style.Elements().Any(s => s.Name.LocalName == "Setter" && s.Attribute("Property")?.Value == "Template"));

        var themeSetters = GetControlThemeSetters(doc, "Launcher.Component.DialogSurface.Theme");
        Assert.Equal("{DynamicResource Launcher.Color.SurfaceContainerHigh}", themeSetters["Background"]);
        Assert.Equal("{StaticResource Launcher.Radius.Xl}", themeSetters["CornerRadius"]);
        Assert.Equal("{helpers:BoxShadows {StaticResource Launcher.Elevation.Shadow.Dialog}}", themeSetters["BoxShadow"]);

        var templateText = theme.ToString();
        foreach (var part in new[]
        {
            "PART_PanelHead", "PART_SurfaceBorder", "PART_BasicHead", "PART_CloseButton",
            "PART_ScrollViewer", "PART_DirectContentPresenter", "PART_ScrollContentPresenter",
            "PART_FooterBand", "PART_FooterLeadingPresenter"
        })
        {
            Assert.Contains(part, templateText, StringComparison.Ordinal);
        }

        var selectors = doc.Descendants().Where(e => e.Name.LocalName == "Style")
            .Select(e => e.Attribute("Selector")?.Value ?? string.Empty).ToArray();
        Assert.DoesNotContain(selectors, s => s.Contains("PART_PanelHead", StringComparison.Ordinal) || s.Contains("PART_BasicHead", StringComparison.Ordinal));

        var panelSetters = GetControlThemeStyleSetters(doc, "Launcher.Component.DialogSurface.Theme", "^:panel");
        Assert.Equal("{DynamicResource Launcher.Color.Dialog.Background}", panelSetters["Background"]);
        Assert.Equal("{StaticResource Launcher.Radius.Lg}", panelSetters["CornerRadius"]);

        Assert.Equal("{StaticResource Launcher.Component.Dialog.Basic.Content.Padding}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.DialogSurface.Theme", "^ /template/ ScrollViewer#PART_ScrollViewer")["Padding"]);
        Assert.Equal("{StaticResource Launcher.Component.Dialog.Panel.Body.Padding}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.DialogSurface.Theme", "^:panel /template/ ScrollViewer#PART_ScrollViewer")["Padding"]);
        Assert.Equal("{StaticResource Launcher.Component.Dialog.Basic.Actions.Padding}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.DialogSurface.Theme", "^ /template/ Border#PART_FooterBand")["Padding"]);
        var panelFooter = GetControlThemeStyleSetters(doc, "Launcher.Component.DialogSurface.Theme", "^:panel /template/ Border#PART_FooterBand");
        Assert.Equal("{DynamicResource Launcher.Color.Dialog.Footer}", panelFooter["Background"]);
        Assert.Equal("{StaticResource Launcher.Component.Dialog.Panel.Footer.Padding}", panelFooter["Padding"]);

        AssertAttributes(FindByName(doc, "PART_SurfaceBorder"), ("ClipToBounds", "{TemplateBinding ClipToBounds}"));
        AssertAttributes(FindByName(doc, "PART_FooterLeadingPresenter"), ("Margin", "{StaticResource Launcher.Component.Dialog.FooterLeading.Margin}"));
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

    [Fact]
    public void ConfirmDialog_PlacesConfirmAndDangerBeforeCancel()
    {
        var band = FindSingle(LoadPresentationXaml("Controls/ConfirmDialog.axaml"), "StackPanel", "confirm-actions");
        var names = band.Elements().Where(e => e.Name.LocalName == "Button")
            .Select(e => GetLocalAttribute(e, "Name")).ToArray();
        Assert.Equal(["PrimaryActionButton", "DangerActionButton", "SafeActionButton"], names);
    }

    [Fact]
    public void DialogActionButtons_UseTonalFillAndNoVisibleBorder()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var common = GetActionThemeSetters(styles);
        Assert.Equal("{DynamicResource Launcher.Color.SecondaryContainer}", common["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.OnSecondaryContainer}", common["Foreground"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", common["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Focus}", common["BorderThickness"]);
        Assert.Empty(GetStyleSetters(styles, "Button.confirm-dialog-action"));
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

    [Fact]
    public void DialogFamily_ProfileTokens_AreDeclaredOnceInAppResources()
    {
        var app = LoadHostXaml("App.axaml");
        AssertResourceValues(app,
            ("Launcher.Radius.Lg", "16"),
            ("Launcher.Radius.Sm", "8"),
            ("Launcher.Component.Dialog.Badge.Size", "32"),
            ("Launcher.Component.Dialog.Panel.Head.Padding", "20,0,12,0"),
            ("Launcher.Component.Dialog.Panel.Body.Padding", "24,16,24,16"),
            ("Launcher.Component.Dialog.Panel.Footer.Padding", "24,16,24,20"),
            ("Launcher.Component.Dialog.FooterLeading.Margin", "0,0,12,0"),
            ("Launcher.Component.Dialog.Basic.Head.Padding", "24,24,24,8"),
            ("Launcher.Component.Dialog.Basic.Content.Padding", "24,0,24,0"),
            ("Launcher.Component.Dialog.Basic.Actions.Padding", "24,16,24,24"));
        Assert.Equal(2, GetResourceValue(app, "Launcher.Elevation.Shadow.Dialog").Split(',').Length);
    }
}
