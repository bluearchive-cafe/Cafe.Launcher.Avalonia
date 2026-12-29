using System;
using System.Collections.Generic;
using Avalonia.Media;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using MaterialColorUtilities.DynamicColors;
using MaterialColorUtilities.HCT;
using MaterialColorUtilities.Scheme;
using MaterialColorUtilities.Utils;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using CafeColorUtils = Cafe.Launcher.UI.Helpers.ColorUtils;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// M3 dynamic-scheme generation (Q13/Q17/Q23, spec §2.4). Consumes the
/// Shirasagi0012.MaterialColorUtilities core package directly (M0 spike: GO,
/// Spec2021 default, Platform.Phone) and maps scheme roles onto the
/// <c>Launcher.Color.*</c> brush keys consumed by the UI.
/// </summary>
internal static class MaterialSchemeGenerator
{
    /// <summary>
    /// Creates an M3 <see cref="DynamicScheme"/> for a seed colour, variant and
    /// brightness. The variant maps onto the eight Q24-approved variants and
    /// falls back to TonalSpot for unknown codes (settings are normalized
    /// before reaching this point).
    /// </summary>
    public static DynamicScheme CreateScheme(Color seed, string variant, bool isDark)
    {
        var seedHct = Hct.From(MaterialColorMapper.ToArgbColor(seed));
        const ColorSpec.SpecVersion specVersion = ColorSpec.SpecVersion.Spec2021;
        const DynamicScheme.Platform platform = DynamicScheme.Platform.Phone;

        return variant switch
        {
            ThemeColorVariants.Vibrant => new SchemeVibrant(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Expressive => new SchemeExpressive(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Fidelity => new SchemeFidelity(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Content => new SchemeContent(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Monochrome => new SchemeMonochrome(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Neutral => new SchemeNeutral(seedHct, isDark, 0.0, specVersion, platform),
            ThemeColorVariants.Rainbow => new SchemeRainbow(seedHct, isDark, 0.0, specVersion, platform),
            _ => new SchemeTonalSpot(seedHct, isDark, 0.0, specVersion, platform)
        };
    }

    /// <summary>
    /// Maps scheme roles onto the <c>Launcher.Color.*</c> brush keys. The key set
    /// preserves the pre-M3 override behaviour (accent family + flat/state/ring
    /// derivatives) as a subset and adds the M3 secondary/tertiary role families;
    /// "Info" stays a fixed business colour and is never overridden (spec §2.4) —
    /// including Info.Background, which keeps its static Light/Dark values and is
    /// not tinted by the accent. The neutral roles and the whole dialog surface
    /// family (<c>Dialog.Background/Header/Footer/Close.Hover/Close.Pressed</c>)
    /// are always written for every strategy, so toggling seed-following can
    /// never leave stale in-place brush overrides behind (ADR-010): Brand Blue
    /// resets the family to the declared App.axaml defaults
    /// (<see cref="DialogSurfaceDefaults"/>), seed-following dyes it from the
    /// scheme's neutral surface ladder.
    /// </summary>
    public static IReadOnlyDictionary<string, SolidColorBrush> BuildRoleBrushes(
        DynamicScheme scheme,
        bool seedFollowingNeutrals,
        bool isDark = false)
    {
        var result = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        var primary = MaterialColorMapper.ToAvaloniaColor(scheme.Primary);

        // Pre-existing override subset (previously ApplyAccentBrushes).
        result["Launcher.Color.Primary"] = new SolidColorBrush(primary);
        result["Launcher.Color.Primary.Hover"] = new SolidColorBrush(CafeColorUtils.AdjustColor(primary, 1.15));
        result["Launcher.Color.Primary.Pressed"] = new SolidColorBrush(CafeColorUtils.AdjustColor(primary, 0.85));
        result["Launcher.Color.Primary.Soft"] = new SolidColorBrush(Color.FromArgb(0x24, primary.R, primary.G, primary.B));
        result["Launcher.Color.Primary.Border"] = new SolidColorBrush(Color.FromArgb(0x80, primary.R, primary.G, primary.B));
        result["Launcher.Color.OnPrimary"] = new SolidColorBrush(CafeColorUtils.GetReadableOnAccentColor(primary));
        result["Launcher.Color.FocusRing"] = new SolidColorBrush(Color.FromArgb(0x99, primary.R, primary.G, primary.B));
        // The active banner indicator is a fixed over-image chrome color, not a
        // dynamic accent role. Keep it white across theme and seed changes.
        result["Launcher.Color.Carousel.Dot.Active"] = new SolidColorBrush(Colors.White);
        // Social chips float directly on the wallpaper, so translucent state
        // washes would show the backdrop through them. Pre-composite their state
        // layers onto the opaque Content.Row base (defaults in App.axaml) instead.
        var socialChipBase = Color.Parse(isDark ? "#FF202833" : "#FFF1F5F9");
        result["Launcher.Color.SocialChip.Hover"] = new SolidColorBrush(Blend(socialChipBase, primary, 0.08));
        result["Launcher.Color.SocialChip.Pressed"] = new SolidColorBrush(Blend(socialChipBase, primary, 0.19));

        var error = MaterialColorMapper.ToAvaloniaColor(scheme.Error);
        var onError = MaterialColorMapper.ToAvaloniaColor(scheme.OnError);
        result["Launcher.Color.Error"] = new SolidColorBrush(error);
        result["Launcher.Color.Error.Hover"] = new SolidColorBrush(Blend(error, onError, 0.08));
        result["Launcher.Color.Error.Pressed"] = new SolidColorBrush(Blend(error, onError, 0.16));
        result["Launcher.Color.OnError"] = new SolidColorBrush(onError);

        // M3 scheme roles.
        var secondaryContainer = MaterialColorMapper.ToAvaloniaColor(scheme.SecondaryContainer);
        var onSecondaryContainer = MaterialColorMapper.ToAvaloniaColor(scheme.OnSecondaryContainer);
        var secondaryContainerHover = Blend(secondaryContainer, onSecondaryContainer, 0.08);
        var secondaryContainerPressed = Blend(secondaryContainer, onSecondaryContainer, 0.16);
        var containerFallback = MaterialColorMapper.ToAvaloniaColor(scheme.OnSurface);
        result["Launcher.Color.Secondary"] = MaterialColorMapper.ToBrush(scheme.Secondary);
        result["Launcher.Color.OnSecondary"] = MaterialColorMapper.ToBrush(scheme.OnSecondary);
        result["Launcher.Color.SecondaryContainer"] = new SolidColorBrush(secondaryContainer);
        result["Launcher.Color.OnSecondaryContainer"] = new SolidColorBrush(ReadableContainerForeground(onSecondaryContainer, secondaryContainer, containerFallback));
        result["Launcher.Color.OnSecondaryContainer.Hover"] = new SolidColorBrush(ReadableContainerForeground(onSecondaryContainer, secondaryContainerHover, containerFallback));
        result["Launcher.Color.OnSecondaryContainer.Pressed"] = new SolidColorBrush(ReadableContainerForeground(onSecondaryContainer, secondaryContainerPressed, containerFallback));
        result["Launcher.Color.SecondaryContainer.Hover"] = new SolidColorBrush(secondaryContainerHover);
        result["Launcher.Color.SecondaryContainer.Pressed"] = new SolidColorBrush(secondaryContainerPressed);
        result["Launcher.Color.Tertiary"] = MaterialColorMapper.ToBrush(scheme.Tertiary);
        result["Launcher.Color.OnTertiary"] = MaterialColorMapper.ToBrush(scheme.OnTertiary);
        result["Launcher.Color.TertiaryContainer"] = MaterialColorMapper.ToBrush(scheme.TertiaryContainer);
        result["Launcher.Color.OnTertiaryContainer"] = MaterialColorMapper.ToBrush(scheme.OnTertiaryContainer);
        result["Launcher.Color.PrimaryContainer"] = MaterialColorMapper.ToBrush(scheme.PrimaryContainer);
        result["Launcher.Color.OnPrimaryContainer"] = MaterialColorMapper.ToBrush(scheme.OnPrimaryContainer);

        var neutralScheme = seedFollowingNeutrals
            ? scheme
            : CreateScheme(
                Color.Parse(LauncherConstants.DefaultThemeColor),
                ThemeColorVariants.TonalSpot,
                isDark);
        var inverseSurface = MaterialColorMapper.ToAvaloniaColor(neutralScheme.InverseSurface);
        var inverseOnSurface = MaterialColorMapper.ToAvaloniaColor(neutralScheme.InverseOnSurface);
        var inversePrimary = ReadableContainerForeground(
            MaterialColorMapper.ToAvaloniaColor(scheme.InversePrimary),
            inverseSurface,
            inverseOnSurface);
        result["Launcher.Color.Surface"] = MaterialColorMapper.ToBrush(neutralScheme.Surface);
        result["Launcher.Color.OnSurface"] = MaterialColorMapper.ToBrush(neutralScheme.OnSurface);
        result["Launcher.Color.InverseSurface"] = new SolidColorBrush(inverseSurface);
        result["Launcher.Color.InverseOnSurface"] = new SolidColorBrush(inverseOnSurface);
        result["Launcher.Color.InversePrimary"] = new SolidColorBrush(inversePrimary);
        result["Launcher.Color.InversePrimary.Hover"] = new SolidColorBrush(Blend(inverseSurface, inversePrimary, 0.08));
        result["Launcher.Color.InversePrimary.Pressed"] = new SolidColorBrush(Blend(inverseSurface, inversePrimary, 0.12));
        result["Launcher.Color.InverseSurface.Hover"] = new SolidColorBrush(Blend(inverseSurface, inverseOnSurface, 0.08));
        result["Launcher.Color.InverseSurface.Pressed"] = new SolidColorBrush(Blend(inverseSurface, inverseOnSurface, 0.12));
        result["Launcher.Color.Outline"] = MaterialColorMapper.ToBrush(neutralScheme.Outline);

        // M3 dialogs share SurfaceContainerHigh across body, header and footer.
        // Close states layer OnSurface over this base. Reset all neutral overrides
        // when leaving seed-following mode, including text and input fields.
        if (seedFollowingNeutrals)
        {
            var container = MaterialColorMapper.ToAvaloniaColor(neutralScheme.SurfaceContainerHigh);
            var onSurface = MaterialColorMapper.ToAvaloniaColor(neutralScheme.OnSurface);
            result["Launcher.Color.SurfaceContainerLow"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainerLow);
            result["Launcher.Color.SurfaceContainer"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainer);
            result["Launcher.Color.SurfaceContainerHigh"] = new SolidColorBrush(container);
            result["Launcher.Color.SurfaceContainerHighest"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainerHighest);
            result["Launcher.Color.About.IdentityAction.Background"] = MaterialColorMapper.ToBrush(
                isDark ? neutralScheme.SurfaceContainerHighest : neutralScheme.SurfaceContainerLowest);
            result["Launcher.Color.Dialog.Background"] = new SolidColorBrush(container);
            result["Launcher.Color.Dialog.Footer"] = new SolidColorBrush(container);
            result["Launcher.Color.Dialog.Header"] = new SolidColorBrush(container);
            result["Launcher.Color.Dialog.Close.Hover"] = new SolidColorBrush(Blend(container, onSurface, 0.08));
            result["Launcher.Color.Dialog.Close.Pressed"] = new SolidColorBrush(Blend(container, onSurface, 0.12));
            result["Launcher.Text.Primary"] = MaterialColorMapper.ToBrush(neutralScheme.OnSurface);
            result["Launcher.Text.Secondary"] = MaterialColorMapper.ToBrush(neutralScheme.OnSurfaceVariant);
            result["Launcher.Text.Body"] = MaterialColorMapper.ToBrush(neutralScheme.OnSurfaceVariant);
            result["Launcher.Color.Field.Background"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainerHighest);
            result["Launcher.Color.Field.Border"] = MaterialColorMapper.ToBrush(neutralScheme.Outline);
            result["Launcher.Color.Button.Secondary.Background"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainerHighest);
        }
        else
        {
            foreach (var (key, light, dark) in DialogSurfaceDefaults)
            {
                result[key] = new SolidColorBrush(Color.Parse(isDark ? dark : light));
            }

            foreach (var (key, light, dark) in NeutralContentDefaults)
            {
                result[key] = new SolidColorBrush(Color.Parse(isDark ? dark : light));
            }
        }

        // Neutral OnSurface state layers (8% hover / 12% pressed) for list rows,
        // icon buttons, and interactive surfaces under both BrandBlue and SeedFollowing.
        var flatStateInk = result["Launcher.Text.Primary"].Color;
        result["Launcher.Color.Button.Flat.Hover"] = new SolidColorBrush(Color.FromArgb(0x14, flatStateInk.R, flatStateInk.G, flatStateInk.B));
        result["Launcher.Color.Button.Flat.Pressed"] = new SolidColorBrush(Color.FromArgb(0x1F, flatStateInk.R, flatStateInk.G, flatStateInk.B));

        // 标准次要操作在设置、向导和对话框中共用同一不透明表面。状态层使用
        // 中性前景预混，避免旧的透明 accent wash 在不同宿主上显出不同底色。
        var secondaryBackground = result["Launcher.Color.Button.Secondary.Background"].Color;
        var secondaryForeground = result["Launcher.Text.Primary"].Color;
        result["Launcher.Color.Button.Secondary.Hover"] = new SolidColorBrush(Blend(secondaryBackground, secondaryForeground, 0.08));
        result["Launcher.Color.Button.Secondary.Pressed"] = new SolidColorBrush(Blend(secondaryBackground, secondaryForeground, 0.16));

        // 焦点是独立于交互填充的标识。强调色在浅色种子或深色表面上可能不足
        // 3:1，此时使用同一中性方案的 OnSurface；实心按钮另用 OnPrimary/OnError。
        var focusColor = primary;
        foreach (var backgroundKey in new[]
                 {
                     "Launcher.Color.Dialog.Background", "Launcher.Color.Field.Background",
                     "Launcher.Color.Button.Secondary.Background", "Launcher.Color.Button.Secondary.Hover",
                     "Launcher.Color.Button.Secondary.Pressed"
                 })
        {
            if (CafeColorUtils.GetContrastRatio(focusColor, result[backgroundKey].Color) < 3)
            {
                focusColor = MaterialColorMapper.ToAvaloniaColor(neutralScheme.OnSurface);
                break;
            }
        }

        result["Launcher.Color.FocusRing"] = new SolidColorBrush(focusColor);

        // Settings selection retains the accent wash. Saturated Fidelity/Content
        // schemes may need a neutral foreground on the actually composited fill.
        var selectedWash = result["Launcher.Color.Primary.Soft"].Color;
        foreach (var (suffix, backgroundKey) in new[]
                 {
                     ("", "Launcher.Color.Dialog.Background"),
                     (".Hover", "Launcher.Color.Button.Secondary.Hover"),
                     (".Pressed", "Launcher.Color.Button.Secondary.Pressed")
                 })
        {
            var selectedFill = Blend(result[backgroundKey].Color, primary, selectedWash.A / 255d);
            result[$"Launcher.Color.Settings.Select.Selected.Foreground{suffix}"] = new SolidColorBrush(
                ReadableContainerForeground(primary, selectedFill, result["Launcher.Text.Primary"].Color));
        }

        // Segments appear on both settings dialogs and resource-panel cards.
        // Keep one foreground readable on the accent wash over either host.
        var segmentForeground = primary;
        foreach (var background in new[]
                 {
                     result["Launcher.Color.Dialog.Background"].Color,
                     Color.Parse(isDark ? "#FF202733" : "#FFFAFCFF")
                 })
        {
            segmentForeground = ReadableContainerForeground(segmentForeground,
                Blend(background, primary, selectedWash.A / 255d), result["Launcher.Text.Primary"].Color);
        }
        result["Launcher.Color.Segmented.Selected.Foreground"] = new SolidColorBrush(segmentForeground);

        return result;
    }

    /// <summary>
    /// Declared App.axaml dialog-surface defaults as (key, light, dark) rows.
    /// The Brand Blue strategy resets the dialog family to these values, and
    /// UiStyleContractTests asserts the XAML declarations against this table so
    /// the two cannot drift apart.
    /// </summary>
    internal static readonly (string Key, string Light, string Dark)[] DialogSurfaceDefaults =
    [
        ("Launcher.Color.Dialog.Background", "#FFFFFFFF", "#FF161C26"),
        ("Launcher.Color.Dialog.Header", "#FFF4F8FD", "#FF1B2430"),
        ("Launcher.Color.Dialog.Footer", "#FFFFFFFF", "#FF161C26"),
        ("Launcher.Color.Dialog.Close.Hover", "#FFEDF2F7", "#FF2A3547"),
        ("Launcher.Color.Dialog.Close.Pressed", "#FFDDE6F0", "#FF344156"),
    ];

    internal static readonly (string Key, string Light, string Dark)[] NeutralContentDefaults =
    [
        ("Launcher.Color.SurfaceContainerLow", "#FFF4F7FB", "#FF1D2430"),
        ("Launcher.Color.SurfaceContainer", "#FFEBF1FA", "#FF232C3B"),
        ("Launcher.Color.SurfaceContainerHigh", "#FFECF1FA", "#FF283242"),
        ("Launcher.Color.SurfaceContainerHighest", "#FFE9EFF9", "#FF303B4D"),
        ("Launcher.Color.About.IdentityAction.Background", "#FFFFFFFF", "#FF303744"),
        ("Launcher.Text.Primary", "#FF232A31", "#FFE8EEF6"),
        ("Launcher.Text.Secondary", "#FF646D79", "#FFA8B3C2"),
        ("Launcher.Text.Body", "#FF3F4954", "#FFC8D2DF"),
        ("Launcher.Color.Field.Background", "#FFF9FAFC", "#FF272E3A"),
        ("Launcher.Color.Field.Border", "#FF8290A5", "#FF7B89A0"),
        ("Launcher.Color.Button.Secondary.Background", "#FFEDF0F5", "#FF303744"),
    ];

    // Keep the scheme's on-container hue wherever it meets AA. State layers can
    // cross the threshold in Fidelity/Content; even OnSurface is insufficient for
    // some middle-tone fills, so compare black/white as the final readable pair.
    private static Color ReadableContainerForeground(Color preferred, Color background, Color onSurface)
    {
        if (CafeColorUtils.GetContrastRatio(preferred, background) >= 4.5)
        {
            return preferred;
        }

        if (CafeColorUtils.GetContrastRatio(onSurface, background) >= 4.5)
        {
            return onSurface;
        }

        return CafeColorUtils.GetContrastRatio(Colors.Black, background) > CafeColorUtils.GetContrastRatio(Colors.White, background)
            ? Colors.Black
            : Colors.White;
    }

    private static Color Blend(Color background, Color foreground, double opacity) =>
        Color.FromRgb(
            (byte)Math.Round(background.R + ((foreground.R - background.R) * opacity)),
            (byte)Math.Round(background.G + ((foreground.G - background.G) * opacity)),
            (byte)Math.Round(background.B + ((foreground.B - background.B) * opacity)));
}
