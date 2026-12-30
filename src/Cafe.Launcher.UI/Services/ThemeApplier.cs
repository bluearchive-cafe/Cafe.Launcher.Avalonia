using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 进程级主题应用器：全仓唯一在运行时改写 <c>Launcher.Color.*</c> 方案画刷与
/// <see cref="Application.RequestedThemeVariant"/> 的地方（设计令牌的静态声明在 App.axaml）。
/// </summary>
/// <remarks>
/// 与 <see cref="Features.Settings.SettingsAppearanceViewModel"/> 解耦：外观 ViewModel 只保留草稿、
/// 色板与预览状态，进程级「当前已落地的主题状态」由本类持有，使无头测试可直接验证方案落色与变体订阅，
/// 无需搭建完整窗口容器。主题变体订阅在首次 <see cref="ApplyThemeMode"/> 时延迟建立，因为构造期
/// <see cref="Application.Current"/> 可能尚未就绪。
/// 状态保存在 DI 单例实例中而非静态字段，既保持进程级语义，又便于对象图管理与测试隔离，避免缓存跨测试残留。
/// </remarks>
internal sealed class ThemeApplier : IDisposable
{
    private static readonly ThemeVariant[] ThemeVariants = [ThemeVariant.Light, ThemeVariant.Dark];

    private bool lastSchemeApplied;
    private string lastThemeMode = ThemeModes.System;
    private SchemeKey lastSchemeKey = new(
        Color.Parse(LauncherConstants.DefaultThemeColor),
        ThemeColorVariants.TonalSpot,
        IsDark: false,
        NeutralColorStrategies.BrandBlue);
    private IReadOnlyDictionary<string, SolidColorBrush>? lastRoleBrushes;
    private WeakReference<IResourceDictionary>? lastResourceTarget;
    private Application? themeApplication;

    internal int SchemeBuildCount { get; private set; }
    internal int BrushMutationCount { get; private set; }

    /// <summary>
    /// 应用主题模式（<see cref="ThemeModes"/>），并按新的明暗把上次落地的方案重刷一遍。
    /// </summary>
    public void ApplyThemeMode(string themeMode, bool reapplyScheme = true)
    {
        var themeVariant = themeMode switch
        {
            ThemeModes.Light => ThemeVariant.Light,
            ThemeModes.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };

        if (Application.Current is { } application)
        {
            EnsureThemeSubscription(application);
            lastThemeMode = themeMode;
            if (!Equals(application.RequestedThemeVariant, themeVariant))
            {
                application.RequestedThemeVariant = themeVariant;
            }

            // M3 方案角色依赖明暗模式：切换主题模式时自动重刷上次方案，
            // 使 primary/secondary/tertiary 及中性表面角色同步更新，无需重新选择配色。
            if (reapplyScheme && lastSchemeApplied)
            {
                ApplyScheme(
                    lastSchemeKey.Seed,
                    lastSchemeKey.Variant,
                    IsDarkTheme(themeMode),
                    lastSchemeKey.NeutralStrategy);
            }
        }
    }

    /// <summary>取系统强调色；不可得时回落到声明式默认主题色。</summary>
    public static Color GetSystemAccentColor()
    {
        if (Application.Current?.TryGetResource(
                "SystemAccentColor",
                ThemeVariant.Default,
                out var value) == true
            && value is Color color)
        {
            return color;
        }

        return Color.Parse(LauncherConstants.DefaultThemeColor);
    }

