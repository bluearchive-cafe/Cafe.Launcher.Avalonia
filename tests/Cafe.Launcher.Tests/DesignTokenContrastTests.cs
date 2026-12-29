using Avalonia.Media;

namespace Cafe.Launcher.Tests;

/// <summary>WCAG AA contrast contract for design-token pairs across Light/Dark themes (design-system spec §7).</summary>
public sealed class DesignTokenContrastTests
{
    private readonly record struct TokenPair(string Name, string Foreground, string Background);
    private readonly record struct TokenColor(double Alpha, long Argb);

    private sealed class TokenBrushes
    {
        public Dictionary<string, TokenColor> Root { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, TokenColor> Light { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, TokenColor> Dark { get; } = new(StringComparer.Ordinal);
    }

    private static readonly TokenPair[] TextPairs =
    [
        new("panel primary text", "Launcher.Text.Primary", "Launcher.Color.Panel.Background"),
        new("card primary text", "Launcher.Text.Primary", "Launcher.Color.Card.Background"),
        new("content row primary text", "Launcher.Text.Primary", "Launcher.Color.Content.Row"),
        new("dialog primary text", "Launcher.Text.Primary", "Launcher.Color.Dialog.Background"),
        new("toast primary text", "Launcher.Text.Primary", "Launcher.Color.Toast.Background"),
        new("card secondary text", "Launcher.Text.Secondary", "Launcher.Color.Card.Background"),
        new("panel secondary text", "Launcher.Text.Secondary", "Launcher.Color.Panel.Background"),
        new("content row secondary text", "Launcher.Text.Secondary", "Launcher.Color.Content.Row"),
        new("dialog secondary text", "Launcher.Text.Secondary", "Launcher.Color.Dialog.Background"),
        new("field secondary text", "Launcher.Text.Secondary", "Launcher.Color.Field.Background"),
        new("toast secondary text", "Launcher.Text.Secondary", "Launcher.Color.Toast.Background"),
        new("warning surface secondary text", "Launcher.Text.Secondary", "Launcher.Color.Warning.Background"),
        new("notice surface secondary text", "Launcher.Text.Secondary", "Launcher.Color.Notice.Background"),
        new("dialog body text", "Launcher.Text.Body", "Launcher.Color.Dialog.Background"),
        new("toast body text", "Launcher.Text.Body", "Launcher.Color.Toast.Background"),
        new("notice body text", "Launcher.Text.Body", "Launcher.Color.Notice.Background"),
        new("card link text", "Launcher.Text.Link", "Launcher.Color.Card.Background"),
        new("panel link text", "Launcher.Text.Link", "Launcher.Color.Panel.Background"),
        new("dialog link text", "Launcher.Text.Link", "Launcher.Color.Dialog.Background"),
        new("toast link text", "Launcher.Text.Link", "Launcher.Color.Toast.Background"),
        new("dialog header primary text", "Launcher.Text.Primary", "Launcher.Color.Dialog.Header"),
        new("dialog header secondary text", "Launcher.Text.Secondary", "Launcher.Color.Dialog.Header"),
        new("dialog footer primary text", "Launcher.Text.Primary", "Launcher.Color.Dialog.Footer"),
        new("dialog footer body text", "Launcher.Text.Body", "Launcher.Color.Dialog.Footer"),
        new("bottom panel primary text", "Launcher.Text.Primary", "Launcher.Color.Panel.Bottom.Background"),
        new("bottom panel secondary text", "Launcher.Text.Secondary", "Launcher.Color.Panel.Bottom.Background"),
        new("info strip text", "Launcher.Text.Info", "Launcher.Color.Info.Background"),
        new("info surface primary text", "Launcher.Text.Primary", "Launcher.Color.Info.Background"),
        new("notice surface primary text", "Launcher.Text.Primary", "Launcher.Color.Notice.Background"),
        new("danger soft primary text", "Launcher.Text.Primary", "Launcher.Color.Danger.Soft"),
        new("success chip text on soft", "Launcher.Color.Success.OnSoft", "Launcher.Color.Success.Soft"),
        new("danger chip text on soft", "Launcher.Color.Danger.OnSoft", "Launcher.Color.Danger.Soft"),
        new("warning surface primary text", "Launcher.Text.Primary", "Launcher.Color.Warning.Background"),
        new("error action label", "Launcher.Color.OnError", "Launcher.Color.Error"),
        new("error action label (hover)", "Launcher.Color.OnError", "Launcher.Color.Error.Hover"),
        new("error action label (pressed)", "Launcher.Color.OnError", "Launcher.Color.Error.Pressed"),
        new("success status text", "Launcher.Color.Success", "Launcher.Color.Dialog.Background"),
        new("card success status text", "Launcher.Color.Success", "Launcher.Color.Card.Background"),
        new("card danger status text", "Launcher.Color.Danger.OnSoft", "Launcher.Color.Card.Background"),
        new("dialog danger status text", "Launcher.Color.Danger.OnSoft", "Launcher.Color.Dialog.Background"),
        new("dialog warning text", "Launcher.Color.Warning", "Launcher.Color.Dialog.Background"),
        new("surface container high primary text", "Launcher.Text.Primary", "Launcher.Color.SurfaceContainerHigh"),
        new("surface container high secondary text", "Launcher.Text.Secondary", "Launcher.Color.SurfaceContainerHigh"),
        new("surface container highest primary text", "Launcher.Text.Primary", "Launcher.Color.SurfaceContainerHighest"),
        new("surface container highest secondary text", "Launcher.Text.Secondary", "Launcher.Color.SurfaceContainerHighest"),
        new("snackbar inverse text", "Launcher.Color.InverseOnSurface", "Launcher.Color.InverseSurface")
    ];

    private static readonly TokenPair[] UiPairs =
    [
        new("danger icon on card", "Launcher.Color.Danger", "Launcher.Color.Card.Background"),
        new("danger icon on dialog", "Launcher.Color.Danger", "Launcher.Color.Dialog.Background"),
        new("warning icon on card", "Launcher.Color.Warning", "Launcher.Color.Card.Background"),
        new("warning border on warning surface", "Launcher.Color.Warning", "Launcher.Color.Warning.Background"),
        new("toast success severity", "Launcher.Color.Success", "Launcher.Color.Toast.Background"),
        new("toast warning severity", "Launcher.Color.Warning", "Launcher.Color.Toast.Background"),
        new("toast error severity", "Launcher.Color.Danger", "Launcher.Color.Toast.Background"),
        new("toast info severity", "Launcher.Color.Info", "Launcher.Color.Toast.Background"),
        new("snackbar info severity", "Launcher.Color.Snackbar.Info", "Launcher.Color.InverseSurface"),
        new("snackbar success severity", "Launcher.Color.Snackbar.Success", "Launcher.Color.InverseSurface"),
        new("snackbar warning severity", "Launcher.Color.Snackbar.Warning", "Launcher.Color.InverseSurface"),
        new("snackbar danger severity", "Launcher.Color.Snackbar.Danger", "Launcher.Color.InverseSurface"),
        new("field border on light/dark field", "Launcher.Color.Field.Border", "Launcher.Color.Field.Background")
    ];

    private static readonly string[] ExemptedKeys =
    [
        "Launcher.Text.OnChrome", "Launcher.Text.OnChrome.Muted", "Launcher.Text.OnDark",
        "Launcher.Color.Chrome.Hover", "Launcher.Color.Chrome.Pressed", "Launcher.Color.TitleBar.Gradient",
        "Launcher.Color.TitleBar.Version.Background", "Launcher.Color.Overlay.Scrim.Sm", "Launcher.Color.Overlay.Scrim.Md",
        "Launcher.Color.Primary", "Launcher.Color.Primary.Hover",
        "Launcher.Color.Primary.Pressed", "Launcher.Color.Primary.Soft", "Launcher.Color.Primary.Border",
        "Launcher.Color.OnPrimary", "Launcher.Color.Carousel.Dot.Active", "Launcher.Color.Carousel.Dot.Inactive",
        "Launcher.Color.FocusRing", "Launcher.Color.SecondaryContainer", "Launcher.Color.SecondaryContainer.Hover",
        "Launcher.Color.SecondaryContainer.Pressed", "Launcher.Color.OnSecondaryContainer",
        "Launcher.Color.OnSecondaryContainer.Hover", "Launcher.Color.OnSecondaryContainer.Pressed"
    ];

    [Fact]
    public void ContrastPairs_KeepTheirLandedCoverage()
    {
        Assert.True(TextPairs.Length >= 37, $"文本对比对只剩 {TextPairs.Length} 对，低于落地基线 37——如果是删掉一条让红色变绿，请改为写进豁免表并说明理由。");
        Assert.True(UiPairs.Length >= 7, $"非文字对比对只剩 {UiPairs.Length} 对，低于落地基线 7——如果是删掉一条让红色变绿，请改为写进豁免表并说明理由。");
    }

    [Fact]
    public void TextTokenPairs_MeetWcagAa_AcrossLightAndDark() => AssertPairs(TextPairs, 4.5);

    [Fact]
    public void UiTokenPairs_MeetWcagAa_AcrossLightAndDark() => AssertPairs(UiPairs, 3.0);

    [Fact]
    public void ContrastExemptions_AreExplicitlyListedAndPresentInTokens()
    {
        var app = LoadTokenBrushes();
        var definedKeys = new HashSet<string>(
            XDocument.Load(TestRepository.FromHostRoot("App.axaml")).Descendants()
                .Select(e => e.Attributes().SingleOrDefault(a => a.Name.LocalName == "Key")?.Value)
                .OfType<string>(),
            StringComparer.Ordinal);

        Assert.NotEmpty(ExemptedKeys);
        foreach (var key in ExemptedKeys)
        {
            Assert.True(definedKeys.Contains(key), $"Exempted token '{key}' is not defined in App.axaml; refresh the exemption list in DesignTokenContrastTests.");
        }

        Assert.False(app.Root.ContainsKey("Launcher.Color.Primary"), "Primary must stay dynamic (SystemAccentColor), not a static hex value.");
    }

    [Fact]
    public void OnPrimaryContrastRule_WhiteOnDangerFillsMeetsAa_AfterStaticAdjustments()
    {
        var app = LoadTokenBrushes();
        var white = new Color(255, 255, 255, 255);
        foreach (var fillKey in new[] { "Launcher.Color.Danger", "Launcher.Color.Danger.Pressed" })
        {
            var fill = app.Root[fillKey];
            var ratio = ColorUtils.GetContrastRatio(white, CompositeOverBackdrop(fill.Alpha, fill.Argb, backdropIsWhite: true));
            Assert.True(ratio >= 4.5, $"{fillKey} must keep white labels readable (4.5:1), got {ratio:F2}:1.");
        }
    }

    [Fact]
    public void ColorUtils_ContrastRatio_MatchesWcagReferencePoints()
    {
        var white = new Color(255, 255, 255, 255);
        Assert.Equal(21.0, ColorUtils.GetContrastRatio(white, new Color(255, 0, 0, 0)), 2);
        Assert.Equal(4.54, ColorUtils.GetContrastRatio(white, new Color(255, 0x76, 0x76, 0x76)), 2);
    }

    private static void AssertPairs(TokenPair[] pairs, double minimum)
    {
        var app = LoadTokenBrushes();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            var isLight = theme == "Light";
            foreach (var pair in pairs)
            {
                var fg = Resolve(app, theme, pair.Foreground);
                var bg = Resolve(app, theme, pair.Background);
                var ratio = ColorUtils.GetContrastRatio(CompositeOverBackdrop(fg.Alpha, fg.Argb, isLight), CompositeOverBackdrop(bg.Alpha, bg.Argb, isLight));
                Assert.True(ratio >= minimum, $"[{theme}] {pair.Name}: {pair.Foreground} on {pair.Background} is {ratio:F2}:1, expected >= {minimum}:1.");
            }
        }
    }

