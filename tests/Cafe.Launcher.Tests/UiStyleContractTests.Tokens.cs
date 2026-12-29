namespace Cafe.Launcher.Tests;

// Cross-cutting design-token and style hygiene invariants: no raw colors,
// static-resource discipline for static token families, parseable styles, and
// accessible icon buttons.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void DesignTokens_StaticFamilies_AreReferencedWithStaticResourceOnly()
    {
        var staticFamilies = "Launcher\\.(Spacing|Radius|Typography|Icon|Control|Component|Layout|Motion|Elevation|StateLayer)";
        var dynamicStaticReference = new Regex($"\\{{\\s*DynamicResource\\s+{staticFamilies}", RegexOptions.CultureInvariant);

        foreach (var relativePath in ProjectMarkupFiles())
        {
            var text = File.ReadAllText(TestRepository.FromPresentationRoot(relativePath));
            Assert.False(
                dynamicStaticReference.IsMatch(text),
                $"Static-family tokens must use {{StaticResource}}, not {{DynamicResource}}: {relativePath}");
        }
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
    public void BoxShadowSetters_ConsumeElevationTokensInsteadOfLiterals()
    {
        var literals = StyleFiles.Select(LoadPresentationXaml).SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Property")?.Value == "BoxShadow")
            .Select(e => e.Attribute("Value")?.Value ?? string.Empty)
            .Where(v => v.Contains('#')).ToList();
        Assert.Empty(literals);
    }
}
