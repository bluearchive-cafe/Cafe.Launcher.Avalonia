using Avalonia.Media;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

/// <summary>
/// M3 动态配色方案测试：覆盖参考色值基线、亮度与可读性规则、双中性色策略，
/// 以及全部 8 种变体下的交互状态对比度不变量。
/// </summary>
public sealed class MaterialSchemeGeneratorTests
{
    private static readonly Color DefaultSeed = Color.Parse("#FF6750A4");

    private static readonly string[] AllVariants =
    [
        ThemeColorVariants.TonalSpot, ThemeColorVariants.Vibrant, ThemeColorVariants.Expressive,
        ThemeColorVariants.Fidelity, ThemeColorVariants.Content, ThemeColorVariants.Monochrome,
        ThemeColorVariants.Neutral, ThemeColorVariants.Rainbow
    ];

    [Fact]
    public void CreateScheme_Seed6750A4LightAndDark_MatchM0ReferenceFixtures()
    {
        var light = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark: false);
        Assert.Equal("#FF65558F", ToHex(light.Primary));
        Assert.Equal("#FFE9DDFF", ToHex(light.PrimaryContainer));
        Assert.Equal("#FFE8DEF8", ToHex(light.SecondaryContainer));
        Assert.Equal("#FFFDF7FF", ToHex(light.Surface));
        Assert.Equal("#FFFFFFFF", ToHex(light.OnPrimary));
        Assert.Equal("#FF625B71", ToHex(light.Secondary));
        Assert.Equal("#FF7E5260", ToHex(light.Tertiary));
        Assert.Equal("#FF7A757F", ToHex(light.Outline));