    private static TokenColor Resolve(TokenBrushes app, string theme, string key)
    {
        var dict = theme == "Light" ? app.Light : app.Dark;
        if (dict.TryGetValue(key, out var themed)) { return themed; }
        if (app.Root.TryGetValue(key, out var root)) { return root; }
        Assert.Fail($"Token '{key}' is not defined in App.axaml.");
        return new TokenColor(1.0, 0);
    }

    private static Color CompositeOverBackdrop(double alpha, long argb, bool backdropIsWhite)
    {
        var (r, g, b) = ((byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));
        if (alpha >= 1.0) { return new Color(255, r, g, b); }

        byte backdrop = backdropIsWhite ? (byte)255 : (byte)0;
        static byte Blend(byte value, byte backing, double opacity) => (byte)Math.Round((opacity * value) + ((1.0 - opacity) * backing));
        return new Color(255, Blend(r, backdrop, alpha), Blend(g, backdrop, alpha), Blend(b, backdrop, alpha));
    }

    private static TokenBrushes LoadTokenBrushes()
    {
        var result = new TokenBrushes();
        foreach (var dict in XDocument.Load(TestRepository.FromHostRoot("App.axaml")).Descendants().Where(e => e.Name.LocalName == "ResourceDictionary"))
        {
            var target = dict.Attributes().SingleOrDefault(a => a.Name.LocalName == "Key")?.Value switch
            {
                "Light" => result.Light,
                "Dark" => result.Dark,
                null or "Default" => result.Root,
                _ => null
            };
            if (target is null) { continue; }

            foreach (var brush in dict.Elements().Where(e => e.Name.LocalName is "SolidColorBrush" or "LinearGradientBrush"))
            {
                var key = brush.Attributes().SingleOrDefault(a => a.Name.LocalName == "Key")?.Value;
                if (key is null || !key.StartsWith("Launcher.", StringComparison.Ordinal)) { continue; }
                if (brush.Name.LocalName == "LinearGradientBrush") { target[key] = new TokenColor(1.0, 0x00000000L); continue; }
                if (brush.Attribute("Color")?.Value is { } colorText && TryParseArgb(colorText, out var argb, out var alpha))
                {
                    target[key] = new TokenColor(alpha, argb);
                }
            }
        }

        return result;
    }

    private static bool TryParseArgb(string text, out long argb, out double alpha)
    {
        argb = 0;
        alpha = 1.0;
        var hex = text.TrimStart('#');
        if (hex.Length == 8 && long.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out argb))
        {
            alpha = ((argb >> 24) & 0xFF) / 255.0;
            return true;
        }

        if (hex.Length == 6 && long.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out argb))
        {
            argb |= 0xFF000000L;
            return true;
        }

        return false;
    }
}
