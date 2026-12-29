namespace Cafe.Launcher.Tests;

// Design-token and global style hygiene contracts: exact token values,
// typography rules, semantic color/icon scans, and shared button templates.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void DesignTokens_ContainExactSpacingRadiusIconAndControlHeightValues()
    {
        var doc = LoadHostXaml("App.axaml");
        AssertResourceValues(doc,
            ("Launcher.Spacing.Section", "40"),
            ("Launcher.Spacing.Xxl", "24"),
            ("Launcher.Spacing.None", "0"),
            ("Launcher.Spacing.Thickness.Sm", "8"),
            ("Launcher.Spacing.Thickness.Md", "12"),
            ("Launcher.Spacing.Thickness.Lg", "16"),
            ("Launcher.Radius.Sm", "8"),
            ("Launcher.Radius.Md", "12"),
            ("Launcher.Radius.Lg", "16"),
            ("Launcher.Icon.Sm", "16"),
            ("Launcher.Icon.Md", "18"),
            ("Launcher.Icon.Lg", "20"),
            ("Launcher.Icon.Xxl", "24"),
            ("Launcher.Control.Size.None", "0"),
            ("Launcher.Control.Height.Setting", "36"),
            ("Launcher.Control.Height.Dialog", "40"),
            ("Launcher.Control.Height.Launch", "56"));

        foreach (var thicknessKey in new[] { "Launcher.Spacing.Thickness.Sm", "Launcher.Spacing.Thickness.Md", "Launcher.Spacing.Thickness.Lg" })
            Assert.Equal("Thickness", doc.Descendants().Single(e => GetLocalAttribute(e, "Key") == thicknessKey).Name.LocalName);
    }

    [Fact]
    public void TypographyTokens_ContainExactScaleWeightAndFamilyValues()
    {
        AssertResourceValues(LoadHostXaml("App.axaml"),
            ("Launcher.Typography.FontSize.Label.Md", "12"),
            ("Launcher.Typography.FontSize.Body.Sm", "13"),
            ("Launcher.Typography.FontSize.Body.Md", "14"),
            ("Launcher.Typography.FontSize.Title.Md", "16"),
            ("Launcher.Typography.FontSize.Headline.Md", "18"),
            ("Launcher.Typography.FontSize.Display", "22"),
            ("Launcher.Typography.FontWeight.Normal", "Normal"),
            ("Launcher.Typography.FontWeight.Strong", "SemiBold"),
            ("Launcher.Typography.FontFamily.Monospace", "Consolas"));

        var typographySetters = StyleFiles
            .SelectMany(path => LoadPresentationXaml(path).Descendants())
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value is "FontSize" or "FontWeight")
            .ToArray();
        Assert.NotEmpty(typographySetters);
        Assert.All(typographySetters, s => Assert.StartsWith("{StaticResource Launcher.Typography", s.Attribute("Value")?.Value, StringComparison.Ordinal));
    }

    [Fact]
    public void FontConfiguration_UsesLanguageFontsWithoutInterDefault()
    {
        Assert.DoesNotContain(".WithInterFont()", File.ReadAllText(TestRepository.FromHostRoot("Program.cs")), StringComparison.Ordinal);
        var packages = LoadHostXaml("Cafe.Launcher.csproj").Descendants()
            .Where(e => e.Name.LocalName == "PackageReference").Select(e => e.Attribute("Include")?.Value).ToArray();
        Assert.DoesNotContain("Avalonia.Fonts.Inter", packages);
        Assert.Equal("Consolas", GetResourceValue(LoadHostXaml("App.axaml"), "Launcher.Typography.FontFamily.Monospace"));
    }

    [Fact]
    public void FontWeight_StrongIsLimitedToConfirmedEmphasisScenarios()
    {
        var docs = StyleFiles
            .Select(LoadPresentationXaml)
            .ToArray();
        var strongSelectors = docs.SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName == "Style" && e.Elements().Any(s =>
                s.Name.LocalName == "Setter"
                && s.Attribute("Property")?.Value is "FontWeight" or "TextElement.FontWeight"
                && s.Attribute("Value")?.Value == "{StaticResource Launcher.Typography.FontWeight.Strong}"))
            .Select(e => e.Attribute("Selector")?.Value)
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> expected = new(StringComparer.Ordinal)
        {
            "TextBlock.dialog-title, TextBlock.category-title, TextBlock.about-product-name, Button.about-product-name",
            "TextBlock.inline-banner-title",
            "TextBlock.titlebar-brand",
            "TextBlock.progress-title",
            "TextBlock.panel-title, TextBlock.section-title, TextBlock.group-title, TextBlock.wizard-welcome-name",
            "TextBlock.uid-value",
            "TextBlock.status-chip-text",
            "TextBlock.wizard-step-title",
            "RadioButton.segment-option",
            "^:selected",
            "Button.primary-action",
            "Button.danger-action",
            "TextBlock.toast-title",
            "Button.toast-primary-action",
            "views|UninstallDialog TextBlock.uninstall-number",
            "views|UninstallDialog TextBlock.uninstall-step.active",
            "SplitButton.launcher-control.start",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h1",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h2",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h3",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h4",
            "controls|RemoteMarkdownView Border.markdown-table-header TextBlock"
        };

        Assert.True(strongSelectors.SetEquals(expected), $"Strong font weight selectors: {string.Join(", ", strongSelectors.Order())}");
        Assert.DoesNotContain(docs.SelectMany(d => d.Descendants()), e =>
            e.Name.LocalName == "Style" && e.Attribute("Selector")?.Value == "Window"
            && e.Elements().Any(s => s.Name.LocalName == "Setter" && s.Attribute("Property")?.Value == "FontWeight"));
    }

    [Fact]
    public void SemanticComponents_UseBalancedDensityTokens()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(doc, "Border.content-row",
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Md}"),
            ("Margin", "{StaticResource Launcher.Component.ContentRow.Margin}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"));

        var dialogTheme = File.ReadAllText(TestRepository.FromPresentationRoot("Views/Styles/DialogSurface.axaml"));
        Assert.Contains("{StaticResource Launcher.Radius.Lg}", dialogTheme, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource Launcher.Color.Dialog.Background}", dialogTheme, StringComparison.Ordinal);

        AssertStyleSetters(doc, "ComboBox.setting-control",
            ("Width", null),
            ("MinWidth", "{StaticResource Launcher.Component.Settings.Control.MinWidth}"),
            ("VerticalAlignment", "Center"));
        AssertStyleSetters(doc, "ComboBox", ("MinHeight", "{StaticResource Launcher.Control.Height.Field}"));
        AssertStyleSetters(doc, "ColorPicker.setting-control",
            ("Width", "{StaticResource Launcher.Component.Settings.Control.MinWidth}"),
            ("MinWidth", "{StaticResource Launcher.Component.Settings.Control.MinWidth}"),
            ("MinHeight", "{StaticResource Launcher.Control.Height.Field}"));
        AssertStyleSetters(doc, "Button.dialog-action", ("MinHeight", "{StaticResource Launcher.Control.Height.Dialog}"));
        AssertStyleSetters(doc, "SplitButton.launcher-control.start", ("MinHeight", "{StaticResource Launcher.Control.Height.Launch}"));
    }

    [Fact]
    public void InteractiveControlStyles_UseSharedFocusAndHeightTokens()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var common = GetActionThemeSetters(doc);
        Assert.Equal("{StaticResource LauncherBorderButtonTemplate}", common["Template"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Dialog}", common["MinHeight"]);
        Assert.Equal("{StaticResource Launcher.Radius.Full}", common["CornerRadius"]);
        Assert.Equal("Center", common["HorizontalContentAlignment"]);
        Assert.Equal("Center", common["VerticalContentAlignment"]);

        foreach (var selector in new[] { "Button.primary-action", "Button.flat-action", "Button.danger-action" })
            AssertStyleSetters(doc, selector, ("Theme", "{StaticResource Launcher.Component.Button.Theme}"));
        foreach (var selector in new[] { "Button.icon-button", "Button.dialog-close", "Button.chrome" })
            AssertStyleSetters(doc, selector, ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"));
        AssertStyleSetters(doc, "Button.banner-link", ("Template", "{StaticResource LauncherBorderButtonTemplate}"));
        AssertStyleSetters(doc, "Button:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"));

        Assert.Equal("{DynamicResource Launcher.Color.SecondaryContainer.Hover}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:pointerover")["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.SecondaryContainer.Pressed}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:pressed")["Background"]);
        Assert.Equal("{StaticResource Launcher.Component.Button.Pressed.CornerRadius}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:pressed")["CornerRadius"]);
        Assert.Equal("{DynamicResource Launcher.Color.OnSecondaryContainer}",
            GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:focus-visible")["BorderBrush"]);
        var buttonDisabled = GetControlThemeStyleSetters(doc, "Launcher.Component.Button.Theme", "^:disabled");
        Assert.Equal("{DynamicResource Launcher.Color.Content.Row}", buttonDisabled["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}", buttonDisabled["Foreground"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}", buttonDisabled["Opacity"]);
    }

    [Fact]
    public void ExpanderHeaderTheme_IsSelfContainedAndSharedByExpanderSurfaces()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var header = GetControlThemeSetters(styles, "Launcher.Component.Settings.ExpanderHeader.Theme");
        Assert.Equal("{StaticResource Launcher.Component.Settings.Expander.Header.MinHeight}", header["MinHeight"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.Compact}", header["Padding"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", header["Background"]);

        var disabled = GetControlThemeStyleSetters(styles, "Launcher.Component.Settings.ExpanderHeader.Theme", "^:disabled");
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", disabled["Background"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", disabled["BorderBrush"]);
        Assert.Equal("{DynamicResource Launcher.Text.Primary}", disabled["Foreground"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}", disabled["Opacity"]);

        AssertStyleSetters(styles, "Expander.play-time-report-expander /template/ ToggleButton",
            ("Theme", "{StaticResource Launcher.Component.Settings.ExpanderHeader.Theme}"));
        AssertStyleSetters(styles, "Expander.settings-appearance-expander /template/ ToggleButton",
            ("Theme", "{StaticResource Launcher.Component.Settings.ExpanderHeader.Theme}"));

        var playTimeReport = LoadPresentationXaml("Views/Styles/PlayTimeReport.axaml");
        Assert.DoesNotContain(playTimeReport.Descendants(), element =>
            element.Name.LocalName == "Style"
            && (element.Attribute("Selector")?.Value?.Contains("settings-appearance-expander", StringComparison.Ordinal) ?? false));
    }

    [Fact]
    public void QuietActionTheme_IsSharedByWizardQuietActions()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var quiet = GetControlThemeSetters(styles, "Launcher.Component.QuietAction.Theme");

        Assert.Equal("{StaticResource LauncherBorderButtonTemplate}", quiet["Template"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", quiet["MinHeight"]);
        Assert.Equal("{StaticResource Launcher.Control.Size.None}", quiet["MinWidth"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.Horizontal.Md}", quiet["Padding"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Focus}", quiet["BorderThickness"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", quiet["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Radius.Full}", quiet["CornerRadius"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", quiet["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.Primary}", quiet["Foreground"]);

        var wizard = LoadPresentationXaml("Views/Styles/SetupWizard.axaml");
        AssertStyleSetters(wizard, "Button.wizard-skip, Button.wizard-summary-edit",
            ("Theme", "{StaticResource Launcher.Component.QuietAction.Theme}"));

        var quietHover = GetControlThemeStyleSetters(styles, "Launcher.Component.QuietAction.Theme", "^:pointerover");
        Assert.Equal("{DynamicResource Launcher.Color.Primary.Soft}", quietHover["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.Primary}", quietHover["Foreground"]);

        var quietPressed = GetControlThemeStyleSetters(styles, "Launcher.Component.QuietAction.Theme", "^:pressed");
        Assert.Equal("{DynamicResource Launcher.Color.Primary.Soft}", quietPressed["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.Primary.Pressed}", quietPressed["Foreground"]);
        Assert.Equal("{StaticResource Launcher.Component.Button.Pressed.CornerRadius}", quietPressed["CornerRadius"]);

        var focus = GetControlThemeStyleSetters(styles, "Launcher.Component.QuietAction.Theme", "^:focus-visible");
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}", focus["BorderBrush"]);

        var disabled = GetControlThemeStyleSetters(styles, "Launcher.Component.QuietAction.Theme", "^:disabled");
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", disabled["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}", disabled["Foreground"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}", disabled["Opacity"]);
    }

    [Fact]
    public void IconButtonTheme_IsSharedByIconAndCloseButtons()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var icon = GetControlThemeSetters(styles, "Launcher.Component.IconButton.Theme");

        Assert.Equal("{StaticResource LauncherBorderButtonTemplate}", icon["Template"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", icon["Width"]);
        Assert.Equal("{StaticResource Launcher.Control.Height.Setting}", icon["Height"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.None}", icon["Padding"]);
        Assert.Equal("{StaticResource Launcher.Radius.Full}", icon["CornerRadius"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Focus}", icon["BorderThickness"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", icon["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", icon["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}", icon["Foreground"]);

        var hover = GetControlThemeStyleSetters(styles, "Launcher.Component.IconButton.Theme", "^:pointerover");
        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Hover}", hover["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Primary}", hover["Foreground"]);

        var pressed = GetControlThemeStyleSetters(styles, "Launcher.Component.IconButton.Theme", "^:pressed");
        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Pressed}", pressed["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Primary}", pressed["Foreground"]);

        var focus = GetControlThemeStyleSetters(styles, "Launcher.Component.IconButton.Theme", "^:focus-visible");
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}", focus["BorderBrush"]);

        var disabled = GetControlThemeStyleSetters(styles, "Launcher.Component.IconButton.Theme", "^:disabled");
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", disabled["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}", disabled["Foreground"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}", disabled["Opacity"]);

        foreach (var selector in new[] { "Button.icon-button", "Button.dialog-close", "Button.chrome" })
            AssertStyleSetters(styles, selector, ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"));
        AssertStyleSetters(styles, "Button.chrome:disabled",
            ("Foreground", "{StaticResource Launcher.Text.OnChrome}"),
            ("Opacity", "1"));

        var toast = LoadPresentationXaml("Views/Styles/Toast.axaml");
        AssertStyleSetters(toast, "Button.toast-close",
            ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"),
            ("Opacity", "1"),
            ("VerticalAlignment", "Top"));
    }

    [Fact]
    public void ButtonVariants_CoverM3InteractiveAndDisabledStates()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var iconDisabled = GetControlThemeStyleSetters(doc, "Launcher.Component.IconButton.Theme", "^:disabled");
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", iconDisabled["Background"]);
        Assert.Equal("{DynamicResource Launcher.Text.Secondary}", iconDisabled["Foreground"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}", iconDisabled["Opacity"]);
        foreach (var selector in new[] { "Button.danger-action", "Button.danger-action:pointerover", "Button.danger-action:pressed" })
            AssertStyleSetters(doc, selector, ("Foreground", "{DynamicResource Launcher.Color.OnError}"));
        AssertStyleSetters(doc, "Button.danger-action:disabled",
            ("Background", "{DynamicResource Launcher.Color.Content.Row}"),
            ("BorderBrush", null),
            ("BorderThickness", null));
    }

    [Fact]
    public void ExistingM3Components_CoverPressedFocusAndDisabledStates()
    {
        var remote = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        AssertStyleSetters(remote, "Button.social-chip:pointerover", ("Background", "{DynamicResource Launcher.Color.SocialChip.Hover}"));
        AssertStyleSetters(remote, "Button.social-chip:pressed",
            ("Background", "{DynamicResource Launcher.Color.SocialChip.Pressed}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Primary.Pressed}"));
        AssertStyleSetters(remote, "Button.social-chip:focus-visible",
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Default}"));
        AssertStyleSetters(remote, "Button.social-chip:focus-visible /template/ Border#SocialChipFocus",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));

        var mainStyles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var filterChip = GetControlThemeSetters(mainStyles, "Launcher.Component.FilterChip.Theme");
        Assert.Equal("{StaticResource Launcher.Radius.Sm}", filterChip["CornerRadius"]);
        Assert.Equal("{DynamicResource Launcher.Color.Outline}", filterChip["BorderBrush"]);
        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Hover}",
            GetControlThemeStyleSetters(mainStyles, "Launcher.Component.FilterChip.Theme", "^:pointerover")["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Pressed}",
            GetControlThemeStyleSetters(mainStyles, "Launcher.Component.FilterChip.Theme", "^:pressed")["Background"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}",
            GetControlThemeStyleSetters(mainStyles, "Launcher.Component.FilterChip.Theme", "^:disabled")["Opacity"]);

        var diag = LoadPresentationXaml("Views/Styles/Diagnostics.axaml");
        AssertStyleSetters(diag, "Button.filter-tab", ("Theme", "{StaticResource Launcher.Component.FilterChip.Theme}"));
        AssertStyleSetters(diag, "Button.filter-tab.active:pressed", ("Background", "{DynamicResource Launcher.Color.SecondaryContainer.Pressed}"));
        AssertStyleSetters(diag, "Button.filter-tab.active:focus-visible /template/ Border#FilterChipFocus", ("BorderBrush", "{DynamicResource Launcher.Color.OnSecondaryContainer}"));
        AssertStyleSetters(mainStyles, "Grid.settings-row", ("VerticalAlignment", "Center"));
        AssertStyleSetters(mainStyles, "TextBox.field-input:error", ("BorderBrush", "{DynamicResource Launcher.Color.Error}"));
        AssertStyleSetters(mainStyles, "TextBox.field-input:disabled",
            ("Background", "{DynamicResource Launcher.Color.Content.Row}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Dialog.Section.Divider}"),
            ("Foreground", "{DynamicResource Launcher.Text.Secondary}"));
    }

    [Fact]
    public void SelectControls_UseFilledFieldTokensAcrossStates()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "ComboBox",
            ("Background", "{DynamicResource Launcher.Color.SurfaceContainerHighest}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Outline}"),
            ("BorderThickness", "{StaticResource Launcher.Component.Field.ActiveIndicator.Thickness}"),
            ("CornerRadius", "{StaticResource Launcher.Component.Field.Filled.CornerRadius}"),
            ("Padding", "{StaticResource Launcher.Spacing.Thickness.Horizontal.Md}"));
        AssertStyleSetters(styles, "ComboBox:pointerover", ("BorderBrush", "{DynamicResource Launcher.Text.Primary}"));
        AssertStyleSetters(styles, "ComboBox:pressed /template/ Border#HighlightBackground", ("BorderBrush", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(styles, "ComboBox:focus-visible /template/ Border#HighlightBackground", ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));
        AssertStyleSetters(styles, "ComboBox:disabled", ("Opacity", "{StaticResource Launcher.StateLayer.Disabled.Content}"));
        AssertStyleSetters(styles, "ComboBox.setting-control:disabled", ("BorderBrush", "{DynamicResource Launcher.Color.Dialog.Section.Divider}"));
    }

    [Fact]
    public void InteractiveRowTheme_IsSharedByContentAndAboutLinkRows()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var row = GetControlThemeSetters(styles, "Launcher.Component.InteractiveRow.Theme");

        Assert.Equal("{StaticResource Launcher.Component.InteractiveRow.Template}", row["Template"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", row["Background"]);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", row["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.None}", row["BorderThickness"]);
        Assert.Equal("Stretch", row["HorizontalAlignment"]);
        Assert.Equal("Stretch", row["HorizontalContentAlignment"]);

        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Hover}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.InteractiveRow.Theme", "^:pointerover")["Background"]);
        Assert.Equal("{DynamicResource Launcher.Color.Button.Flat.Pressed}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.InteractiveRow.Theme", "^:pressed")["Background"]);
        Assert.Equal("{StaticResource Launcher.StateLayer.Disabled.Content}",
            GetControlThemeStyleSetters(styles, "Launcher.Component.InteractiveRow.Theme", "^:disabled")["Opacity"]);

        AssertStyleSetters(styles, "Button.content-link",
            ("Theme", "{StaticResource Launcher.Component.InteractiveRow.Theme}"));
        var settings = LoadPresentationXaml("Views/Styles/Settings.axaml");
        AssertStyleSetters(settings, "Button.settings-action-row",
            ("Theme", "{StaticResource Launcher.Component.InteractiveRow.Theme}"));
    }

    [Fact]
    public void Views_UseSemanticColorsAndTokenizedMaterialIconSizes()
    {
        foreach (var path in ProjectMarkupFiles().Except(ExemptViewFiles, StringComparer.Ordinal))
        {
            var text = File.ReadAllText(TestRepository.FromPresentationRoot(path));
            var colorText = path.StartsWith("Views/Styles/", StringComparison.Ordinal) || path == "Views/MainWindow.Styles.axaml"
                ? string.Join(Environment.NewLine, text.Replace("\r", "", StringComparison.Ordinal).Split('\n').Where(l => !l.Contains("BoxShadow", StringComparison.Ordinal)))
                : text;
            Assert.DoesNotMatch(DirectColorRegex(), colorText);
            Assert.DoesNotContain("\"Transparent\"", text, StringComparison.Ordinal);

            var doc = LoadPresentationXaml(path);
            foreach (var icon in doc.Descendants().Where(e => e.Name.LocalName == "MaterialIcon"))
            {
                var width = icon.Attribute("Width")?.Value;
                var height = icon.Attribute("Height")?.Value;
                Assert.NotNull(width);
                Assert.NotNull(height);
                Assert.Contains(width, IconTokens);
                Assert.Equal(width, height);
            }

            Assert.All(
                doc.Descendants().SelectMany(e => e.Attributes())
                    .Where(a => a.Name.LocalName is "Spacing" or "ColumnSpacing" or "RowSpacing").Select(a => a.Value),
                v => Assert.True(v.StartsWith("{StaticResource Launcher.Spacing", StringComparison.Ordinal),
                    $"Spacing value must use a LauncherSpacing token: {v}"));
        }
    }

    [Fact]
    public void StyleAndControlFiles_DoNotDefineRawColorValues()
    {
        HashSet<string> colorAttrs = new(StringComparer.Ordinal) { "Background", "Foreground", "BorderBrush", "Fill", "Stroke" };
        var files = StyleFiles
            .Concat(FindXamlFiles("Controls", SearchOption.AllDirectories)).ToArray();

        foreach (var path in files)
        {
            var raw = LoadPresentationXaml(path).Descendants().SelectMany(e => e.Attributes())
                .Where(a => colorAttrs.Contains(a.Name.LocalName) || (a.Name.LocalName == "Color" && a.Parent?.Name.LocalName == "GradientStop"))
                .Select(a => a.Value).Where(v => !v.StartsWith('{')).ToArray();
            Assert.DoesNotContain(raw, v => DirectColorRegex().IsMatch(v));
        }
    }

    [Fact]
    public void Views_DoNotInlineReusableTypographyPaddingOrHeaderOffsets()
    {
        foreach (var path in ViewFiles)
        {
            var attrs = LoadPresentationXaml(path).Descendants().SelectMany(e => e.Attributes()).ToArray();
            Assert.DoesNotContain(attrs, a => a.Name.LocalName is "FontSize" or "FontWeight");
            Assert.DoesNotContain(attrs, a => a.Name.LocalName == "Padding");
            Assert.DoesNotContain(attrs, a => a.Name.LocalName == "Margin" && a.Value is "0,0,16,0" or "0,4,0,0");
        }
    }

    [Fact]
    public void StyleFiles_UseStaticTokensForVisualValues()
    {
        HashSet<string> visualProps = new(StringComparer.Ordinal)
        {
            "Padding", "Margin", "BorderThickness", "Spacing", "ColumnSpacing", "RowSpacing",
            "Width", "Height", "MinWidth", "MaxWidth", "MinHeight", "MaxHeight", "CornerRadius", "FontSize", "FontWeight"
        };

        foreach (var path in StyleFiles)
        {
            var raw = LoadPresentationXaml(path).Descendants().Where(e => e.Name.LocalName == "Setter")
                .Select(e => (Property: e.Attribute("Property")?.Value, Value: e.Attribute("Value")?.Value))
                .Where(x => x.Property is not null && visualProps.Contains(x.Property) && x.Value is not null && !x.Value.StartsWith('{'))
                .ToArray();
            Assert.Empty(raw);
        }
    }

    [Fact]
    public void Opacity_UsesOnlyStructuralValuesOrStateLayerTokens()
    {
        const string prefix = "{StaticResource Launcher.StateLayer.";
        var scanned = new List<(string Path, string Value)>();

        foreach (var path in ProjectMarkupFiles())
        {
            var doc = LoadPresentationXaml(path);
            scanned.AddRange(doc.Descendants().SelectMany(e => e.Attributes())
                .Where(a => a.Name.LocalName == "Opacity").Select(a => (path, a.Value)));
            scanned.AddRange(doc.Descendants().Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "Opacity")
                .Select(e => e.Attribute("Value")?.Value).Where(v => v is not null).Select(v => (path, v!)));
        }

        Assert.True(scanned.Count >= 40, $"Opacity scan lost its coverage: only {scanned.Count} occurrences.");
        var offenders = scanned
            .Where(x => x.Value is not "0" and not "1" && !x.Value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(x => $"{x.Path}: Opacity=\"{x.Value}\"").ToArray();
        Assert.Equal([], offenders);
    }

    [Fact]
    public void CornerRadii_UseTheDeclaredHierarchyTokens()
    {
        HashSet<string> allowed = new(StringComparer.Ordinal)
        {
            "0",
            "{StaticResource Launcher.Radius.None}",
            "{StaticResource Launcher.Radius.Xs}",
            "{StaticResource Launcher.Radius.Sm}",
            "{StaticResource Launcher.Radius.Md}",
            "{StaticResource Launcher.Radius.Lg}",
            "{StaticResource Launcher.Radius.Xl}",
            "{StaticResource Launcher.Radius.Full}",
            "{StaticResource Launcher.Component.Button.Pressed.CornerRadius}",
            "{StaticResource Launcher.Component.SplitButton.Leading.CornerRadius}",
            "{StaticResource Launcher.Component.SplitButton.Trailing.CornerRadius}",
            "{StaticResource Launcher.Component.SplitButton.Trailing.Open.CornerRadius}",
            "{StaticResource Launcher.Component.Field.Filled.CornerRadius}",
            "{StaticResource Launcher.Component.Tab.Indicator.CornerRadius}",
            "{StaticResource Launcher.Component.CheckBox.CornerRadius}",
            "{StaticResource Launcher.Component.Dialog.CornerRadius}",
            "{StaticResource Launcher.Component.Dialog.Alert.CornerRadius}",
            "{StaticResource Launcher.Component.Dialog.Badge.CornerRadius}",
            "{StaticResource Launcher.Component.Banner.Indicator.CornerRadius}",
            "{StaticResource Launcher.Component.RemoteContent.JoinedUpper.CornerRadius}",
            "{StaticResource Launcher.Component.RemoteContent.JoinedLower.CornerRadius}",
            "{TemplateBinding CornerRadius}",
            "{Binding CornerRadius, RelativeSource={RelativeSource TemplatedParent}, DataType={x:Type ComboBox}}",
            "{Binding CornerRadius, RelativeSource={RelativeSource TemplatedParent}, DataType={x:Type MenuItem}}",
            "{Binding CornerRadius, RelativeSource={RelativeSource TemplatedParent}, DataType={x:Type TextBox}}"
        };

        foreach (var path in ProjectMarkupFiles().Except(ExemptViewFiles, StringComparer.Ordinal))
        {
            var values = LoadPresentationXaml(path).Descendants().SelectMany(e => e.Attributes())
                .Where(a => a.Name.LocalName == "CornerRadius" || (a.Parent?.Attribute("Property")?.Value == "CornerRadius" && a.Name.LocalName == "Value"))
                .Select(a => a.Value);
            Assert.All(values, v => Assert.Contains(v, allowed));
        }
    }

    [Fact]
    public void ActionButtons_ReserveFocusGeometryAcrossStates()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var common = GetActionThemeSetters(styles);
        Assert.Equal("{StaticResource Launcher.Color.Transparent}", common["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Focus}", common["BorderThickness"]);
        Assert.False(GetControlThemeStyleSetters(styles, "Launcher.Component.Button.Theme", "^:disabled").ContainsKey("BorderThickness"));
        foreach (var role in new[] { "primary-action", "danger-action" })
            AssertStyleSetters(styles, $"Button.{role}:disabled", ("BorderThickness", null));
        AssertStyleSetters(styles, "Button.primary-action:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.OnPrimary}"));
        AssertStyleSetters(styles, "Button.danger-action:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.OnError}"));
    }

    [Fact]
    public void LogFilterTabs_UseM3OutlineUnselectedAndTonalSelectedStates()
    {
        var mainStyles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var filterChip = GetControlThemeSetters(mainStyles, "Launcher.Component.FilterChip.Theme");
        Assert.Equal("{DynamicResource Launcher.Color.Outline}", filterChip["BorderBrush"]);
        Assert.Equal("{StaticResource Launcher.Border.Thickness.Default}", filterChip["BorderThickness"]);
        var focus = GetControlThemeStyleSetters(mainStyles, "Launcher.Component.FilterChip.Theme", "^:focus-visible /template/ Border#FilterChipFocus");
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}", focus["BorderBrush"]);

        var styles = LoadPresentationXaml("Views/Styles/Diagnostics.axaml");
        AssertStyleSetters(styles, "Button.filter-tab", ("Theme", "{StaticResource Launcher.Component.FilterChip.Theme}"));
        AssertStyleSetters(styles, "Button.filter-tab.active",
            ("Background", "{DynamicResource Launcher.Color.SecondaryContainer}"),
            ("Foreground", "{DynamicResource Launcher.Color.OnSecondaryContainer}"));
        AssertStyleSetters(styles, "Button.filter-tab.active:focus-visible /template/ Border#FilterChipFocus",
            ("BorderBrush", "{DynamicResource Launcher.Color.OnSecondaryContainer}"));
    }

    [Fact]
    public void SocialChips_UseCrispBorderTemplateAcrossInteractiveStates()
    {
        var styles = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        AssertStyleSetters(styles, "Button.social-chip",
            ("Theme", "{StaticResource Launcher.Component.IconButton.Theme}"));
        AssertStyleSetters(styles, "Button.social-chip:disabled",
            ("Opacity", "1"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Button.Border}"));
        AssertStyleSetters(styles, "Button.social-chip:pointerover", ("Foreground", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(styles, "Button.social-chip:pressed", ("Foreground", "{DynamicResource Launcher.Color.Primary.Pressed}"));

        var mainWindow = LoadPresentationXaml("Views/MainWindow.axaml");
        var socialIcons = mainWindow.Descendants()
            .Where(e => e.Name.LocalName == "Button" && HasClass(e, "social-chip"))
            .SelectMany(b => b.Descendants())
            .Where(e => e.Name.LocalName == "MaterialIcon")
            .ToArray();
        Assert.NotEmpty(socialIcons);
        Assert.All(socialIcons, icon => Assert.Null(icon.Attribute("Foreground")));
    }

    [Fact]
    public void FocusAndErrorStates_UseOverlayIndicatorsWithoutMutatingBorderThickness()
    {
        var remote = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        var newsTabFocus = GetControlThemeStyleSetters(remote, "Launcher.RemoteContent.NewsTabItemTheme", "^:focus-visible /template/ Border#TabFocus");
        Assert.Equal("{DynamicResource Launcher.Color.FocusRing}", newsTabFocus["BorderBrush"]);
        Assert.False(newsTabFocus.ContainsKey("BorderThickness"));

        var mainStyles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(mainStyles, "HyperlinkButton.inline-link",
            ("Template", "{StaticResource Launcher.Component.About.ProductName.Template}"),
            ("BorderThickness", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(mainStyles, "HyperlinkButton.inline-link:focus-visible",
            ("BorderThickness", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(mainStyles, "HyperlinkButton.inline-link:focus-visible /template/ Border#FocusRing",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));

        AssertStyleSetters(mainStyles, "ComboBox:pressed, ComboBox:dropdownopen", ("BorderThickness", null));
        AssertStyleSetters(mainStyles, "ComboBox:error", ("BorderThickness", null));
        AssertStyleSetters(mainStyles, "ComboBox:focus-visible /template/ Border#HighlightBackground",
            ("IsVisible", "True"),
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"),
            ("BorderThickness", "{StaticResource Launcher.Component.Field.ActiveIndicator.Focused.Thickness}"));
        AssertStyleSetters(mainStyles, "ComboBox:error /template/ Border#HighlightBackground",
            ("IsVisible", "True"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Error}"),
            ("BorderThickness", "{StaticResource Launcher.Component.Field.ActiveIndicator.Focused.Thickness}"));

        var settings = LoadPresentationXaml("Views/Styles/Settings.axaml");
        AssertStyleSetters(settings, "ColorPicker.setting-control /template/ DropDownButton",
            ("Template", "{StaticResource ColorPickerTriggerTemplate}"),
            ("BorderThickness", "{StaticResource Launcher.Component.Field.ActiveIndicator.Thickness}"));
        AssertStyleSetters(settings, "ColorPicker.setting-control /template/ DropDownButton:pressed", ("BorderThickness", null));
        AssertStyleSetters(settings, "ColorPicker.setting-control /template/ DropDownButton:pressed /template/ Border#ActiveIndicator",
            ("BorderBrush", "{DynamicResource Launcher.Color.Primary}"));
        AssertStyleSetters(settings, "ColorPicker.setting-control /template/ DropDownButton:focus-visible",
            ("BorderThickness", "{StaticResource Launcher.Component.Field.ActiveIndicator.Thickness}"));
        AssertStyleSetters(settings, "ColorPicker.setting-control /template/ DropDownButton:focus-visible /template/ Border#ActiveIndicator",
            ("BorderBrush", "{DynamicResource Launcher.Color.Primary}"));

        var progressTheme = mainStyles.Descendants().Single(e =>
            e.Name.LocalName == "ControlTheme" && GetLocalAttribute(e, "Key") == "Launcher.Component.ProgressBar.Theme");
        var determinateRoot = progressTheme.Descendants().Single(e => GetLocalAttribute(e, "Name") == "DeterminateRoot");
        AssertAttributes(determinateRoot, ("HorizontalSpacing", "{StaticResource Launcher.Spacing.Xs}"));
        var indicator = progressTheme.Descendants().Single(e => GetLocalAttribute(e, "Name") == "PART_Indicator");
        Assert.Contains("ObjectConverters.NotEqual", indicator.Attribute("IsVisible")?.Value ?? string.Empty, StringComparison.Ordinal);
        var inactiveTrack = progressTheme.Descendants().Single(e => GetLocalAttribute(e, "Name") == "InactiveTrack");
        AssertAttributes(inactiveTrack, ("Margin", null), ("ClipToBounds", "True"));
    }

    [Fact]
    public void StyleFiles_AreExplicitAndParseable()
    {
        var discovered = Directory.GetFiles(TestRepository.FromPresentationRoot("Views"), "*.axaml", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".Styles.axaml", StringComparison.Ordinal)
                || p.Contains($"{Path.DirectorySeparatorChar}Styles{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(TestRepository.PresentationPath, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(StyleFiles.Order(StringComparer.Ordinal), discovered);
        Assert.All(StyleFiles, path => LoadPresentationXaml(path));
    }

    [Fact]
    public void IconOnlyButtons_ExposeAutomationNames()
    {
        foreach (var path in ViewFiles)
        {
            var iconOnlyButtons = LoadPresentationXaml(path).Descendants()
                .Where(e => e.Name.LocalName == "Button")
                .Where(e => e.Elements().ToList() is [var only] && only.Name.LocalName == "MaterialIcon");
            Assert.All(iconOnlyButtons, b => Assert.NotNull(GetLocalAttribute(b, "AutomationProperties.Name")));
        }
    }

    [Fact]
    public void DynamicAccent_DoesNotReplaceThemeSpecificInformationTextBrush()
    {
        Assert.DoesNotContain(
            "SetBrush(application, \"Launcher.Text.Info\"",
            File.ReadAllText(TestRepository.FromPresentationRoot("Features/Settings/SettingsViewModel.cs")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void BoxShadowSetters_ConsumeElevationTokensInsteadOfLiterals()
    {
        var literals = StyleFiles.Select(LoadPresentationXaml).SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "BoxShadow")
            .Select(e => e.Attribute("Value")?.Value ?? string.Empty)
            .Where(v => v.Contains('#')).ToList();
        Assert.Empty(literals);
    }
}
