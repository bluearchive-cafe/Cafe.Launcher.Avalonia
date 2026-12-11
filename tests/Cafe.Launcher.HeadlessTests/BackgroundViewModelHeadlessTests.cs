using Avalonia.Platform;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

/// <summary>
/// 大尺寸自定义背景图回归：背景 ViewModel 必须按窗口目标尺寸加载，且仅在窗口显著
/// 扩大后重解码，避免原图持续缩采样导致卡顿或已解码图片被过度放大导致模糊。
/// </summary>
public sealed class BackgroundViewModelHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(ThemeColorModes.Default)]
    [InlineData(ThemeColorModes.Custom)]
    public async Task UpdateBackgroundImageAsync_UnselectedWallpaperSource_RefreshesDotWithoutChangingThemeOrDraft(string source)
    {
        using var context = HeadlessTestHost.CreateContext();
        var main = context.Provider.GetRequiredService<MainWindowViewModel>();
        var settings = new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Custom, ThemeColorMode = source,
            ThemeMode = ThemeModes.Light, CustomThemeColor = "#FF9400D3"
        };
        var red = WriteWallpaper(context, "red.png", Brushes.Red, 64, 64);
        var blue = WriteWallpaper(context, "blue.png", Brushes.Blue, 64, 64);
        Color? previous = null;
        foreach (var path in new[] { red, blue })
        {
            settings.CustomBackgroundPath = path;
            main.Settings.ApplyLauncherSettings(settings);
            await context.ViewModel.UpdateBackgroundImageAsync(settings, null, CancellationToken.None);
            var appearance = main.Settings.Appearance;
            await appearance.PendingThemeRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            var option = main.Settings.Options.ThemeColor.Single(item => item.Code == ThemeColorModes.Wallpaper);
            var actual = Assert.IsType<SolidColorBrush>(option.PreviewBrush).Color;
            var seed = Color.Parse(Assert.Single(appearance.GetThemeColorPaletteHexes()));
            var expected = MaterialColorMapper.ToAvaloniaColor(MaterialSchemeGenerator.CreateScheme(seed, settings.ThemeColorVariant, isDark: false).Primary);
            Assert.Equal(expected, actual);
            if (previous is { } prev) Assert.NotEqual(prev, actual);
            previous = actual;
            Assert.Equal(source, main.Settings.Editor.Current.ThemeColorMode);
            Assert.False(main.Settings.IsSettingsDirty);
            Assert.Empty(main.Settings.Editor.Current.ThemeColorPalette);
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WithProductionComposition_UsesWindowSizeAndReloadsAfterResize()
    {
        using var context = HeadlessTestHost.CreateContext();
        var metrics = context.Provider.GetRequiredService<WindowMetricsService>();
        var window = new Window { Width = 1300, Height = 700 };
        var path = WriteWallpaper(context, "window-sized-wallpaper.png", Brushes.DarkSlateBlue, 3200, 1800);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            metrics.Attach(window);
            await context.ViewModel.UpdateBackgroundImageAsync(CustomSettings(path), snapshot: null, CancellationToken.None);
            var initial = Assert.IsType<Bitmap>(context.ViewModel.BackgroundImageSource);
            Assert.Equal(BackgroundImageDecoder.GetTargetBox(metrics.GetPhysicalClientSize()).Width, initial.PixelSize.Width);

            window.Width = 2400;
            window.Height = 1300;
            Dispatcher.UIThread.RunJobs();
            await HeadlessTestHost.WaitUntilAsync(
                () => !ReferenceEquals(initial, context.ViewModel.BackgroundImageSource),
                TimeSpan.FromSeconds(5), "The production background should reload after its window grows.");
            var resized = Assert.IsType<Bitmap>(context.ViewModel.BackgroundImageSource);
            Assert.Equal(BackgroundImageDecoder.GetTargetBox(metrics.GetPhysicalClientSize()).Width, resized.PixelSize.Width);
        }
        finally { metrics.Detach(window); window.Close(); }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenMetricsProvideSmallerTarget_DecodesToInjectedTarget()
    {
        using var context = HeadlessTestHost.CreateContext();
        var path = WriteWallpaper(context, "large-wallpaper.png");
        using var vm = CreateViewModel(context, new FixedWindowMetrics(new PixelSize(1300, 754)), defaultLoader: true);
        await vm.UpdateBackgroundImageAsync(CustomSettings(path), snapshot: null, CancellationToken.None);

        var decoded = Assert.IsType<Bitmap>(vm.BackgroundImageSource);
        AssertCovers(decoded, 1300, 754);
        Assert.True(decoded.PixelSize.Width <= BackgroundImageDecoder.MaxDecodeSidePixels);
        Assert.True(decoded.PixelSize.Height <= BackgroundImageDecoder.MaxDecodeSidePixels);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowGrowsAfterLoad_ReloadsAtLargerTarget()
    {
        using var _ = FastResizeDebounce();
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
        using var vm = CreateViewModel(context, metrics);
        await vm.UpdateBackgroundImageAsync(CustomSettings(WriteWallpaper(context, "grow.png")), null, CancellationToken.None);
        var initial = Assert.IsType<Bitmap>(vm.BackgroundImageSource);
        var initialHeight = initial.PixelSize.Height;
        AssertCovers(initial, 1300, 754);

        metrics.ResizeTo(new PixelSize(2600, 1500));
        await WaitUntilAsync(() => vm.BackgroundImageSource is Bitmap r && r.PixelSize.Height > initialHeight, TimeSpan.FromSeconds(5));
        AssertCovers((Bitmap)vm.BackgroundImageSource!, 2600, 1500);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowShrinksAfterLoad_DoesNotReload()
    {
        using var _ = FastResizeDebounce();
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
        using var vm = CreateViewModel(context, metrics);
        await vm.UpdateBackgroundImageAsync(CustomSettings(WriteWallpaper(context, "shrink.png")), null, CancellationToken.None);
        var initial = Assert.IsType<Bitmap>(vm.BackgroundImageSource);

        metrics.ResizeTo(new PixelSize(1000, 600));
        await TestWait.HoldsForAsync(TimeSpan.FromMilliseconds(500), () => ReferenceEquals(initial, vm.BackgroundImageSource),
            "Background image stayed unchanged when window shrank",
            tickAsync: static async () => { await Dispatcher.UIThread.InvokeAsync(static () => { }); await Task.Delay(TestWait.PollInterval); });
        Assert.Same(initial, vm.BackgroundImageSource);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowGrowsInHeightOnly_ReloadsAtLargerTarget()
    {
        using var _ = FastResizeDebounce();
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(1300, 400));
        using var vm = CreateViewModel(context, metrics);
        await vm.UpdateBackgroundImageAsync(CustomSettings(WriteWallpaper(context, "grow-height.png")), null, CancellationToken.None);
        var initialWidth = Assert.IsType<Bitmap>(vm.BackgroundImageSource).PixelSize.Width;
        Assert.Equal(1625, initialWidth);

        metrics.ResizeTo(new PixelSize(1300, 1500));
        await WaitUntilAsync(() => vm.BackgroundImageSource is Bitmap r && r.PixelSize.Width > initialWidth, TimeSpan.FromSeconds(5));
        AssertCovers((Bitmap)vm.BackgroundImageSource!, 1300, 1500);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenAspectFlipsAtEqualArea_ReloadsAtLargerTarget()
    {
        using var _ = FastResizeDebounce();
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(1300, 2000));
        using var vm = CreateViewModel(context, metrics);
        await vm.UpdateBackgroundImageAsync(CustomSettings(WriteWallpaper(context, "aspect-flip.png")), null, CancellationToken.None);
        var initial = Assert.IsType<Bitmap>(vm.BackgroundImageSource);

        metrics.ResizeTo(new PixelSize(2000, 1300));
        await WaitUntilAsync(() => !ReferenceEquals(vm.BackgroundImageSource, initial), TimeSpan.FromSeconds(5));
        AssertCovers((Bitmap)vm.BackgroundImageSource!, 2000, 1300);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowShrinksBeforeDecodeFinishes_DecodesAtRequestedTarget()
    {
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(2600, 1500));
        var path = WriteWallpaper(context, "shrink-midflight.png");
        var decodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestedTargets = new List<PixelSize>();
        using var vm = CreateViewModel(context, metrics, imageLoader: (p, target) =>
        {
            lock (requestedTargets) requestedTargets.Add(target);
            decodeStarted.TrySetResult();
            Assert.True(releaseDecode.Task.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release decode.");
            return BackgroundImageDecoder.Decode(p, target);
        });
        try
        {
            var load = vm.UpdateBackgroundImageAsync(CustomSettings(path), null, CancellationToken.None);
            await decodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            metrics.ResizeTo(new PixelSize(1300, 754));
            releaseDecode.TrySetResult();
            await load;

            PixelSize requested;
            lock (requestedTargets) requested = Assert.Single(requestedTargets);
            Assert.Equal(new PixelSize(2600, 1500), requested);
            AssertCovers(Assert.IsType<Bitmap>(vm.BackgroundImageSource), 2600, 1500);
        }
        finally { releaseDecode.TrySetResult(); }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenFolderWallpaperReloadsForResize_ReusesResolvedImage()
    {
        using var _ = FastResizeDebounce();
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
        var folder = Path.Combine(context.Directory.Path, "wallpapers");
        Directory.CreateDirectory(folder);
        HeadlessTestHost.WriteSolidPng(Path.Combine(folder, "first.png"), Brushes.DarkSlateBlue, 3000, 1600);
        HeadlessTestHost.WriteSolidPng(Path.Combine(folder, "second.png"), Brushes.IndianRed, 3000, 1600);
        var loadedPaths = new List<string>();
        using var vm = CreateViewModel(context, metrics, imageLoader: (p, target) =>
        {
            lock (loadedPaths) loadedPaths.Add(p);
            return BackgroundImageDecoder.Decode(p, target);
        });

        var settings = CustomSettings(folder);
        await vm.UpdateBackgroundImageAsync(settings, null, CancellationToken.None);
        var selectedPath = vm.CurrentBackgroundFilePath;
        metrics.ResizeTo(new PixelSize(2600, 1500));
        await WaitUntilAsync(() => { lock (loadedPaths) return loadedPaths.Count >= 2; }, TimeSpan.FromSeconds(5));

        string[] paths;
        lock (loadedPaths) paths = loadedPaths.ToArray();
        Assert.Equal(paths[0], paths[1]);
        Assert.Equal(selectedPath, vm.CurrentBackgroundFilePath);
        Assert.Equal(folder, settings.CustomBackgroundPath);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateBackgroundImageAsync_WhenOlderDecodeFinishesLast_DoesNotReplaceNewerWallpaper(bool fromFolder)
    {
        using var context = HeadlessTestHost.CreateContext();
        var firstFolder = context.Directory.Sub("first-wallpapers");
        Directory.CreateDirectory(firstFolder);
        var firstPath = Path.Combine(firstFolder, "first-wallpaper.png");
        var secondPath = WriteWallpaper(context, "second-wallpaper.png", Brushes.IndianRed, 320, 200);
        HeadlessTestHost.WriteSolidPng(firstPath, Brushes.DarkSlateBlue, 320, 200);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseFirst = new ManualResetEventSlim(false);
        Bitmap? secondBitmap = null;
        using var vm = CreateViewModel(context, null, imageLoader: (p, target) =>
        {
            if (string.Equals(p, firstPath, StringComparison.Ordinal))
            {
                firstStarted.TrySetResult();
                Assert.True(releaseFirst.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release first decode.");
            }
            var bitmap = BackgroundImageDecoder.Decode(p, target);
            if (string.Equals(p, secondPath, StringComparison.Ordinal)) secondBitmap = bitmap;
            return bitmap;
        });
        try
        {
            var firstSettings = CustomSettings(fromFolder ? firstFolder : firstPath);
            var secondSettings = CustomSettings(secondPath);
            var firstLoad = vm.UpdateBackgroundImageAsync(firstSettings, null, CancellationToken.None);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await vm.UpdateBackgroundImageAsync(secondSettings, null, CancellationToken.None);
            releaseFirst.Set();
            await firstLoad;

            Assert.Same(secondBitmap, vm.BackgroundImageSource);
            Assert.Equal(secondPath, vm.CurrentBackgroundFilePath);
            Assert.True(vm.IsCurrentBackgroundSelection(secondSettings));
        }
        finally { releaseFirst.Set(); }
    }

    [AvaloniaFact]
    public void Constructor_WhenDecemberEighthEasterEggActive_LoadsEasterEggBundledAsset()
    {
        var clockCalls = 0;
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment { GetLocalNow = () => { clockCalls++; return new DateTime(2026, 12, 8); } }));

        var vm = context.Provider.GetRequiredService<BackgroundViewModel>();
        var shell = context.Provider.GetRequiredService<ShellViewModel>();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.Equal(1, clockCalls);
        Assert.Equal(BundledAssetSize("launcher-background-1208.png"), Assert.IsType<Bitmap>(vm.BackgroundImageSource).PixelSize);
    }

    [AvaloniaFact]
    public async Task RefreshBundledBackgroundAsync_OnDateTransition_SwapsBundledAssetWithoutOverridingCustomWallpaper()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment { GetLocalNow = () => now }));
        var shell = context.Provider.GetRequiredService<ShellViewModel>();
        var background = context.Provider.GetRequiredService<BackgroundViewModel>();
        var regularSize = BundledAssetSize("launcher-background.png");
        var eggSize = BundledAssetSize("launcher-background-1208.png");

        Assert.Equal(regularSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        Assert.Equal(eggSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        now = new DateTime(2026, 12, 11, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        Assert.Equal(regularSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        var customPath = WriteWallpaper(context, "custom.png", Brushes.CadetBlue, 64, 48);
        var customSettings = new LauncherSettings { BackgroundSource = BackgroundSources.Custom, CustomBackgroundPath = customPath };
        await background.UpdateBackgroundImageAsync(customSettings, null, CancellationToken.None);
        var customDisplayed = Assert.IsType<Bitmap>(background.BackgroundImageSource);
        Assert.Equal(customPath, background.CurrentBackgroundFilePath);
        Assert.NotEqual(eggSize, customDisplayed.PixelSize);

        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(customSettings, CancellationToken.None);
        Assert.Same(customDisplayed, background.BackgroundImageSource);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_ColdStartOnDecemberEighthWithPersistedWallpaperPalette_RefreshesPaletteFromEasterEggWallpaper()
    {
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment { GetLocalNow = static () => new DateTime(2026, 12, 8, 9, 0, 0) }));
        var main = context.Provider.GetRequiredService<MainWindowViewModel>();
        var persisted = new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Bundled,
            ThemeColorMode = ThemeColorModes.Wallpaper,
            ThemeColorPalette = ["#FF010203"],
            SelectedThemeColorPaletteIndex = 0
        };
        main.Settings.ApplyLauncherSettings(persisted);

        await main.Background.UpdateBackgroundImageAsync(persisted, null, CancellationToken.None);
        await main.Settings.Appearance.PendingThemeRefresh.WaitAsync(TimeSpan.FromSeconds(5));

        var hexes = main.Settings.Appearance.GetThemeColorPaletteHexes();
        Assert.NotEmpty(hexes);
        Assert.DoesNotContain("#FF010203", hexes, StringComparer.OrdinalIgnoreCase);
        Assert.False(main.Settings.IsSettingsDirty);
    }

    private static string WriteWallpaper(LauncherHeadlessContext context, string name, IBrush? brush = null, int width = 3000, int height = 1600)
    {
        var path = Path.Combine(context.Directory.Path, name);
        HeadlessTestHost.WriteSolidPng(path, brush ?? Brushes.DarkSlateBlue, width, height);
        return path;
    }

    private static void AssertCovers(Bitmap bitmap, int width, int height)
    {
        Assert.True(bitmap.PixelSize.Width >= width, $"Width {bitmap.PixelSize.Width} does not cover {width}.");
        Assert.True(bitmap.PixelSize.Height >= height, $"Height {bitmap.PixelSize.Height} does not cover {height}.");
    }

    private static PixelSize BundledAssetSize(string fileName)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://Cafe.Launcher.UI/Assets/{fileName}"));
        using var bitmap = new Bitmap(stream);
        return bitmap.PixelSize;
    }

    private static Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout) =>
        TestWait.UntilAsync(condition, timeout, "Background load state did not settle.");

    private static LauncherSettings CustomSettings(string path) => new()
    {
        BackgroundSource = BackgroundSources.Custom, CustomBackgroundPath = path, ThemeColorMode = ThemeColorModes.Default
    };

    private static BackgroundViewModel CreateViewModel(
        LauncherHeadlessContext context,
        IWindowMetricsService? metrics,
        Func<string, PixelSize, Bitmap?>? imageLoader = null,
        bool defaultLoader = false) =>
        defaultLoader
            ? new(context.Provider.GetRequiredService<RemoteImageStore>(), context.Provider.GetRequiredService<LocalDiagnostics>(), _ => { }, metrics)
            : new(context.Provider.GetRequiredService<RemoteImageStore>(), context.Provider.GetRequiredService<LocalDiagnostics>(),
                wallpaperChanged: _ => { },
                imageLoader: imageLoader ?? ((p, t) => BackgroundImageDecoder.Decode(p, t)),
                bundledImageLoader: () => null,
                windowMetrics: metrics);

    private static IDisposable FastResizeDebounce()
    {
        var original = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        return new ActionDisposable(() => BackgroundViewModel.ResizeReloadDebounce = original);
    }

    private sealed class ActionDisposable(Action dispose) : IDisposable { public void Dispose() => dispose(); }

    private sealed class FixedWindowMetrics(PixelSize size) : IWindowMetricsService
    {
        public event Action? PhysicalSizeChanged { add { } remove { } }
        public PixelSize GetPhysicalClientSize() => size;
    }

    private sealed class MutableWindowMetrics(PixelSize size) : IWindowMetricsService
    {
        public event Action? PhysicalSizeChanged;
        public PixelSize GetPhysicalClientSize() => size;
        public void ResizeTo(PixelSize newSize) { size = newSize; PhysicalSizeChanged?.Invoke(); }
    }
}
