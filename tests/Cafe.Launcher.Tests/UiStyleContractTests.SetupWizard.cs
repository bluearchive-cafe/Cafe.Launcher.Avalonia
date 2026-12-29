namespace Cafe.Launcher.Tests;

// Setup wizard contracts: overlay inclusion, step swap choreography, review
// rows, game-path status styling, and wizard action/option row tokens.
public sealed partial class UiStyleContractTests
{
    private static XElement FindNamedElement(XDocument document, string name)
    {
        var xNamespace = document.Root?.GetNamespaceOfPrefix("x")
            ?? throw new InvalidOperationException("The x XML namespace is missing.");
        return document.Descendants().Single(e => e.Attribute(xNamespace + "Name")?.Value == name);
    }

    [Fact]
    public void SetupWizardOverlay_IsDedicatedViewAtWizardLayer()
    {
        var dialogsOverlay = LoadPresentationXaml("Views/MainWindowDialogsOverlay.axaml");
        var wizard = dialogsOverlay.Descendants().Single(e => e.Name.LocalName == "SetupWizardOverlay");
        AssertAttributes(wizard, ("ZIndex", "{x:Static constants:LauncherConstants.ZIndexSetupWizard}"));
        Assert.DoesNotContain("Dialogs.SetupWizard.NextCommand", dialogsOverlay.ToString(), StringComparison.Ordinal);

        var overlay = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        Assert.Contains(overlay.Descendants(), e => HasClass(e, "setup-wizard-overlay"));
    }

    [Fact]
    public void SetupWizardOverlay_UsesFullBleedHeaderStageAndFooter()
    {
        var document = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        var xNamespace = document.Root!.GetNamespaceOfPrefix("x")!;

        Assert.DoesNotContain(document.Descendants(), e => HasClass(e, "settings-navigation-pane"));

        var skipButton = document.Descendants().Single(e =>
            e.Name.LocalName == "Button" && e.Attribute("Command")?.Value == "{Binding Dialogs.ShowSetupWizardExitConfirmCommand}");
        Assert.True(HasClass(skipButton, "wizard-skip"));
        Assert.DoesNotContain("flat-action", skipButton.Attribute("Classes")?.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("wizard-skip-label", Assert.Single(skipButton.Descendants(), e => e.Name.LocalName == "IconLabel").Attribute("LabelClass")?.Value);

        var headerBorder = skipButton.Ancestors().Single(e => e.Name.LocalName == "Border" && HasClass(e, "wizard-header"));
        var heading = skipButton.Parent!.Elements().First(e => e.Name.LocalName == "StackPanel");
        var title = heading.Elements().Single(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.I18n[setupWizardStepTitle]}");
        Assert.True(HasClass(title, "dialog-title"));

        var progressText = Assert.Single(heading.Elements(), e => e.Name.LocalName == "TextBlock" && e.Attribute(xNamespace + "Name")?.Value == "StepProgressText");
        Assert.True(HasClass(progressText, "caption"));
        Assert.Null(progressText.Attribute("Text"));

        var track = Assert.Single(headerBorder.Descendants(), e => e.Name.LocalName == "Grid" && e.Attribute("ColumnDefinitions")?.Value == "*,*,*,*,*,*,*");
        AssertAttributes(track, ("IsVisible", "{Binding !Dialogs.SetupWizard.IsConsentUpdateMode}"));
        Assert.Equal(
            ["ProgressSegment0", "ProgressSegment1", "ProgressSegment2", "ProgressSegment3", "ProgressSegment4", "ProgressSegment5", "ProgressSegment6"],
            track.Elements().Select(e => e.Attribute(xNamespace + "Name")?.Value));
        Assert.All(track.Elements(), segment => Assert.True(HasClass(segment, "wizard-progress-segment")));

        var contentBlock = headerBorder.Parent!;
        Assert.Equal("Grid", contentBlock.Name.LocalName);
        AssertAttributes(contentBlock, ("RowDefinitions", "Auto,Auto,*,Auto,Auto"));

        var dividers = contentBlock.Elements().Where(e => e.Name.LocalName == "Border" && HasClass(e, "wizard-divider")).ToList();
        Assert.Equal(["1", "3"], dividers.Select(d => d.Attribute("Grid.Row")?.Value));

        var scroll = Assert.Single(contentBlock.Elements(), e => e.Name.LocalName == "ScrollViewer" && e.Attribute(xNamespace + "Name")?.Value == "StepScroll");
        AssertAttributes(scroll, ("Grid.Row", "2"));

        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "DialogSurface.Footer");
        var footer = Assert.Single(contentBlock.Elements(), e => e.Name.LocalName == "Border" && HasClass(e, "wizard-footer"));
        AssertAttributes(footer, ("Grid.Row", "4"));

        var actions = Assert.Single(footer.Elements(), e => e.Name.LocalName == "Grid");
        AssertAttributes(actions, ("ColumnDefinitions", "Auto,*,Auto"));
        var actionButtons = actions.Elements().Where(e => e.Name.LocalName == "Button").ToList();
        Assert.All(actionButtons, b => Assert.True(HasClass(b, "wizard-action")));
        Assert.Contains(actionButtons, b => !HasClass(b, "primary-action") && b.Attribute("Command")?.Value == "{Binding Dialogs.SetupWizard.PreviousCommand}");
        Assert.Contains(actionButtons, b => HasClass(b, "primary-action") && b.Attribute("Command")?.Value == "{Binding Dialogs.SetupWizard.NextCommand}");
        Assert.Contains(actionButtons, b => HasClass(b, "primary-action") && b.Attribute("Command")?.Value == "{Binding Dialogs.SetupWizard.CompleteCommand}");
    }

