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
/// M3 动态配色方案生成器。直接调用 <c>MaterialColorUtilities</c> 核心库
/// （采用 Spec2021 规范与 Phone 平台预设），并将方案角色映射到 UI 使用的
/// <c>Launcher.Color.*</c> 画刷键。
/// </summary>
internal static class MaterialSchemeGenerator
{
    /// <summary>
    /// 根据种子色、变体与明暗模式创建 M3 <see cref="DynamicScheme"/>。
    /// 支持八种内置变体，遇到未知代码时回退到 TonalSpot（设置通常在到达此处前已归一化）。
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
    /// 将方案角色映射到 <c>Launcher.Color.*</c> 画刷键。输出集合覆盖强调色族、
    /// 状态层/焦点环派生色以及 M3 secondary/tertiary 角色族；"Info" 保持固定业务色
    /// 且永不覆写（包括 Info.Background，始终保留其静态浅/深色值而不随强调色染色）。
    /// 中性角色与整组对话框表面键（<c>Dialog.Background/Header/Footer/Close.Hover/Close.Pressed</c>）
    /// 在所有中性策略下都会完整写入，避免切换「跟随种子色」后残留旧的原地画刷覆写：
    /// BrandBlue 策略将其重置为 App.axaml 声明的默认值（<see cref="DialogSurfaceDefaults"/>），
    /// SeedFollowing 策略则按方案的中性表面色阶着色。
    /// </summary>
    public static IReadOnlyDictionary<string, SolidColorBrush> BuildRoleBrushes(
        DynamicScheme scheme,
        bool seedFollowingNeutrals,
        bool isDark = false)
    {
        var result = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
        var primary = MaterialColorMapper.ToAvaloniaColor(scheme.Primary);

        // 强调色族与派生状态色：按 M3 状态层规格向 OnPrimary 预混（8% hover / 12% pressed）。
        var onPrimary = CafeColorUtils.GetReadableOnAccentColor(primary);
        result["Launcher.Color.Primary"] = new SolidColorBrush(primary);
        result["Launcher.Color.Primary.Hover"] = new SolidColorBrush(Blend(primary, onPrimary, 0.08));
        result["Launcher.Color.Primary.Pressed"] = new SolidColorBrush(Blend(primary, onPrimary, 0.12));
        result["Launcher.Color.Primary.Soft"] = new SolidColorBrush(Color.FromArgb(0x24, primary.R, primary.G, primary.B));
        result["Launcher.Color.Primary.Border"] = new SolidColorBrush(Color.FromArgb(0x80, primary.R, primary.G, primary.B));
        result["Launcher.Color.OnPrimary"] = new SolidColorBrush(onPrimary);
        // 轮播图当前指示点是叠在图片上的固定装饰色，而非动态强调色角色，跨主题与种子色始终保持白色。
        result["Launcher.Color.Carousel.Dot.Active"] = new SolidColorBrush(Colors.White);

        var error = MaterialColorMapper.ToAvaloniaColor(scheme.Error);
        var onError = MaterialColorMapper.ToAvaloniaColor(scheme.OnError);
        result["Launcher.Color.Error"] = new SolidColorBrush(error);
        result["Launcher.Color.Error.Hover"] = new SolidColorBrush(Blend(error, onError, 0.08));
        result["Launcher.Color.Error.Pressed"] = new SolidColorBrush(Blend(error, onError, 0.16));
        result["Launcher.Color.OnError"] = new SolidColorBrush(onError);

        // M3 方案角色。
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
        // 状态层会缩小前景和背景的亮度差，以最深的按下层校验文字对比度。
        if (CafeColorUtils.GetContrastRatio(inversePrimary, Blend(inverseSurface, inversePrimary, 0.12)) < 4.5)
            inversePrimary = inverseOnSurface;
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

        // M3 对话框的正文、头部和底部共用 SurfaceContainerHigh，关闭按钮状态层在此基础上叠加 OnSurface。
        // 离开跟随种子色模式时必须重置全部中性覆写（含文本与输入框）。
        if (seedFollowingNeutrals)
        {
            var container = MaterialColorMapper.ToAvaloniaColor(neutralScheme.SurfaceContainerHigh);
            var surfaceLow = MaterialColorMapper.ToAvaloniaColor(neutralScheme.SurfaceContainerLow);
            var surface = MaterialColorMapper.ToAvaloniaColor(neutralScheme.Surface);
            var onSurface = MaterialColorMapper.ToAvaloniaColor(neutralScheme.OnSurface);
            result["Launcher.Color.SurfaceContainerLow"] = new SolidColorBrush(surfaceLow);
            result["Launcher.Color.SurfaceContainer"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainer);
            result["Launcher.Color.SurfaceContainerHigh"] = new SolidColorBrush(container);
            result["Launcher.Color.SurfaceContainerHighest"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainerHighest);
            result["Launcher.Color.Panel.Background"] = new SolidColorBrush(
                Color.FromArgb(isDark ? (byte)0xE8 : (byte)0xEA, surfaceLow.R, surfaceLow.G, surfaceLow.B));
            result["Launcher.Color.Panel.Bottom.Background"] = new SolidColorBrush(
                Color.FromArgb(0xF2, surface.R, surface.G, surface.B));
            result["Launcher.Color.Card.Background"] = new SolidColorBrush(surfaceLow);
            result["Launcher.Color.Card.Border"] = MaterialColorMapper.ToBrush(neutralScheme.OutlineVariant);
            result["Launcher.Color.Content.Row"] = MaterialColorMapper.ToBrush(neutralScheme.SurfaceContainer);
            result["Launcher.Color.Dialog.Section.Divider"] = MaterialColorMapper.ToBrush(neutralScheme.OutlineVariant);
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

        // 社交链接芯片直接悬浮在壁纸之上，半透明状态层会透出背景，因此将状态层预混到当前中性策略的 Content.Row 底色上。
        var socialChipBase = result["Launcher.Color.Content.Row"].Color;
        result["Launcher.Color.SocialChip.Hover"] = new SolidColorBrush(Blend(socialChipBase, primary, 0.08));
        result["Launcher.Color.SocialChip.Pressed"] = new SolidColorBrush(Blend(socialChipBase, primary, 0.19));

        // 在 BrandBlue 与 SeedFollowing 两种策略下，列表行、图标按钮和可交互表面统一使用中性 OnSurface 状态层（8% hover / 12% pressed）。
        var flatStateInk = result["Launcher.Text.Primary"].Color;
        result["Launcher.Color.Button.Flat.Hover"] = new SolidColorBrush(Color.FromArgb(0x14, flatStateInk.R, flatStateInk.G, flatStateInk.B));
        result["Launcher.Color.Button.Flat.Pressed"] = new SolidColorBrush(Color.FromArgb(0x1F, flatStateInk.R, flatStateInk.G, flatStateInk.B));

        // M3 禁用态统一取中性 OnSurface：内容与选中容器 38%、填充容器与描边 12%、字段容器 4%，
        // 不随强调色着色，避免整控件降透明时 Primary/SecondaryContainer 的色相透出。
        result["Launcher.Color.Disabled.Content"] = new SolidColorBrush(Color.FromArgb(0x61, flatStateInk.R, flatStateInk.G, flatStateInk.B));
        result["Launcher.Color.Disabled.Container"] = new SolidColorBrush(Color.FromArgb(0x1F, flatStateInk.R, flatStateInk.G, flatStateInk.B));
        result["Launcher.Color.Disabled.Surface"] = new SolidColorBrush(Color.FromArgb(0x0A, flatStateInk.R, flatStateInk.G, flatStateInk.B));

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

        // 设置选中项保留强调色浅底；高饱和度的 Fidelity/Content 方案在实际合成底色上可能需要回退到中性前景色。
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

        // 分段控件同时出现在设置对话框与资源面板卡片上，需保证同一前景色在两种宿主底色叠加强调色浅底后都具备可读性。
        var segmentForeground = primary;
        foreach (var background in new[]
                 {
                     result["Launcher.Color.Dialog.Background"].Color,
                     result["Launcher.Color.Card.Background"].Color
                 })
        {
            segmentForeground = ReadableContainerForeground(segmentForeground,
                Blend(background, primary, selectedWash.A / 255d), result["Launcher.Text.Primary"].Color);
        }
        result["Launcher.Color.Segmented.Selected.Foreground"] = new SolidColorBrush(segmentForeground);

        return result;
    }

    /// <summary>
    /// 与 App.axaml 声明保持一致的对话框表面默认值表（键、浅色、深色）。
    /// BrandBlue 策略会将对话框画刷族重置为这些值，并由契约测试校验与 XAML 声明同步。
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
        ("Launcher.Color.SurfaceContainerLow", "#FFF7FAFD", "#FF1D2430"),
        ("Launcher.Color.SurfaceContainer", "#FFF2F6FC", "#FF232C3B"),
        ("Launcher.Color.SurfaceContainerHigh", "#FFEDF2FA", "#FF283242"),
        ("Launcher.Color.SurfaceContainerHighest", "#FFE8EFF9", "#FF303B4D"),
        ("Launcher.Color.Panel.Background", "#EAF6FAFE", "#E819202A"),
        ("Launcher.Color.Panel.Bottom.Background", "#F2F8FBFF", "#F219202A"),
        ("Launcher.Color.Card.Background", "#FFFAFCFF", "#FF202733"),
        ("Launcher.Color.Card.Border", "#FFD6E2EE", "#FF344150"),
        ("Launcher.Color.Content.Row", "#FFF1F5F9", "#FF202833"),
        ("Launcher.Color.Dialog.Section.Divider", "#FFE0E3EB", "#FF2C3844"),
        ("Launcher.Color.About.IdentityAction.Background", "#FFFFFFFF", "#FF303744"),
        ("Launcher.Text.Primary", "#FF232A31", "#FFE8EEF6"),
        ("Launcher.Text.Secondary", "#FF646D79", "#FFA8B3C2"),
        ("Launcher.Text.Body", "#FF3F4954", "#FFC8D2DF"),
        ("Launcher.Color.Field.Background", "#FFF9FAFC", "#FF272E3A"),
        ("Launcher.Color.Field.Border", "#FF8290A5", "#FF7B89A0"),
        ("Launcher.Color.Button.Secondary.Background", "#FFEDF0F5", "#FF303744"),
    ];

    // 只要方案的 on-container 色满足 AA 对比度就优先保留；在 Fidelity/Content 方案中状态层可能跌破阈值，
    // 部分中间色调填充连 OnSurface 也不足，此时在纯黑与纯白之间择优。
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