    /// <summary>
    /// 将由 <paramref name="seed"/> 派生的 M3 动态配色方案应用到 <c>Launcher.Color.*</c> 画刷键
    /// （画刷集合由 <see cref="MaterialSchemeGenerator.BuildRoleBrushes"/> 生成）。
    /// </summary>
    public void ApplyScheme(
        Color seed,
        string variant = ThemeColorVariants.TonalSpot,
        bool isDark = false,
        string neutralStrategy = NeutralColorStrategies.BrandBlue)
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        ApplyScheme(application.Resources, seed, variant, isDark, neutralStrategy);
    }

    internal void ApplyScheme(
        IResourceDictionary resources,
        Color seed,
        string variant = ThemeColorVariants.TonalSpot,
        bool isDark = false,
        string neutralStrategy = NeutralColorStrategies.BrandBlue)
    {
        var key = new SchemeKey(seed, variant, isDark, neutralStrategy);
        var sameTarget = lastResourceTarget is not null
            && lastResourceTarget.TryGetTarget(out var cachedTarget)
            && ReferenceEquals(cachedTarget, resources);

        IReadOnlyDictionary<string, SolidColorBrush> roleBrushes;
        if (lastSchemeApplied && lastRoleBrushes is not null && lastSchemeKey == key)
        {
            roleBrushes = lastRoleBrushes;
            if (sameTarget)
            {
                // 同参同目标：跳过 HCT 方案重建；仅在画刷被外部改写时补齐漂移，
                // 常规重复调用不触发任何 SolidColorBrush 写操作与 UI 重绘。
                foreach (var (brushKey, brush) in roleBrushes)
                {
                    if (SetBrush(resources, brushKey, brush))
                    {
                        BrushMutationCount++;
                    }
                }

                return;
            }
        }
        else
        {
            var scheme = MaterialSchemeGenerator.CreateScheme(seed, variant, isDark);
            roleBrushes = MaterialSchemeGenerator.BuildRoleBrushes(
                scheme,
                seedFollowingNeutrals: neutralStrategy == NeutralColorStrategies.SeedFollowing,
                isDark: isDark);
            SchemeBuildCount++;
        }

        foreach (var (brushKey, brush) in roleBrushes)
        {
            if (SetBrush(resources, brushKey, brush))
            {
                BrushMutationCount++;
            }
        }

        lastSchemeApplied = true;
        lastSchemeKey = key;
        lastRoleBrushes = roleBrushes;
        if (!sameTarget)
        {
            lastResourceTarget = new WeakReference<IResourceDictionary>(resources);
        }
    }

    /// <summary>判断给定主题模式在当前环境下最终解析为深色还是浅色。</summary>
    public static bool IsDarkTheme(string themeMode) =>
        themeMode == ThemeModes.Dark
        || (themeMode == ThemeModes.System
            && Application.Current is { } application
            && application.ActualThemeVariant == ThemeVariant.Dark);

    private void EnsureThemeSubscription(Application application)
    {
        if (ReferenceEquals(themeApplication, application))
        {
            return;
        }

        if (themeApplication is not null)
        {
            themeApplication.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        }

        themeApplication = application;
        themeApplication.ActualThemeVariantChanged += OnActualThemeVariantChanged;
    }

    private static bool SetBrush(IResourceDictionary resources, string key, SolidColorBrush source)
    {
        // 若根字典或分主题字典中已存在画刷，则原地修改属性，使 {DynamicResource} 订阅方立即感知变化。
        bool foundThemed = false;
        bool mutated = false;
        foreach (var variant in ThemeVariants)
        {
            if (resources.TryGetResource(key, variant, out var themed)
                && themed is SolidColorBrush themedBrush)
            {
                foundThemed = true;
                if (themedBrush.Color != source.Color)
                {
                    themedBrush.Color = source.Color;
                    mutated = true;
                }

                if (themedBrush.Opacity != source.Opacity)
                {
                    themedBrush.Opacity = source.Opacity;
                    mutated = true;
                }
            }
        }

        if (foundThemed)
        {
            return mutated;
        }

        if (resources.TryGetResource(
                key,
                ThemeVariant.Default,
                out var value)
            && value is SolidColorBrush brush)
        {
            // 生成的颜色已包含 Alpha 通道；若保留旧资源的 Opacity 会导致透明度二次相乘（如 Primary.Soft 几乎不可见）。
            if (brush.Color != source.Color)
            {
                brush.Color = source.Color;
                mutated = true;
            }

            if (brush.Opacity != source.Opacity)
            {
                brush.Opacity = source.Opacity;
                mutated = true;
            }

            return mutated;
        }

        resources[key] = new SolidColorBrush(source.Color, source.Opacity);
        return true;
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        if (lastThemeMode != ThemeModes.System || !lastSchemeApplied)
        {
            return;
        }

        ApplyScheme(
            lastSchemeKey.Seed,
            lastSchemeKey.Variant,
            IsDarkTheme(ThemeModes.System),
            lastSchemeKey.NeutralStrategy);
    }

    /// <summary>
    /// 退订系统变体事件。系统变体只在系统模式下驱动方案重刷，退订后本实例不再改写任何全局资源。
    /// </summary>
    public void Dispose()
    {
        if (themeApplication is not null)
        {
            themeApplication.ActualThemeVariantChanged -= OnActualThemeVariantChanged;
            themeApplication = null;
        }
    }

    private readonly record struct SchemeKey(
        Color Seed,
        string Variant,
        bool IsDark,
        string NeutralStrategy);
}