    [Fact]
    public void SetupWizard_UsesUnifiedTwoColumnStageAndSequentialFadeSwap()
    {
        var document = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        var xNamespace = document.Root!.GetNamespaceOfPrefix("x")!;
        var controls = document.Root.GetNamespaceOfPrefix("controls")!;

        var dialog = document.Descendants().Single(e => e.Name.LocalName == "DialogSurface");
        AssertAttributes(dialog,
            ("Width", null), ("Height", null), ("Title", null),
            ("MaxWidth", "{StaticResource Launcher.Layout.SetupWizard.Width}"),
            ("MaxHeight", "{StaticResource Launcher.Layout.SetupWizard.Height}"),
            ("HorizontalAlignment", "Stretch"),
            ("VerticalAlignment", "Stretch"));
        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "ListBox");

        var container = FindNamedElement(document, "StepScroll").Elements().Single(e => e.Name.LocalName == "Grid");
        AssertAttributes(container, ("RowDefinitions", null), ("ColumnDefinitions", null), ("MinHeight", "{Binding $parent[ScrollViewer].Viewport.Height}"));

        var steps = container.Elements().Where(e => e.Name.LocalName == "WizardStepLayout").ToList();
        Assert.Equal(
            ["WizardStep0", "WizardStep1", "WizardStep2", "WizardStep3", "WizardStep4", "WizardStep5", "WizardStep6"],
            steps.Select(s => s.Attribute(xNamespace + "Name")?.Value));
        Assert.Equal(
            ["HandWave", "Translate", "ScriptText", "FolderSearch", "CloudDownload", "SwapHorizontal", "ClipboardCheck"],
            steps.Select(s => s.Attribute("IconKind")?.Value));
        Assert.Equal(
            [
                "{Binding Shell.I18n[setupWizardWelcomeTitle]}",
                "{Binding Shell.I18n[setupWizardLanguage]}",
                "{Binding Shell.I18n[agreementTitle]}",
                "{Binding Shell.I18n[setupWizardGamePath]}",
                "{Binding Shell.I18n[setupWizardDownloadSource]}",
                "{Binding Shell.I18n[setupWizardProxy]}",
                "{Binding Shell.I18n[setupWizardReview]}"
            ],
            steps.Select(s => s.Attribute("Title")?.Value));

