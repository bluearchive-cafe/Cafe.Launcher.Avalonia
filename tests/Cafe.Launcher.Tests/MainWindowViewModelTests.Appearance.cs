using Avalonia.Media;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public partial class MainWindowViewModelTests
{
    [Fact]
    public async Task AppearancePreview_WhenDraftChanges_SeparatesBackgroundSelectionFromPresentationAndRestoresBoth()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        var previews = new List<AppearancePreview>();
        vm.Settings.PreviewAppearanceAsync = (_, preview, _) =>
        {
            previews.Add(preview);
            return Task.CompletedTask;
        };
        var draft = vm.Settings.Editor.Current;
        draft.EnableHttp2 = !draft.EnableHttp2;
        Assert.Empty(previews);
        draft.BackgroundVideoMuted = !draft.BackgroundVideoMuted;
        draft.CustomBackgroundPath = "wallpaper.png";
        draft.ThemeMode = ThemeModes.Dark;
        await vm.Settings.DiscardChangesAsync();

        Assert.Equal(
            [
                new AppearancePreview(false, true, false),
                new AppearancePreview(false, true, true),
                new AppearancePreview(true, false, false),
                AppearancePreview.Restore
            ], previews);
    }

    [Fact]
    public async Task AppearancePreview_WhenSettingChangesAgain_CancelsPreviousPreview()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        var (firstStarted, firstCanceled) = (AppearanceTcs(), AppearanceTcs());
        string? appliedPath = null;
        vm.Settings.PreviewAppearanceAsync = async (settings, preview, ct) =>
        {
            if (!preview.ReloadBackground) { return; }
            if (settings.CustomBackgroundPath == "first")
            {
                firstStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { firstCanceled.TrySetResult(); throw; }
            }

            appliedPath = settings.CustomBackgroundPath;
        };

        vm.Settings.Editor.Current.CustomBackgroundPath = "first";
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        vm.Settings.Editor.Current.CustomBackgroundPath = "second";
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));

        await firstCanceled.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("second", appliedPath);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenAppearancePreviewIsRunning_WaitsForCurrentPreview()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        await vm.InitializeAsync();
        var (previewStarted, releasePreview) = (AppearanceTcs(), AppearanceTcs());
        vm.Settings.PreviewAppearanceAsync = async (_, _, ct) =>
        {
            previewStarted.TrySetResult();
            await releasePreview.Task.WaitAsync(ct);
        };

        vm.Settings.Editor.Current.CustomBackgroundPath = "pending-wallpaper";
        await previewStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var saveTask = vm.Settings.SaveSettingsCommand.ExecuteAsync(null);
        try
        {
            await TestWait.HoldsForAsync(TimeSpan.FromMilliseconds(100), () => !saveTask.IsCompleted,
                "Save stayed pending while appearance preview was running");
            Assert.False(saveTask.IsCompleted);
        }
        finally { releasePreview.TrySetResult(); }

        await saveTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenPreviewNeverSettles_CompletesAfterSettleTimeout()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        await vm.InitializeAsync();
        var originalTimeout = SettingsViewModel.AppearancePreviewSettleTimeout;
        SettingsViewModel.AppearancePreviewSettleTimeout = TimeSpan.FromMilliseconds(50);
        var releasePreview = AppearanceTcs();
        vm.Settings.PreviewAppearanceAsync = (_, _, ct) => releasePreview.Task.WaitAsync(ct);

        try
        {
            vm.Settings.Editor.Current.CustomBackgroundPath = "stuck-preview";
            await vm.Settings.SaveSettingsCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            SettingsViewModel.AppearancePreviewSettleTimeout = originalTimeout;
            releasePreview.TrySetResult();
        }
    }

    [Fact]
    public async Task BackgroundPresentationSettings_ArePreviewedBeforeSave()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());

        vm.Settings.Editor.Current.BackgroundFit = BackgroundFits.Uniform;
        vm.Settings.Appearance.SelectedBackgroundFillColor = Color.FromArgb(0xFF, 0x12, 0x34, 0x56);
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(Stretch.Uniform, vm.Background.BackgroundStretch);
        var fill = Assert.IsType<SolidColorBrush>(vm.Background.BackgroundFillBrush);
        Assert.Equal(Color.FromArgb(0xFF, 0x12, 0x34, 0x56), fill.Color);
        Assert.True(vm.Settings.IsSettingsDirty);
    }

    [Fact]
    public void ExtractPaletteFromBgraBuffer_WhenBackgroundHasMultipleColors_ReturnsAtMostFiveColors()
    {
        var buffer = CreateStripedBgraBuffer(12, 6,
        [
            Color.FromRgb(0xD8, 0x20, 0x38), Color.FromRgb(0x20, 0x90, 0x40), Color.FromRgb(0x30, 0x50, 0xD8),
            Color.FromRgb(0xE0, 0xA0, 0x20), Color.FromRgb(0x90, 0x30, 0xB8), Color.FromRgb(0x20, 0xB8, 0xD8)
        ]);

        var palette = ThemeColorExtractionService.ExtractPaletteFromBgraBuffer(buffer, 12, 6, 12 * 4);

        Assert.InRange(palette.Count, 1, 5);
    }

    [Fact]
    public void ExtractPaletteFromBgraBuffer_WhenSaturatedAndGrayExist_PrioritizesSaturatedColor()
    {
        var buffer = CreateStripedBgraBuffer(8, 4, [Color.FromRgb(0x80, 0x80, 0x80), Color.FromRgb(0xD8, 0x20, 0x38)]);

        var palette = ThemeColorExtractionService.ExtractPaletteFromBgraBuffer(buffer, 8, 4, 8 * 4);

        Assert.NotEmpty(palette);
        Assert.True(palette[0].R > palette[0].G);
        Assert.True(palette[0].R > palette[0].B);
    }

    [Theory]
    [InlineData((byte)0x80, (byte)0x80, (byte)0x80, (byte)0xFF)]
    [InlineData((byte)0xD8, (byte)0x20, (byte)0x38, (byte)0x00)]
    public void ExtractPaletteFromBgraBuffer_WhenNoUsableOrTransparentColor_ReturnsEmpty(byte r, byte g, byte b, byte alpha)
    {
        var buffer = CreateStripedBgraBuffer(8, 8, [Color.FromArgb(alpha, r, g, b)]);

        Assert.Empty(ThemeColorExtractionService.ExtractPaletteFromBgraBuffer(buffer, 8, 8, 8 * 4));
    }

    [Fact]
    public void NormalizeAccentColorForUi_WhenColorIsPaleAndLowSaturation_IncreasesContrast()
    {
        var source = Color.FromRgb(0xC9, 0xCD, 0xD8);
        var normalized = ColorUtils.NormalizeAccentColorForUi(source);

        Assert.NotEqual(source, normalized);
        Assert.True(GetPerceivedSaturation(normalized) >= 0.22d);
        Assert.True(GetRelativeLuminance(normalized) < GetRelativeLuminance(source));
    }

    [Fact]
    public void NormalizeAccentColorForUi_WhenColorAlreadyHasStrongContrast_KeepsOriginalColor()
    {
        var source = Color.FromRgb(0x20, 0x50, 0xD8);
        Assert.Equal(source, ColorUtils.NormalizeAccentColorForUi(source));
    }

    [Fact]
    public async Task SelectedThemeColorPaletteIndex_WhenSettingsVisible_MarksSettingsDirtyAndUpdatesSelection()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Settings.Appearance.ThemeColorPaletteItems.Add(new() { Index = 0, ColorHex = "#FFD82038", Brush = new SolidColorBrush(Color.FromRgb(0xD8, 0x20, 0x38)) });
        vm.Settings.Appearance.ThemeColorPaletteItems.Add(new() { Index = 1, ColorHex = "#FF2050D8", Brush = new SolidColorBrush(Color.FromRgb(0x20, 0x50, 0xD8)) });
        vm.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.Wallpaper;
        vm.WindowChrome.IsSettingsVisible = true;
        vm.Settings.Editor.ApplySnapshot(vm.Settings.Editor.Current);

        vm.Settings.Appearance.SelectedThemeColorPaletteIndex = 1;

        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.False(vm.Settings.Appearance.ThemeColorPaletteItems[0].IsSelected);
        Assert.True(vm.Settings.Appearance.ThemeColorPaletteItems[1].IsSelected);
        var preview = Assert.IsType<SolidColorBrush>(vm.Settings.Appearance.ThemeColorPreviewBrush);
        Assert.Equal(ExpectedPrimary(Color.FromRgb(0x20, 0x50, 0xD8), ThemeColorVariants.TonalSpot), preview.Color);
    }

    [Fact]
    public void Load_WhenWallpaperPaletteHasSeeds_DisplaysGeneratedPrimaryColors()
    {
        using var appearance = CreateAppearance(new LauncherSettings
        {
            ThemeColorMode = ThemeColorModes.Wallpaper,
            ThemeMode = ThemeModes.Light,
            ThemeColorVariant = ThemeColorVariants.Expressive,
            ThemeColorPalette = ["#FFC3A58E"],
            SelectedThemeColorPaletteIndex = 0
        });

        var displayedBrush = Assert.IsType<SolidColorBrush>(Assert.Single(appearance.ThemeColorPaletteItems).Brush);
        Assert.Equal(ExpectedPrimary(Color.FromRgb(0xC3, 0xA5, 0x8E), ThemeColorVariants.Expressive), displayedBrush.Color);
    }

    [Fact]
    public void NeutralStrategy_TogglingSeedFollowing_ReflectsHintVisibility() // ADR-010
    {
        using var appearance = CreateAppearance(new LauncherSettings { NeutralColorStrategy = NeutralColorStrategies.BrandBlue }, out var editor);

        Assert.False(appearance.IsSeedFollowingNeutralStrategySelected);
        editor.Current.NeutralColorStrategy = NeutralColorStrategies.SeedFollowing;
        Assert.True(appearance.IsSeedFollowingNeutralStrategySelected);
        editor.Current.NeutralColorStrategy = NeutralColorStrategies.BrandBlue;
        Assert.False(appearance.IsSeedFollowingNeutralStrategySelected);
    }

    [Fact]
    public void ThemeColorMode_SwitchingAwayFromWallpaper_HidesExtractionAlgorithmOption()
    {
        using var appearance = CreateAppearance(new LauncherSettings { ThemeColorMode = ThemeColorModes.Wallpaper }, out var editor);

        Assert.True(appearance.IsWallpaperThemeColorSelected);
        editor.Current.ThemeColorMode = ThemeColorModes.Default;
        Assert.False(appearance.IsWallpaperThemeColorSelected);
        editor.Current.ThemeColorMode = ThemeColorModes.Wallpaper;
        Assert.True(appearance.IsWallpaperThemeColorSelected);
    }

    private static TaskCompletionSource AppearanceTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Color ExpectedPrimary(Color seed, string variant) =>
        MaterialColorMapper.ToAvaloniaColor(MaterialSchemeGenerator.CreateScheme(seed, variant, isDark: false).Primary);

    private static SettingsAppearanceViewModel CreateAppearance(LauncherSettings settings) =>
        CreateAppearance(settings, out _);

    private static SettingsAppearanceViewModel CreateAppearance(
        LauncherSettings settings, out SettingsEditor editor)
    {
        editor = new SettingsEditor();
        editor.ApplySnapshot(settings);
        var appearance = new SettingsAppearanceViewModel(editor, new ThemeApplier());
        appearance.Load(settings);
        return appearance;
    }

    private static byte[] CreateStripedBgraBuffer(int width, int height, IReadOnlyList<Color> colors)
    {
        var buffer = new byte[width * 4 * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var c = colors[Math.Min(colors.Count - 1, x * colors.Count / width)];
                var o = (y * width + x) * 4;
                (buffer[o], buffer[o + 1], buffer[o + 2], buffer[o + 3]) = (c.B, c.G, c.R, c.A);
            }
        }

        return buffer;
    }

    private static double GetPerceivedSaturation(Color color)
    {
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        return max == 0 ? 0 : 1d - (Math.Min(color.R, Math.Min(color.G, color.B)) / (double)max);
    }

    private static double GetRelativeLuminance(Color color)
    {
        static double Lin(byte ch) => (ch / 255d) is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return (0.2126 * Lin(color.R)) + (0.7152 * Lin(color.G)) + (0.0722 * Lin(color.B));
    }
}