        var dark = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark: true);
        Assert.Equal("#FFCFBDFE", ToHex(dark.Primary));
        Assert.Equal("#FF4D3D75", ToHex(dark.PrimaryContainer));
        Assert.Equal("#FF4A4458", ToHex(dark.SecondaryContainer));
        Assert.Equal("#FF141218", ToHex(dark.Surface));
        Assert.Equal("#FF36275D", ToHex(dark.OnPrimary));
        Assert.Equal("#FFCBC2DB", ToHex(dark.Secondary));
    }

    [Fact]
    public void CreateScheme_AllEightVariantsAndNonWallpaperSeeds_AreOpaqueAndDeterministic()
    {
        foreach (var variant in AllVariants)
            foreach (var isDark in new[] { false, true })
            {
                var scheme = MaterialSchemeGenerator.CreateScheme(DefaultSeed, variant, isDark);
                Assert.Equal(255, scheme.Primary.Alpha);
                Assert.Equal(255, scheme.Secondary.Alpha);
                Assert.Equal(255, scheme.Tertiary.Alpha);
                Assert.NotEqual(scheme.Primary.Value, scheme.Surface.Value);
            }

        foreach (var seed in new[] { Color.Parse("#FF0078D4"), DefaultSeed, Color.Parse("#FFFF00FF"), Color.Parse("#FFE8B8A0") })
        {
            var first = MaterialSchemeGenerator.CreateScheme(seed, ThemeColorVariants.TonalSpot, isDark: false);
            var second = MaterialSchemeGenerator.CreateScheme(seed, ThemeColorVariants.TonalSpot, isDark: false);
            Assert.Equal(first.Primary.Value, second.Primary.Value);
            Assert.Equal(first.SecondaryContainer.Value, second.SecondaryContainer.Value);
            Assert.Equal(first.SurfaceTint.Value, second.SurfaceTint.Value);
            Assert.Equal(255, first.Primary.Alpha);
        }
    }

    [Fact]
    public void BuildRoleBrushes_BrandBlueAndSeedFollowingStrategies_MapExpectedTokens()
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark: false);
        var brand = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowingNeutrals: false);

        foreach (var key in new[]
        {
            "Launcher.Color.Surface", "Launcher.Color.SurfaceContainerLow", "Launcher.Color.SurfaceContainer",
            "Launcher.Color.OnSurface", "Launcher.Color.Outline",
            "Launcher.Color.Secondary", "Launcher.Color.TertiaryContainer",
            "Launcher.Color.PrimaryContainer", "Launcher.Color.OnPrimaryContainer",
            "Launcher.Color.Primary", "Launcher.Color.Primary.Hover", "Launcher.Color.Primary.Pressed",
            "Launcher.Color.Primary.Soft", "Launcher.Color.Primary.Border", "Launcher.Color.OnPrimary",
            "Launcher.Color.FocusRing", "Launcher.Color.Carousel.Dot.Active",
            "Launcher.Color.Button.Flat.Hover", "Launcher.Color.Button.Flat.Pressed",
            "Launcher.Color.Disabled.Content", "Launcher.Color.Disabled.Container", "Launcher.Color.Disabled.Surface",
            "Launcher.Color.SocialChip.Hover", "Launcher.Color.SocialChip.Pressed",
            "Launcher.Color.SecondaryContainer.Hover", "Launcher.Color.SecondaryContainer.Pressed"
        })
            Assert.True(brand.ContainsKey(key), $"Missing key {key}");

        Assert.NotEqual(scheme.Surface.Value, MaterialColorMapper.ToArgbColor(brand["Launcher.Color.Surface"].Color).Value);
        Assert.Equal(Color.Parse("#FFFFFFFF"), brand["Launcher.Color.Dialog.Background"].Color);
        Assert.Equal(Color.Parse("#FFFFFFFF"), brand["Launcher.Color.Carousel.Dot.Active"].Color);
        Assert.Equal((byte)0xFF, brand["Launcher.Color.SocialChip.Hover"].Color.A);
        Assert.Equal((byte)0xFF, brand["Launcher.Color.SocialChip.Pressed"].Color.A);
        Assert.False(brand.ContainsKey("Launcher.Color.Info.Background"));
        Assert.False(brand.ContainsKey("Launcher.Color.Info"));
        Assert.False(brand.ContainsKey("Launcher.Color.Success"));

        var seedFollowing = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowingNeutrals: true);
        foreach (var key in new[] { "Launcher.Color.Surface", "Launcher.Color.SurfaceContainerLow", "Launcher.Color.SurfaceContainer", "Launcher.Color.OnSurface", "Launcher.Color.Outline", "Launcher.Color.PrimaryContainer", "Launcher.Color.OnPrimaryContainer", "Launcher.Color.Dialog.Background" })
            Assert.True(seedFollowing.ContainsKey(key));
        Assert.Equal(scheme.SurfaceContainerHigh.Value, MaterialColorMapper.ToArgbColor(seedFollowing["Launcher.Color.Dialog.Background"].Color).Value);
        Assert.Equal(scheme.SurfaceContainerLow.Value, MaterialColorMapper.ToArgbColor(seedFollowing["Launcher.Color.SurfaceContainerLow"].Color).Value);
        Assert.Equal(scheme.SurfaceContainer.Value, MaterialColorMapper.ToArgbColor(seedFollowing["Launcher.Color.SurfaceContainer"].Color).Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BuildRoleBrushes_DisabledTokens_UseNeutralOnSurfaceWithM3Opacities(bool isDark, bool seedFollowing)
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(Color.Parse("#FFE91E63"), ThemeColorVariants.Vibrant, isDark);
        var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowing, isDark);
        var onSurface = brushes["Launcher.Text.Primary"].Color;

        foreach (var (key, alpha) in new[]
                 {
                     ("Launcher.Color.Disabled.Content", (byte)0x61),
                     ("Launcher.Color.Disabled.Container", (byte)0x1F),
                     ("Launcher.Color.Disabled.Surface", (byte)0x0A)
                 })
        {
            Assert.Equal(Color.FromArgb(alpha, onSurface.R, onSurface.G, onSurface.B), brushes[key].Color);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRoleBrushes_BrandBlueStrategy_RestoresDeclaredDialogSurfaceFamily(bool isDark)
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark);
        var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowingNeutrals: false, isDark);

        foreach (var (key, light, dark) in MaterialSchemeGenerator.DialogSurfaceDefaults.Concat(MaterialSchemeGenerator.NeutralContentDefaults))
        {
            Assert.True(brushes.ContainsKey(key));
            Assert.Equal(Color.Parse(isDark ? dark : light), brushes[key].Color);
        }
    }

    [Fact]
    public void NeutralDefaults_MatchDeclaredAppXamlThemeValues()
    {
        var themeValues = LoadAppXamlThemeSolidBrushes();
        foreach (var (key, light, dark) in MaterialSchemeGenerator.DialogSurfaceDefaults.Concat(MaterialSchemeGenerator.NeutralContentDefaults))
        {
            Assert.True(themeValues.TryGetValue(("Light", key), out var declaredLight), $"{key} missing from Light theme.");
            Assert.True(themeValues.TryGetValue(("Dark", key), out var declaredDark), $"{key} missing from Dark theme.");
            Assert.True(Color.TryParse(declaredLight, out var lc) && lc == Color.Parse(light), $"{key} light default {light} != {declaredLight}.");
            Assert.True(Color.TryParse(declaredDark, out var dc) && dc == Color.Parse(dark), $"{key} dark default {dark} != {declaredDark}.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRoleBrushes_SeedFollowingStrategy_TintsEntireDialogSurfaceFamily(bool isDark)
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark);
        var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowingNeutrals: true, isDark);

        foreach (var key in new[] { "Launcher.Color.Dialog.Background", "Launcher.Color.Dialog.Footer", "Launcher.Color.Dialog.Header" })
            Assert.Equal(scheme.SurfaceContainerHigh.Value, MaterialColorMapper.ToArgbColor(brushes[key].Color).Value);
        Assert.Equal(brushes["Launcher.Color.Dialog.Background"].Color, brushes["Launcher.Color.Dialog.Header"].Color);
        Assert.NotEqual(brushes["Launcher.Color.Dialog.Header"].Color, brushes["Launcher.Color.Dialog.Close.Hover"].Color);
        Assert.NotEqual(brushes["Launcher.Color.Dialog.Close.Hover"].Color, brushes["Launcher.Color.Dialog.Close.Pressed"].Color);
    }

    [Fact]
    public void BuildRoleBrushes_SeedFollowingStrategy_DialogFamilyHueFollowsSeed()
    {
        var blueBrushes = MaterialSchemeGenerator.BuildRoleBrushes(MaterialSchemeGenerator.CreateScheme(Color.Parse("#FF2E7DF6"), ThemeColorVariants.TonalSpot, false), true);
        var greenBrushes = MaterialSchemeGenerator.BuildRoleBrushes(MaterialSchemeGenerator.CreateScheme(Color.Parse("#FF2E9E46"), ThemeColorVariants.TonalSpot, false), true);
        Assert.NotEqual(blueBrushes["Launcher.Color.Dialog.Header"].Color, greenBrushes["Launcher.Color.Dialog.Header"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Dialog.Close.Pressed"].Color, greenBrushes["Launcher.Color.Dialog.Close.Pressed"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Card.Background"].Color, greenBrushes["Launcher.Color.Card.Background"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Content.Row"].Color, greenBrushes["Launcher.Color.Content.Row"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Panel.Background"].Color, greenBrushes["Launcher.Color.Panel.Background"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Card.Border"].Color, greenBrushes["Launcher.Color.Card.Border"].Color);
        Assert.NotEqual(blueBrushes["Launcher.Color.Dialog.Section.Divider"].Color, greenBrushes["Launcher.Color.Dialog.Section.Divider"].Color);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BuildRoleBrushes_SurfaceContainerHierarchy_IsMonotonicAcrossThemesAndStrategies(bool isDark, bool seedFollowing)
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark);
        var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowing, isDark);
        var levels = new[]
        {
            "Launcher.Color.SurfaceContainerLow",
            "Launcher.Color.SurfaceContainer",
            "Launcher.Color.SurfaceContainerHigh",
            "Launcher.Color.SurfaceContainerHighest"
        }.Select(k => RelativeLuminance(brushes[k].Color)).ToArray();

        for (var i = 0; i < levels.Length - 1; i++)
        {
            if (isDark)
                Assert.True(levels[i] < levels[i + 1], $"Dark SurfaceContainer[{i}] ({levels[i]:F4}) should be darker than [{i + 1}] ({levels[i + 1]:F4}).");
            else
                Assert.True(levels[i] > levels[i + 1], $"Light SurfaceContainer[{i}] ({levels[i]:F4}) should be lighter than [{i + 1}] ({levels[i + 1]:F4}).");
        }
    }

    [Fact]
    public void OnPrimaryAndErrorRoles_MaintainReadableContrast()
    {
        var lightBrushes = MaterialSchemeGenerator.BuildRoleBrushes(MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, false), false);
        var darkBrushes = MaterialSchemeGenerator.BuildRoleBrushes(MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, true), false);
        Assert.Equal(Colors.White, lightBrushes["Launcher.Color.OnPrimary"].Color);
        Assert.Equal(Color.FromRgb(0x12, 0x18, 0x20), darkBrushes["Launcher.Color.OnPrimary"].Color);

        foreach (var isDark in new[] { false, true })
        {
            var brushes = MaterialSchemeGenerator.BuildRoleBrushes(MaterialSchemeGenerator.CreateScheme(DefaultSeed, ThemeColorVariants.TonalSpot, isDark), false, isDark);
            foreach (var state in new[] { "", ".Hover", ".Pressed" })
            {
                var ratio = ColorUtils.GetContrastRatio(brushes["Launcher.Color.OnPrimary"].Color, brushes[$"Launcher.Color.Primary{state}"].Color);
                Assert.True(ratio >= 4.5, $"Primary{state} contrast was {ratio:F2}:1.");
            }
            Assert.NotEqual(brushes["Launcher.Color.Primary"].Color, brushes["Launcher.Color.Primary.Hover"].Color);
            Assert.NotEqual(brushes["Launcher.Color.Primary.Hover"].Color, brushes["Launcher.Color.Primary.Pressed"].Color);
            foreach (var key in new[] { "Launcher.Color.Error", "Launcher.Color.Error.Hover", "Launcher.Color.Error.Pressed", "Launcher.Color.OnError" })
                Assert.Contains(key, brushes.Keys);
            foreach (var state in new[] { "", ".Hover", ".Pressed" })
            {
                var ratio = ColorUtils.GetContrastRatio(brushes["Launcher.Color.OnError"].Color, brushes[$"Launcher.Color.Error{state}"].Color);
                Assert.True(ratio >= 4.5, $"Error{state} contrast was {ratio:F2}:1.");
            }
        }
    }

    [Theory]
    [InlineData("#FFFFFFFF", true)]
    [InlineData("#FFB8B8B8", true)]
    [InlineData("#FFE5484D", true)]
    [InlineData("#FF000000", false)]
    public void GetReadableOnAccentColor_SelectsHigherContrastText(string hex, bool expectsDark) =>
        Assert.Equal(expectsDark ? Color.FromRgb(0x12, 0x18, 0x20) : Colors.White,
            ColorUtils.GetReadableOnAccentColor(Color.Parse(hex)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRoleBrushes_SeedFollowingNeutrals_PreserveTextAndFieldContrast(bool isDark)
    {
        foreach (var variant in AllVariants)
            foreach (var hex in new[] { "#2E7DF6", "#FF0000", "#00FF00", "#6750A4", "#000000", "#FFFFFF" })
            {
                var scheme = MaterialSchemeGenerator.CreateScheme(Color.Parse(hex), variant, isDark);
                var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, true, isDark);
                Assert.Equal(MaterialColorMapper.ToAvaloniaColor(scheme.OnSurface), brushes["Launcher.Text.Primary"].Color);
                Assert.Equal(MaterialColorMapper.ToAvaloniaColor(scheme.OnSurfaceVariant), brushes["Launcher.Text.Secondary"].Color);
                foreach (var bg in new[] { "Launcher.Color.Dialog.Background", "Launcher.Color.Field.Background", "Launcher.Color.SurfaceContainerLow", "Launcher.Color.SurfaceContainer" })
                    foreach (var fg in new[] { "Launcher.Text.Primary", "Launcher.Text.Secondary", "Launcher.Text.Body" })
                        Assert.True(ColorUtils.GetContrastRatio(brushes[fg].Color, brushes[bg].Color) >= 4.5, $"{variant}/{hex}/{isDark}: {fg} on {bg}");
                Assert.True(ColorUtils.GetContrastRatio(brushes["Launcher.Color.Field.Border"].Color, brushes["Launcher.Color.Field.Background"].Color) >= 3, $"{variant}/{hex}/{isDark}: field border");
            }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRoleBrushes_ToolTipUsesReadableInverseNeutralRoles(bool isDark)
    {
        var scheme = MaterialSchemeGenerator.CreateScheme(Color.Parse("#00FF00"), ThemeColorVariants.Expressive, isDark);
        var brandScheme = MaterialSchemeGenerator.CreateScheme(Color.Parse(LauncherConstants.DefaultThemeColor), ThemeColorVariants.TonalSpot, isDark);

        foreach (var seedFollowing in new[] { false, true })
        {
            var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowing, isDark);
            var expected = seedFollowing ? scheme : brandScheme;
            var bg = brushes["Launcher.Color.InverseSurface"].Color;
            var fg = brushes["Launcher.Color.InverseOnSurface"].Color;
            Assert.Equal(MaterialColorMapper.ToAvaloniaColor(expected.InverseSurface), bg);
            Assert.Equal(MaterialColorMapper.ToAvaloniaColor(expected.InverseOnSurface), fg);
            Assert.Equal(255, bg.A);
            Assert.True(ColorUtils.GetContrastRatio(fg, bg) >= 4.5);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildRoleBrushes_SharedAndSelectedControlStates_PreserveContrastAcrossStrategies(bool isDark)
    {
        foreach (var variant in AllVariants)
            foreach (var seed in new[] { "#2E7DF6", "#FF0000", "#00FF00", "#6750A4", "#000000", "#FFFFFF", "#FFFF00" })
                foreach (var seedFollowing in new[] { false, true })
                {
                    var scheme = MaterialSchemeGenerator.CreateScheme(Color.Parse(seed), variant, isDark);
                    var brushes = MaterialSchemeGenerator.BuildRoleBrushes(scheme, seedFollowing, isDark);

                    foreach (var suffix in new[] { "Background", "Hover", "Pressed" })
                    {
                        var bg = brushes[$"Launcher.Color.Button.Secondary.{suffix}"].Color;
                        Assert.Equal(255, bg.A);
                        Assert.True(ColorUtils.GetContrastRatio(brushes["Launcher.Text.Primary"].Color, bg) >= 4.5, $"{variant}/{seed}/{isDark}/{seedFollowing}/{suffix}: secondary text");
                        Assert.True(ColorUtils.GetContrastRatio(brushes["Launcher.Color.FocusRing"].Color, bg) >= 3, $"{variant}/{seed}/{isDark}/{seedFollowing}/{suffix}: focus");
                    }

                    foreach (var state in new[] { "", ".Hover", ".Pressed" })
                    {
                        Assert.True(ColorUtils.GetContrastRatio(brushes[$"Launcher.Color.OnSecondaryContainer{state}"].Color, brushes[$"Launcher.Color.SecondaryContainer{state}"].Color) >= 4.5,
                            $"{variant}/{seed}/{isDark}/{seedFollowing}/{state}: selected container");
                        var actionBackground = state.Length == 0 ? "Launcher.Color.InverseSurface" : $"Launcher.Color.InversePrimary{state}";
                        Assert.True(ColorUtils.GetContrastRatio(brushes["Launcher.Color.InversePrimary"].Color, brushes[actionBackground].Color) >= 4.5,
                            $"{variant}/{seed}/{isDark}/{seedFollowing}/{state}: snackbar action");
                        Assert.True(ColorUtils.GetContrastRatio(brushes["Launcher.Color.InverseOnSurface"].Color, brushes[$"Launcher.Color.InverseSurface{state}"].Color) >= 4.5,
                            $"{variant}/{seed}/{isDark}/{seedFollowing}/{state}: snackbar content");
                    }

                    var wash = brushes["Launcher.Color.Primary.Soft"];
                    Assert.Equal(1, wash.Opacity);
                    Assert.Equal(0x24, wash.Color.A);
                    var segFg = brushes["Launcher.Color.Segmented.Selected.Foreground"].Color;
                    foreach (var bg in new[] { brushes["Launcher.Color.Dialog.Background"].Color, brushes["Launcher.Color.Card.Background"].Color })
                        Assert.True(ColorUtils.GetContrastRatio(segFg, BlendOver(wash.Color, bg)) >= 4.5, $"{variant}/{seed}/{isDark}/{seedFollowing}: segmented");

                    foreach (var (suffix, bgKey) in new[] { ("", "Launcher.Color.Dialog.Background"), (".Hover", "Launcher.Color.Button.Secondary.Hover"), (".Pressed", "Launcher.Color.Button.Secondary.Pressed") })
                    {
                        var painted = BlendOver(wash.Color, brushes[bgKey].Color);
                        var fg = brushes[$"Launcher.Color.Settings.Select.Selected.Foreground{suffix}"].Color;
                        Assert.True(ColorUtils.GetContrastRatio(fg, painted) >= 4.5, $"{variant}/{seed}/{isDark}/{seedFollowing}/{suffix}: select");
                        var primary = brushes["Launcher.Color.Primary"].Color;
                        if (ColorUtils.GetContrastRatio(primary, painted) >= 4.5) Assert.Equal(primary, fg);
                    }
                }
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255d;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    private static Color BlendOver(Color wash, Color bg)
    {
        var a = wash.A / 255d;
        byte Mix(byte f, byte u) => (byte)Math.Round(f * a + u * (1 - a));
        return Color.FromRgb(Mix(wash.R, bg.R), Mix(wash.G, bg.G), Mix(wash.B, bg.B));
    }

    private static Dictionary<(string Theme, string Key), string> LoadAppXamlThemeSolidBrushes()
    {
        var values = new Dictionary<(string, string), string>();
        var document = XDocument.Load(TestRepository.FromHostRoot("App.axaml"));
        foreach (var dict in document.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attributes().Any(a => a.Name.LocalName == "Key")))
        {
            var theme = dict.Attributes().Single(a => a.Name.LocalName == "Key").Value;
            if (theme is not ("Light" or "Dark")) continue;
            foreach (var brush in dict.Elements().Where(e => e.Name.LocalName == "SolidColorBrush"))
            {
                var key = brush.Attributes().SingleOrDefault(a => a.Name.LocalName == "Key")?.Value;
                var color = brush.Attribute("Color")?.Value;
                if (key is not null && color is not null) values[(theme, key)] = color;
            }
        }
        return values;
    }

    private static string ToHex(MaterialColorUtilities.Utils.ArgbColor color)
    {
        var c = MaterialColorMapper.ToAvaloniaColor(color);
        return $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}
