namespace Cafe.Launcher.Tests;

// Cross-cutting design-token and style hygiene invariants: no raw colors,
// tokenized typography/spacing/radii/opacity/elevation, and accessible icon buttons.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void TypographySetters_UseTypographyTokens()
    {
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