        Assert.All(steps, step =>
        {
            AssertAttributes(step,
                ("Classes.motion-enter", null),
                ("Classes.motion-enabled", null),
                ("Classes.motion-forward", null),
                ("Classes.motion-backward", null));
            Assert.Null(step.Attribute(controls + "MotionVisibility.IsOpen"));
            Assert.Null(step.Attribute(controls + "MotionVisibility.IsMotionEnabled"));
            Assert.NotEmpty(step.Elements());
        });

        Assert.DoesNotContain(document.Descendants(), e =>
            e.Name.LocalName == "TextBlock" && (e.Attribute("Text")?.Value.Contains("SetupWizard.StepTitle") ?? false));
    }

    [Fact]
    public void SetupWizardWelcome_PreviewsTheFiveConfigurationSteps()
    {
        var overlay = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        var welcomeStep = FindNamedElement(overlay, "WizardStep0");

        AssertAttributes(welcomeStep,
            ("IconKind", "HandWave"),
            ("Hint", "{Binding Shell.I18n[setupWizardWelcomeText]}"));

        Assert.Single(welcomeStep.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "caption") && e.Attribute("Text")?.Value == "{Binding Shell.I18n[setupWizardWelcomePlan]}");

        var rows = welcomeStep.Descendants().Where(e => HasClass(e, "wizard-welcome-row")).ToList();
        Assert.Equal(5, rows.Count);
        Assert.Equal(
            ["Translate", "ScriptText", "FolderSearch", "CloudDownload", "SwapHorizontal"],
            rows.Select(r => Assert.Single(r.Descendants(), e => e.Name.LocalName == "MaterialIcon" && e.Ancestors().Any(a => HasClass(a, "wizard-welcome-icon"))).Attribute("Kind")?.Value));
        Assert.Equal(
            ["{Binding Shell.I18n[setupWizardLanguage]}", "{Binding Shell.I18n[agreementTitle]}", "{Binding Shell.I18n[setupWizardGamePath]}", "{Binding Shell.I18n[setupWizardDownloadSource]}", "{Binding Shell.I18n[setupWizardProxy]}"],
            rows.Select(r => Assert.Single(r.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "wizard-welcome-name")).Attribute("Text")?.Value));
        Assert.Equal(
            ["{Binding Shell.I18n[setupWizardLanguageHint]}", "{Binding Shell.I18n[setupWizardWelcomeAgreementDescription]}", "{Binding Shell.I18n[setupWizardWelcomeGamePathDescription]}", "{Binding Shell.I18n[setupWizardWelcomeDownloadSourceDescription]}", "{Binding Shell.I18n[setupWizardWelcomeProxyDescription]}"],
            rows.Select(r => Assert.Single(r.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "wizard-welcome-desc")).Attribute("Text")?.Value));
        Assert.Equal(4, welcomeStep.Descendants().Count(e => e.Name.LocalName == "Border" && HasClass(e, "wizard-divider")));
    }

    [Fact]
    public void SetupWizardAgreement_UsesDocumentPanelWithConsentFooter()
    {
        var document = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        var xNamespace = document.Root!.GetNamespaceOfPrefix("x")!;
        var agreementStep = FindNamedElement(document, "WizardStep2");
        AssertAttributes(agreementStep,
            ("RowDefinitions", null),
            ("Height", "{Binding $parent[ScrollViewer].Viewport.Height}"),
            ("IsFlushPanel", "True"));

        var context = Assert.Single(agreementStep.Elements(), e => e.Name.LocalName == "WizardStepLayout.ContextExtra");
        Assert.Single(context.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "wizard-agreement-version")
            && e.Descendants().Any(c => c.Attribute("Text")?.Value == "{Binding Dialogs.SetupWizard.AgreementVersionText}"));
        Assert.Contains(context.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.I18n[agreementLanguageNote]}");
        var languageNoteIcon = Assert.Single(context.Descendants(), e => e.Name.LocalName == "MaterialIcon" && e.Attribute("Kind")?.Value == "InformationOutline");
        AssertAttributes(languageNoteIcon, ("VerticalAlignment", "Top"), ("Margin", null));

        var documentPanel = Assert.Single(agreementStep.Elements(), e => e.Name.LocalName == "Grid");
        AssertAttributes(documentPanel, ("RowDefinitions", "*,Auto"));

        var reader = Assert.Single(documentPanel.Descendants(), e => e.Name.LocalName == "ScrollViewer" && e.Attribute(xNamespace + "Name")?.Value == "AgreementScrollViewer");
        Assert.Null(reader.Attribute("MaxHeight"));
        Assert.Single(reader.Descendants(), e => e.Name.LocalName == "RemoteMarkdownView"
            && e.Attribute("Markdown")?.Value == "{Binding Dialogs.SetupWizard.AgreementMarkdown}"
            && e.Attribute("FontFamily")?.Value == "{StaticResource Launcher.Typography.FontFamily.Document}");

        var consentFooter = Assert.Single(documentPanel.Descendants(), e => e.Name.LocalName == "Border" && HasClass(e, "wizard-agreement-footer"));
        AssertAttributes(consentFooter, ("Grid.Row", "1"));
        var checkbox = Assert.Single(consentFooter.Descendants(), e => e.Name.LocalName == "CheckBox");
        AssertAttributes(checkbox,
            ("Margin", "{StaticResource Launcher.Component.Wizard.Agreement.Consent.Padding}"),
            ("IsChecked", "{Binding Dialogs.SetupWizard.IsAgreementAccepted, Mode=TwoWay}"),
            ("IsEnabled", "{Binding Dialogs.SetupWizard.HasReadAgreement}"),
            ("AutomationProperties.Name", "{Binding Shell.I18n[agreementCheckbox]}"),
            ("AutomationProperties.HelpText", "{Binding Shell.I18n[agreementScrollHint]}"));
        Assert.Single(checkbox.Elements(), e => e.Name.LocalName == "TextBlock"
            && e.Attribute("Text")?.Value == "{Binding Shell.I18n[agreementCheckbox]}"
            && e.Attribute("TextWrapping")?.Value == "Wrap");
        Assert.DoesNotContain(document.Descendants(), e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Shell.I18n[agreementScrollHint]}");
    }

    [Fact]
    public void SetupWizard_ReviewFieldPanelsAndChoiceSteps_MatchContract()
    {
        var overlay = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");

        // Step 1 (Language) & Step 3 (Path) field labels & hints.
        var languageStep = FindNamedElement(overlay, "WizardStep1");
        var languageSelect = Assert.Single(languageStep.Descendants(), e => e.Name.LocalName == "ComboBox");
        AssertAttributes(languageSelect, ("HorizontalAlignment", "Stretch"), ("AutomationProperties.Name", "{Binding Shell.I18n[setupWizardLanguageField]}"));
        Assert.Contains(languageStep.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "caption") && e.Attribute("Text")?.Value == "{Binding Shell.I18n[setupWizardLanguageField]}");
        Assert.Equal("{Binding Shell.I18n[setupWizardLanguageHint]}", languageStep.Attribute("Hint")?.Value);

        var pathStep = FindNamedElement(overlay, "WizardStep3");
        Assert.Contains(pathStep.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "caption") && e.Attribute("Text")?.Value == "{Binding Shell.I18n[setupWizardGamePathLocation]}");
        Assert.Contains(pathStep.Descendants(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "wizard-step-hint") && e.Attribute("Text")?.Value == "{Binding Shell.I18n[setupWizardGamePathRecheckHint]}");

        // Step 4 & Step 5 grouped radio buttons.
        var downloadSourceStep = FindNamedElement(overlay, "WizardStep4");
        var proxyStep = FindNamedElement(overlay, "WizardStep5");
        var downloadRadios = downloadSourceStep.Descendants().Where(e => e.Name.LocalName == "RadioButton").ToList();
        var proxyRadios = proxyStep.Descendants().Where(e => e.Name.LocalName == "RadioButton").ToList();
        Assert.Equal(2, downloadRadios.Count);
        Assert.All(downloadRadios, b => Assert.Equal("SetupWizardDownloadSource", b.Attribute("GroupName")?.Value));
        Assert.Equal(3, proxyRadios.Count);
        Assert.All(proxyRadios, b => Assert.Equal("SetupWizardProxy", b.Attribute("GroupName")?.Value));

        var allRadios = downloadRadios.Concat(proxyRadios).ToList();
        Assert.Equal(
            [
                "{Binding Dialogs.SetupWizard.IsPatchUrlGroupCafe, Mode=TwoWay}",
                "{Binding Dialogs.SetupWizard.IsPatchUrlGroupOfficial, Mode=TwoWay}",
                "{Binding Dialogs.SetupWizard.IsProxyAuto, Mode=TwoWay}",
                "{Binding Dialogs.SetupWizard.IsProxyDirect, Mode=TwoWay}",
                "{Binding Dialogs.SetupWizard.IsProxySystem, Mode=TwoWay}"
            ],
            allRadios.Select(b => b.Attribute("IsChecked")?.Value));
        Assert.Equal(
            [
                "{Binding Shell.I18n[downloadSourceCafe]}",
                "{Binding Shell.I18n[downloadSourceOfficial]}",
                "{Binding Shell.I18n[proxyAuto]}",
                "{Binding Shell.I18n[proxyDirect]}",
                "{Binding Shell.I18n[proxySystem]}"
            ],
            allRadios.Select(b => b.Attribute("AutomationProperties.Name")?.Value));
        Assert.All(allRadios, b => Assert.Contains("wizard-option", b.Attribute("Classes")?.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(downloadSourceStep.Descendants().Concat(proxyStep.Descendants()),
            e => e.Attribute("Classes.active") is not null || e.Attribute("Command") is not null);

        // Step 6 (Review) success badge and icon summary rows.
        var reviewStep = FindNamedElement(overlay, "WizardStep6");
        AssertAttributes(reviewStep, ("IconKind", "ClipboardCheck"), ("IsSuccessBadge", "True"));

        var itemsControl = Assert.Single(reviewStep.Descendants(), e =>
            e.Name.LocalName == "ItemsControl" && e.Attribute("ItemsSource")?.Value == "{Binding Dialogs.SetupWizard.SummaryItems}");
        var rowHost = Assert.Single(Assert.Single(itemsControl.Descendants(), e => e.Name.LocalName == "DataTemplate").Elements(), e => e.Name.LocalName == "StackPanel");
        AssertAttributes(Assert.Single(rowHost.Elements(), e => e.Name.LocalName == "Border" && HasClass(e, "wizard-divider")), ("IsVisible", "{Binding HasDivider}"));

        var row = Assert.Single(rowHost.Elements(), e => e.Name.LocalName == "Grid" && HasClass(e, "wizard-summary-row"));
        var chip = Assert.Single(row.Elements(), e => e.Name.LocalName == "Border" && HasClass(e, "wizard-summary-icon"));
        AssertAttributes(Assert.Single(chip.Descendants(), e => e.Name.LocalName == "MaterialIcon"), ("Kind", "{Binding Icon}"));

        var text = Assert.Single(row.Elements(), e => e.Name.LocalName == "StackPanel");
        AssertAttributes(Assert.Single(text.Elements(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "caption")), ("Text", "{Binding Label}"));
        AssertAttributes(Assert.Single(text.Elements(), e => e.Name.LocalName == "TextBlock" && HasClass(e, "value")), ("Text", "{Binding Value}"), ("TextTrimming", "CharacterEllipsis"));

        var edit = Assert.Single(row.Elements(), e => e.Name.LocalName == "Button" && HasClass(e, "wizard-summary-edit"));
        AssertAttributes(edit, ("Command", "{Binding EditCommand}"), ("CommandParameter", "{Binding EditStep}"), ("AutomationProperties.Name", "{Binding EditLabel}"));
        var editContent = Assert.Single(edit.Elements(), e => e.Name.LocalName == "IconLabel");
        AssertAttributes(editContent, ("IconKind", "Pencil"), ("Text", "{Binding EditLabel}"), ("LabelClass", "wizard-summary-edit-label"));
    }

    [Fact]
    public void SetupWizardGamePath_ShowsStatusWithSemanticStateStyles()
    {
        var overlay = LoadPresentationXaml("Views/SetupWizardOverlay.axaml");
        var gamePathPanel = overlay.Descendants()
            .Single(e => e.Name.LocalName == "TextBox" && e.Attribute("Text")?.Value == "{Binding Dialogs.SetupWizard.GamePath, Mode=TwoWay}")
            .Ancestors().Single(e => e.Name.LocalName == "WizardStepLayout");

        var statusRow = Assert.Single(gamePathPanel.Descendants(), e => e.Name.LocalName == "Grid" && HasClass(e, "wizard-status-row"));
        AssertAttributes(statusRow,
            ("ColumnDefinitions", "Auto,*"),
            ("IsVisible", "{Binding Dialogs.SetupWizard.IsGamePathEmpty, Converter={x:Static BoolConverters.Not}}"));

        var status = statusRow.Elements().Single(e => e.Name.LocalName == "TextBlock" && e.Attribute("Text")?.Value == "{Binding Dialogs.SetupWizard.GamePathStatusText}");
        Assert.True(HasClass(status, "caption"));
        Assert.True(HasClass(status, "wizard-game-path-status"));
        AssertAttributes(status,
            ("Grid.Column", "1"),
            ("AutomationProperties.Name", "{Binding Dialogs.SetupWizard.GamePathStatusText}"),
            ("Classes.checking", "{Binding Dialogs.SetupWizard.IsGamePathChecking}"),
            ("Classes.ready", "{Binding Dialogs.SetupWizard.IsGamePathReady}"),
            ("Classes.corrupted", "{Binding Dialogs.SetupWizard.IsGamePathCorruptedInstallation}"),
            ("Classes.inaccessible", "{Binding Dialogs.SetupWizard.IsGamePathInaccessible}"),
            ("Classes.notwritable", "{Binding Dialogs.SetupWizard.IsGamePathNotWritable}"),
            ("TextWrapping", "Wrap"));

        var icons = statusRow.Elements().Where(e => e.Name.LocalName == "MaterialIcon").ToArray();
        var expectedIcons = new (string Kind, string IsVisible, string Foreground)[]
        {
            ("Sync", "{Binding Dialogs.SetupWizard.IsGamePathChecking}", "{DynamicResource Launcher.Color.Primary}"),
            ("CheckCircle", "{Binding Dialogs.SetupWizard.IsGamePathReady}", "{DynamicResource Launcher.Color.Success}"),
            ("AlertCircle", "{Binding Dialogs.SetupWizard.IsGamePathCorruptedInstallation}", "{StaticResource Launcher.Color.Danger}"),
            ("AlertCircle", "{Binding Dialogs.SetupWizard.IsGamePathInaccessible}", "{StaticResource Launcher.Color.Danger}"),
            ("Lock", "{Binding Dialogs.SetupWizard.IsGamePathNotWritable}", "{StaticResource Launcher.Color.Danger}")
        };
        Assert.Equal(expectedIcons.Length, icons.Length);
        for (var i = 0; i < expectedIcons.Length; i++)
        {
            AssertAttributes(icons[i], ("Kind", expectedIcons[i].Kind), ("IsVisible", expectedIcons[i].IsVisible), ("Foreground", expectedIcons[i].Foreground));
        }
    }

    [Fact]
    public void SetupWizardStyles_SatisfyAllTokenStateAndTemplateContracts()
    {
        var styles = LoadPresentationXaml("Views/Styles/SetupWizard.axaml");

        AssertStyleSetters(styles, "Border.wizard-header", ("Padding", "{StaticResource Launcher.Component.Wizard.Header.Padding}"));
        AssertStyleSetters(styles, "Border.wizard-footer", ("Height", "{StaticResource Launcher.Component.Wizard.Footer.Height}"), ("Padding", "{StaticResource Launcher.Component.Wizard.Footer.Padding}"));
        AssertStyleSetters(styles, "Border.wizard-progress-segment", ("Height", "{StaticResource Launcher.Component.Wizard.Progress.Height}"), ("Background", "{DynamicResource Launcher.Color.Dialog.Section.Divider}"));
        AssertStyleSetters(styles, "Border.wizard-progress-segment.reached", ("Background", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(styles, "Grid.wizard-welcome-row", ("MinHeight", "{StaticResource Launcher.Component.Wizard.Welcome.Row.MinHeight}"));
        AssertStyleSetters(styles, "Border.wizard-welcome-icon",
            ("Width", "{StaticResource Launcher.Control.Height.Setting}"),
            ("Height", "{StaticResource Launcher.Control.Height.Setting}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Background", "{DynamicResource Launcher.Color.Content.Row}"));
        AssertStyleSetters(styles, "TextBlock.wizard-welcome-desc", ("FontSize", "{StaticResource Launcher.Typography.FontSize.Body.Sm}"));
        AssertStyleSetters(styles, "StackPanel.wizard-context", ("Width", "{StaticResource Launcher.Component.Wizard.Context.Width}"), ("VerticalAlignment", "Center"));
        AssertStyleSetters(styles, "Border.wizard-context-icon",
            ("Width", "{StaticResource Launcher.Component.Wizard.Context.Icon.Size}"),
            ("Height", "{StaticResource Launcher.Component.Wizard.Context.Icon.Size}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Full}"),
            ("Background", "{DynamicResource Launcher.Color.Primary.Soft}"),
            ("HorizontalAlignment", "Left"));
        AssertStyleSetters(styles, "Border.wizard-context-icon.success", ("Background", "{DynamicResource Launcher.Color.Success.Soft}"));
        AssertStyleSetters(styles, "Border.wizard-panel",
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Xl}"),
            ("Background", "{DynamicResource Launcher.Color.SurfaceContainerLow}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Md}"),
            ("ClipToBounds", "True"));
        AssertStyleSetters(styles, "Border.wizard-agreement-panel", ("Padding", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "Border.wizard-agreement-footer", ("Background", "{StaticResource Launcher.Color.Transparent}"));
        AssertStyleSetters(styles, "Border.wizard-agreement-version", ("Padding", "{StaticResource Launcher.Spacing.Thickness.Pill}"));
        AssertStyleSetters(styles, "Button.wizard-skip, Button.wizard-summary-edit",
            ("Theme", "{StaticResource Launcher.Component.QuietAction.Theme}"));
        AssertStyleSetters(styles, "TextBlock.wizard-skip-label, TextBlock.wizard-summary-edit-label", ("FontSize", "{StaticResource Launcher.Typography.FontSize.Body.Sm}"));
        AssertStyleSetters(styles, "Grid.wizard-summary-row", ("MinHeight", "{StaticResource Launcher.Component.Wizard.Summary.Row.MinHeight}"));
        AssertStyleSetters(styles, "Border.wizard-summary-icon",
            ("Width", "{StaticResource Launcher.Component.Wizard.Summary.IconChip.Size}"),
            ("Height", "{StaticResource Launcher.Component.Wizard.Summary.IconChip.Size}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Background", "{DynamicResource Launcher.Color.Field.Background}"));
        AssertStyleSetters(styles, "TextBlock.wizard-game-path-status.checking", ("Foreground", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(styles, "TextBlock.wizard-game-path-status.ready", ("Foreground", "{DynamicResource Launcher.Color.Success}"));
        AssertStyleSetters(styles, "TextBlock.wizard-game-path-status.corrupted", ("Foreground", "{DynamicResource Launcher.Color.Danger.OnSoft}"));
        AssertStyleSetters(styles, "TextBlock.wizard-game-path-status.inaccessible", ("Foreground", "{DynamicResource Launcher.Color.Danger.OnSoft}"));
        AssertStyleSetters(styles, "TextBlock.wizard-game-path-status.notwritable", ("Foreground", "{DynamicResource Launcher.Color.Danger.OnSoft}"));
        AssertStyleSetters(styles, "Button.wizard-action",
            ("Theme", "{StaticResource Launcher.Component.Button.Theme}"),
            ("MinWidth", "{StaticResource Launcher.Component.Wizard.Action.MinWidth}"),
            ("Background", null),
            ("CornerRadius", null));
        AssertStyleSetters(styles, "RadioButton.wizard-option",
            ("HorizontalAlignment", "Stretch"),
            ("MinHeight", "{StaticResource Launcher.Component.Wizard.Option.MinHeight}"),
            ("Padding", "{StaticResource Launcher.Component.Wizard.Option.Padding}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Md}"),
            ("HorizontalContentAlignment", "Stretch"),
            ("VerticalContentAlignment", "Center"),
            ("Template", "{StaticResource WizardOptionTemplate}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:pointerover", ("Background", "{DynamicResource Launcher.Color.Content.Row.Hover}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:pressed", ("Background", "{DynamicResource Launcher.Color.Button.Secondary.Pressed}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:checked",
            ("Background", "{DynamicResource Launcher.Color.SecondaryContainer}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Primary.Border}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Default}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:checked:pressed", ("Background", "{DynamicResource Launcher.Color.SecondaryContainer.Pressed}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:focus-visible /template/ Border#WizardOptionFocus",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));
        Assert.DoesNotContain(styles.Descendants().Where(e => e.Name.LocalName == "Style"),
            s => s.Attribute("Selector")?.Value == "RadioButton.wizard-option:focus-visible");
        AssertStyleSetters(styles, "RadioButton.wizard-option:disabled", ("Opacity", "{StaticResource Launcher.StateLayer.Disabled.Content}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:checked /template/ Border#WizardRadioRing", ("BorderBrush", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(styles, "RadioButton.wizard-option:checked /template/ Border#WizardRadioDot", ("IsVisible", "True"));

        var allStyleSelectors = styles.Descendants().Where(e => e.Name.LocalName == "Style").Select(s => s.Attribute("Selector")?.Value ?? "").ToArray();
        Assert.DoesNotContain(allStyleSelectors, s => s is "Border.wizard-agreement-document" or "Border.wizard-agreement-consent");
        Assert.DoesNotContain(allStyleSelectors, s => s.Contains("wizard-complete") || s.Contains("wizard-hero-badge") || s.Contains("wizard-choice"));

        var xNamespace = styles.Root!.GetNamespaceOfPrefix("x")!;
        var optionTemplate = styles.Descendants().Single(e =>
            e.Name.LocalName == "ControlTemplate" && e.Attribute(xNamespace + "Key")?.Value == "WizardOptionTemplate");
        AssertAttributes(optionTemplate, ("TargetType", "RadioButton"));
        var ring = Assert.Single(optionTemplate.Descendants(), e => e.Name.LocalName == "Border" && e.Attribute(xNamespace + "Name")?.Value == "WizardRadioRing");
        AssertAttributes(ring, ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"), ("BorderBrush", "{DynamicResource Launcher.Color.Field.Border}"));
        AssertAttributes(ring.Parent!, ("Width", "{StaticResource Launcher.Component.Wizard.Option.Radio.Size}"), ("Height", "{StaticResource Launcher.Component.Wizard.Option.Radio.Size}"));
        var dot = Assert.Single(optionTemplate.Descendants(), e => e.Name.LocalName == "Border" && e.Attribute(xNamespace + "Name")?.Value == "WizardRadioDot");
        AssertAttributes(dot, ("Width", "{StaticResource Launcher.Component.Wizard.Option.Radio.Dot.Size}"), ("Height", "{StaticResource Launcher.Component.Wizard.Option.Radio.Dot.Size}"), ("IsVisible", "False"));
        var focus = Assert.Single(optionTemplate.Descendants(), e => e.Name.LocalName == "Border" && e.Attribute(xNamespace + "Name")?.Value == "WizardOptionFocus");
        AssertAttributes(focus, ("IsHitTestVisible", "False"), ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"), ("BorderBrush", "{StaticResource Launcher.Color.Transparent}"));
    }
}
