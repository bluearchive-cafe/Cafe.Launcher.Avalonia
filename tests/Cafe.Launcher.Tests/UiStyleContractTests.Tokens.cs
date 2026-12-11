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
            ("Launcher.Spacing.None", "0"),
            ("Launcher.Component.PathField.Padding", "16,0,4,0"),
            ("Launcher.Spacing.Thickness.Sm", "8"),
            ("Launcher.Spacing.Thickness.Md", "12"),
            ("Launcher.Spacing.Thickness.Lg", "16"),
            ("Launcher.Radius.Sm", "8"),
            ("Launcher.Radius.Md", "12"),
            ("Launcher.Radius.Lg", "16"),
            ("Launcher.Icon.Sm", "16"),
            ("Launcher.Icon.Md", "18"),
            ("Launcher.Icon.Lg", "20"),
            ("Launcher.Icon.Xl", "22"),
            ("Launcher.Icon.Xxl", "24"),
            ("Launcher.Control.Size.None", "0"),
            ("Launcher.Control.Height.Setting", "36"),
            ("Launcher.Control.Height.Dialog", "40"),
            ("Launcher.Control.Height.Bottom", "48"),
            ("Launcher.Control.Height.Launch", "58"));

        foreach (var thicknessKey in new[] { "Launcher.Component.PathField.Padding", "Launcher.Spacing.Thickness.Sm", "Launcher.Spacing.Thickness.Md", "Launcher.Spacing.Thickness.Lg" })
            Assert.Equal("Thickness", doc.Descendants().Single(e => GetLocalAttribute(e, "Key") == thicknessKey).Name.LocalName);
    }

    [Fact]
    public void TypographyTokens_ContainExactScaleWeightAndFamilyValues()
    {
        AssertResourceValues(LoadHostXaml("App.axaml"),
            ("Launcher.Typography.FontSize.Label.Sm", "12"),
            ("Launcher.Typography.FontSize.Label.Md", "12"),
            ("Launcher.Typography.FontSize.Body.Sm", "13"),
            ("Launcher.Typography.FontSize.Body.Md", "14"),
            ("Launcher.Typography.FontSize.Body.Lg", "15"),
            ("Launcher.Typography.FontSize.Title.Md", "16"),
            ("Launcher.Typography.FontSize.Title.Lg", "17"),
            ("Launcher.Typography.FontSize.Headline.Md", "18"),
            ("Launcher.Typography.FontSize.Headline.Lg", "19"),
            ("Launcher.Typography.FontSize.Display", "22"),
            ("Launcher.Typography.FontWeight.Normal", "Normal"),
            ("Launcher.Typography.FontWeight.Strong", "SemiBold"),
            ("Launcher.Typography.FontFamily.Monospace", "Consolas"));

        var typographySetters = LoadPresentationXaml("Views/MainWindow.Styles.axaml").Descendants()
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value is "FontSize" or "FontWeight").ToArray();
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
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        var strongSelectors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Elements().Any(s =>
                s.Name.LocalName == "Setter"
                && s.Attribute("Property")?.Value is "FontWeight" or "TextElement.FontWeight"
                && s.Attribute("Value")?.Value == "{StaticResource Launcher.Typography.FontWeight.Strong}"))
            .Select(e => e.Attribute("Selector")?.Value)
            .ToHashSet(StringComparer.Ordinal);

        HashSet<string> expected = new(StringComparer.Ordinal)
        {
            "TextBlock.dialog-title",
            "TextBlock.dialog-alert-title",
            "TextBlock.titlebar-brand",
            "TextBlock.progress-title",
            "TextBlock.panel-title",
            "TextBlock.section-title",
            "TextBlock.group-title",
            "TextBlock.category-title",
            "TextBlock.about-product-name, Button.about-product-name",
            "ListBox.settings-navigation > ListBoxItem:selected",
            "Button.primary-action",
            "Button.danger-action",
            "Button.gallery-button",
            "SplitButton.launcher-control.start",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h1",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h2",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h3",
            "controls|RemoteMarkdownView :is(TextBlock).markdown-h4",
            "controls|RemoteMarkdownView Border.markdown-table-header TextBlock"
        };

        Assert.True(strongSelectors.SetEquals(expected), $"Strong font weight selectors: {string.Join(", ", strongSelectors.Order())}");
        Assert.DoesNotContain(doc.Descendants(), e =>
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
        Assert.Contains("{StaticResource Launcher.Component.Dialog.CornerRadius}", dialogTheme, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource Launcher.Color.Dialog.Background}", dialogTheme, StringComparison.Ordinal);

        AssertStyleSetters(doc, "ComboBox.setting-control",
            ("Width", null),
            ("MinWidth", "{StaticResource Launcher.Component.Settings.Control.MinWidth}"),
            ("MinHeight", "{StaticResource Launcher.Control.Height.Field}"),
            ("VerticalAlignment", "Center"));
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
        Assert.Equal("{StaticResource Launcher.Radius.Sm}", common["CornerRadius"]);
        Assert.Equal("Center", common["HorizontalContentAlignment"]);
        Assert.Equal("Center", common["VerticalContentAlignment"]);

        foreach (var selector in new[] { "Button.primary-action", "Button.flat-action", "Button.danger-action" })
            AssertStyleSetters(doc, selector, ("Theme", "{StaticResource Launcher.Component.Button.Theme}"));
        foreach (var selector in new[] { "Button.icon-button", "Button.banner-link", "Button.dialog-close", "Button.chrome" })
            AssertStyleSetters(doc, selector, ("Template", "{StaticResource LauncherBorderButtonTemplate}"));
        AssertStyleSetters(doc, "Button:focus-visible",
            ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Focus}"));
    }

    [Fact]
    public void ButtonVariants_CoverM3InteractiveAndDisabledStates()
    {
        var doc = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(doc, "Button.icon-button:disabled",
            ("Background", "{StaticResource Launcher.Color.Transparent}"),
            ("Foreground", "{DynamicResource Launcher.Text.Secondary}"));
        foreach (var selector in new[] { "Button.danger-action", "Button.danger-action:pointerover", "Button.danger-action:pressed" })
            AssertStyleSetters(doc, selector, ("Foreground", "{DynamicResource Launcher.Color.OnError}"));
        AssertStyleSetters(doc, "Button.danger-action:disabled",
            ("Background", "{DynamicResource Launcher.Color.Content.Row}"),
            ("BorderBrush", null),
            ("BorderThickness", null));
        AssertStyleSetters(doc, "Button.dialog-close:disabled", ("Foreground", "{DynamicResource Launcher.Text.Secondary}"));
    }

    [Fact]
    public void ExistingM3Components_CoverPressedFocusAndDisabledStates()
    {
        var remote = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        AssertStyleSetters(remote, "Button.social-chip:pointerover", ("Background", "{DynamicResource Launcher.Color.SocialChip.Hover}"));
        AssertStyleSetters(remote, "Button.social-chip:pressed",
            ("Background", "{DynamicResource Launcher.Color.SocialChip.Pressed}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Primary.Pressed}"));
        AssertStyleSetters(remote, "Button.social-chip:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));

        var diag = LoadPresentationXaml("Views/Styles/Diagnostics.axaml");
        AssertStyleSetters(diag, "Button.filter-tab",
            ("Template", "{StaticResource LauncherBorderButtonTemplate}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"));
        AssertStyleSetters(diag, "Button.filter-tab:pressed", ("Background", "{DynamicResource Launcher.Color.Primary.Pressed}"));
        AssertStyleSetters(diag, "Button.filter-tab:disabled", ("Opacity", "{StaticResource Launcher.StateLayer.Disabled.Content}"));
        AssertStyleSetters(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Grid.settings-row", ("VerticalAlignment", "Center"));
    }

    [Fact]
    public void SelectControls_UseOutlinedFieldTokensAcrossStates()
    {
        var styles = LoadPresentationXaml("Views/MainWindow.Styles.axaml");
        AssertStyleSetters(styles, "ComboBox.setting-control",
            ("Background", "{DynamicResource Launcher.Color.Field.Background}"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Field.Border}"),
            ("BorderThickness", "{StaticResource Launcher.Border.Thickness.Default}"),
            ("CornerRadius", "{StaticResource Launcher.Radius.Sm}"),
            ("Padding", "{StaticResource Launcher.Component.Select.Padding}"));
        AssertStyleSetters(styles, "ComboBox.setting-control:pointerover", ("BorderBrush", "{DynamicResource Launcher.Text.Secondary}"));
        AssertStyleSetters(styles, "ComboBox.setting-control:pressed", ("BorderBrush", "{DynamicResource Launcher.Text.Secondary}"));
        AssertStyleSetters(styles, "ComboBox.setting-control:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.FocusRing}"));
        AssertStyleSetters(styles, "ComboBox.setting-control:disabled", ("Opacity", "{StaticResource Launcher.StateLayer.Disabled.Content}"));
    }

    [Fact]
    public void DesignGallery_EveryTokenFamilyHasLocalizedGroupName()
    {
        var tokenFamilies = LoadHostXaml("App.axaml").Descendants()
            .Select(e => GetLocalAttribute(e, "Key"))
            .Where(k => k is not null && k.StartsWith("Launcher.", StringComparison.Ordinal))
            .Select(k => k!.Split('.')[1]).Distinct(StringComparer.Ordinal).ToList();

        var groupKeys = LoadPresentationXaml("Resources/LauncherStrings.resx").Descendants()
            .Select(e => e.Attribute("name")?.Value)
            .Where(n => n is not null && n.StartsWith("designGroup", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var family in tokenFamilies)
            Assert.True(groupKeys.Contains($"designGroup{family}"), $"Missing designGroup{family} resource for token family '{family}'.");
        foreach (var family in Cafe.Launcher.UI.Helpers.DesignTokenGrouping.FamilyOrder)
            Assert.Contains($"designGroup{family}", groupKeys);
    }

    [Fact]
    public void DesignGallery_ProvidesFourButtonTypesCardAndSettingsRowAcrossSixStates()
    {
        var doc = LoadPresentationXaml("Views/DesignGalleryOverlay.axaml");
        Assert.Null(FindSingle(doc, "DialogSurface.Content").Elements().Single().Attribute("Margin"));

        var matrix = doc.Descendants().Single(e => HasClass(e, "design-state-matrix"));
        AssertAttributes(matrix, ("ColumnDefinitions", "Auto,*,*,*,*,*,*"), ("RowDefinitions", "Auto,Auto,Auto,Auto,Auto,Auto,Auto"));

        var descendants = matrix.Descendants().ToArray();
        Assert.Equal(7, descendants.Count(e => HasClass(e, "design-state-header")));
        Assert.Equal(20, descendants.Count(e => HasClass(e, "gallery-button")));
        Assert.Equal(6, descendants.Count(e => HasClass(e, "gallery-select")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-card")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-button") && HasClass(e, "outlined")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-button") && HasClass(e, "text")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-button") && HasClass(e, "error")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-button") && !HasClass(e, "outlined") && !HasClass(e, "text") && !HasClass(e, "error")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-card") && HasClass(e, "toast")));
        Assert.Equal(5, descendants.Count(e => HasClass(e, "gallery-invalid-unused")));
        Assert.DoesNotContain(descendants, e => HasClass(e, "gallery-button") && HasClass(e, "state-invalid"));
        Assert.DoesNotContain(descendants, e => HasClass(e, "gallery-card") && HasClass(e, "state-invalid"));
        Assert.Single(descendants, e => HasClass(e, "gallery-select") && HasClass(e, "state-invalid"));

        var disabledButtons = descendants.Where(e => e.Name.LocalName == "Button" && HasClass(e, "state-disabled")).ToArray();
        Assert.Equal(4, disabledButtons.Length);
        Assert.All(disabledButtons, b => AssertAttributes(b, ("IsEnabled", "False")));
        AssertAttributes(FindSingle(matrix, "ComboBox", "state-disabled"), ("IsEnabled", "False"));
    }

    [Fact]
    public void Views_UseSemanticColorsAndTokenizedMaterialIconSizes()
    {
        foreach (var path in ViewFiles.Concat(StyleFiles).Append("Views/MainWindowDebugOverlay.axaml"))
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
    public void StyleControlAndDebugFiles_DoNotDefineRawColorValues()
    {
        HashSet<string> colorAttrs = new(StringComparer.Ordinal) { "Background", "Foreground", "BorderBrush", "Fill", "Stroke" };
        var files = StyleFiles.Append("Views/MainWindowDebugOverlay.axaml")
            .Concat(FindXamlFiles("Controls", SearchOption.TopDirectoryOnly)).ToArray();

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
            "{StaticResource Launcher.Radius.Full}",
            "{StaticResource Launcher.Component.Dialog.Alert.CornerRadius}",
            "{StaticResource Launcher.Component.Dialog.Badge.CornerRadius}",
            "{StaticResource Launcher.Component.RemoteContent.JoinedUpper.CornerRadius}",
            "{StaticResource Launcher.Component.RemoteContent.JoinedLower.CornerRadius}",
            "{StaticResource Launcher.Component.About.CreditRow.CornerRadius}",
            "{TemplateBinding CornerRadius}",
            "{Binding CornerRadius, RelativeSource={RelativeSource TemplatedParent}, DataType={x:Type ComboBox}}",
            "{Binding CornerRadius, RelativeSource={RelativeSource TemplatedParent}, DataType={x:Type MenuItem}}"
        };

        foreach (var path in ViewFiles.Append("Views/MainWindow.Styles.axaml"))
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
        foreach (var role in new[] { "primary-action", "flat-action", "danger-action" })
            AssertStyleSetters(styles, $"Button.{role}:disabled", ("BorderThickness", null));
        AssertStyleSetters(styles, "Button.primary-action:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.OnPrimary}"));
        AssertStyleSetters(styles, "Button.danger-action:focus-visible", ("BorderBrush", "{DynamicResource Launcher.Color.OnError}"));
    }

    [Fact]
    public void LogFilterTabs_UseNoThemeBorderForAccentStates()
    {
        var styles = LoadPresentationXaml("Views/Styles/Diagnostics.axaml");
        AssertStyleSetters(styles, "Button.filter-tab", ("BorderThickness", "{StaticResource Launcher.Spacing.Thickness.None}"));
        AssertStyleSetters(styles, "Button.filter-tab.active", ("Background", "{DynamicResource Launcher.Color.Primary}"));
    }

    [Fact]
    public void SocialChips_UseCrispBorderTemplateAcrossInteractiveStates()
    {
        var styles = LoadPresentationXaml("Views/Styles/RemoteContent.axaml");
        AssertStyleSetters(styles, "Button.social-chip",
            ("Template", "{StaticResource LauncherBorderButtonTemplate}"),
            ("HorizontalContentAlignment", "Center"),
            ("VerticalContentAlignment", "Center"));
        AssertStyleSetters(styles, "Button.social-chip:disabled",
            ("Opacity", "1"),
            ("BorderBrush", "{DynamicResource Launcher.Color.Button.Border}"));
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
