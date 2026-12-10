using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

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
        var red = Path.Combine(context.Directory.Path, "red.png");
        var blue = Path.Combine(context.Directory.Path, "blue.png");
        HeadlessTestHost.WriteSolidPng(red, Brushes.Red, 64, 64);
        HeadlessTestHost.WriteSolidPng(blue, Brushes.Blue, 64, 64);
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
            var expected = MaterialColorMapper.ToAvaloniaColor(MaterialSchemeGenerator.CreateScheme(
                seed, settings.ThemeColorVariant, isDark: false).Primary);
            Assert.Equal(expected, actual);
            if (previous is { } previousColor)
                Assert.NotEqual(previousColor, actual);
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
        var path = Path.Combine(context.Directory.Path, "window-sized-wallpaper.png");
        HeadlessTestHost.WriteSolidPng(path, Brushes.DarkSlateBlue, 3200, 1800);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            metrics.Attach(window);
            await context.ViewModel.UpdateBackgroundImageAsync(
                CreateCustomBackgroundSettings(path), snapshot: null, CancellationToken.None);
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
        finally
        {
            metrics.Detach(window);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenMetricsProvideSmallerTarget_DecodesToInjectedTarget()
    {
        using var context = HeadlessTestHost.CreateContext();
        var wallpaperPath = Path.Combine(context.Directory.Path, "large-wallpaper.png");
        HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
        var viewModel = new BackgroundViewModel(
            context.Provider.GetRequiredService<RemoteImageStore>(),
            context.Provider.GetRequiredService<LocalDiagnostics>(),
            _ => { },
            new FixedWindowMetrics(new PixelSize(1300, 754)));
        try
        {
            var settings = new LauncherSettings
            {
                BackgroundSource = BackgroundSources.Custom,
                CustomBackgroundPath = wallpaperPath,
                ThemeColorMode = ThemeColorModes.Default
            };
            await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);

            var decoded = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);
            Assert.True(decoded.PixelSize.Width >= 1300, $"Width {decoded.PixelSize.Width} does not cover 1300.");
            Assert.True(decoded.PixelSize.Height >= 754, $"Height {decoded.PixelSize.Height} does not cover 754.");
            Assert.True(decoded.PixelSize.Width <= BackgroundImageDecoder.MaxDecodeSidePixels);
            Assert.True(decoded.PixelSize.Height <= BackgroundImageDecoder.MaxDecodeSidePixels);
        }
        finally
        {
            File.Delete(wallpaperPath);
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowGrowsAfterLoad_ReloadsAtLargerTarget()
    {
        var originalDebounce = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        try
        {
            using var context = HeadlessTestHost.CreateContext();
            var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
            var wallpaperPath = Path.Combine(context.Directory.Path, "grow-wallpaper.png");
            HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
            var viewModel = CreateResizeAwareViewModel(context, metrics);
            try
            {
                var settings = CreateCustomBackgroundSettings(wallpaperPath);
                await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
                var initial = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);
                var initialHeight = initial.PixelSize.Height;
                Assert.True(initial.PixelSize.Width >= 1300, $"Initial width {initial.PixelSize.Width} does not cover 1300.");
                Assert.True(initial.PixelSize.Height >= 754, $"Initial height {initial.PixelSize.Height} does not cover 754.");

                // 首次解码发生在小窗口；窗口随后显著变大必须按新目标重解码，
                // 否则驻留位图被放大采样显示为模糊。
                metrics.ResizeTo(new PixelSize(2600, 1500));
                await WaitUntilAsync(
                    () => viewModel.BackgroundImageSource is Bitmap reloaded
                        && reloaded.PixelSize.Height > initialHeight,
                    TimeSpan.FromSeconds(5));

                var reloaded = (Bitmap)viewModel.BackgroundImageSource!;
                Assert.True(reloaded.PixelSize.Width >= 2600, $"Reloaded width {reloaded.PixelSize.Width} does not cover 2600.");
                Assert.True(reloaded.PixelSize.Height >= 1500, $"Reloaded height {reloaded.PixelSize.Height} does not cover 1500.");
            }
            finally
            {
                viewModel.Dispose();
                File.Delete(wallpaperPath);
            }
        }
        finally
        {
            BackgroundViewModel.ResizeReloadDebounce = originalDebounce;
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowShrinksAfterLoad_DoesNotReload()
    {
        var originalDebounce = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        try
        {
            using var context = HeadlessTestHost.CreateContext();
            var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
            var wallpaperPath = Path.Combine(context.Directory.Path, "shrink-wallpaper.png");
            HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
            var viewModel = CreateResizeAwareViewModel(context, metrics);
            try
            {
                var settings = CreateCustomBackgroundSettings(wallpaperPath);
                await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
                var initial = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);

                // 窗口变小：现有位图已足够清晰，不应触发重解码。
                metrics.ResizeTo(new PixelSize(1000, 600));
                // 负向断言给出远超 debounce 的观察窗并持续泵帧：若缩小误触发重解码，
                // 它必然（50ms debounce + 调度余量）在该窗口内出现并被即时捕获。
                await TestWait.HoldsForAsync(
                    TimeSpan.FromMilliseconds(500),
                    () => ReferenceEquals(initial, viewModel.BackgroundImageSource),
                    "Background image stayed unchanged when window shrank",
                    tickAsync: static async () =>
                    {
                        await Dispatcher.UIThread.InvokeAsync(static () => { });
                        await Task.Delay(TestWait.PollInterval);
                    });

                Assert.Same(initial, viewModel.BackgroundImageSource);
            }
            finally
            {
                viewModel.Dispose();
                File.Delete(wallpaperPath);
            }
        }
        finally
        {
            BackgroundViewModel.ResizeReloadDebounce = originalDebounce;
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowGrowsInHeightOnly_ReloadsAtLargerTarget()
    {
        var originalDebounce = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        try
        {
            using var context = HeadlessTestHost.CreateContext();
            var metrics = new MutableWindowMetrics(new PixelSize(1300, 400));
            var wallpaperPath = Path.Combine(context.Directory.Path, "grow-height-wallpaper.png");
            HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
            var viewModel = CreateResizeAwareViewModel(context, metrics);
            try
            {
                var settings = CreateCustomBackgroundSettings(wallpaperPath);
                await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
                var initial = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);
                var initialWidth = initial.PixelSize.Width;
                // 初始目标框很矮：按宽解码已能覆盖该窗口，并保留 1.25× 清晰度余量。
                Assert.Equal(1625, initialWidth);

                // 纯高度增长（宽度不变，DPI 升高同理）也必须触发重解码：只比较宽度会漏检。
                // 注意换图后旧位图会被释放，比较只能用提前捕获的宽度值。
                metrics.ResizeTo(new PixelSize(1300, 1500));
                await WaitUntilAsync(
                    () => viewModel.BackgroundImageSource is Bitmap reloaded
                        && reloaded.PixelSize.Width > initialWidth,
                    TimeSpan.FromSeconds(5));

                var reloaded = (Bitmap)viewModel.BackgroundImageSource!;
                Assert.True(reloaded.PixelSize.Width >= 1300, $"Width {reloaded.PixelSize.Width} does not cover 1300.");
                Assert.True(reloaded.PixelSize.Height >= 1500, $"Height {reloaded.PixelSize.Height} does not cover 1500.");
            }
            finally
            {
                viewModel.Dispose();
                File.Delete(wallpaperPath);
            }
        }
        finally
        {
            BackgroundViewModel.ResizeReloadDebounce = originalDebounce;
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenAspectFlipsAtEqualArea_ReloadsAtLargerTarget()
    {
        var originalDebounce = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        try
        {
            using var context = HeadlessTestHost.CreateContext();
            var metrics = new MutableWindowMetrics(new PixelSize(1300, 2000));
            var wallpaperPath = Path.Combine(context.Directory.Path, "aspect-flip-wallpaper.png");
            HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
            var viewModel = CreateResizeAwareViewModel(context, metrics);
            try
            {
                var settings = CreateCustomBackgroundSettings(wallpaperPath);
                await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
                var initial = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);

                // 竖长→横宽：目标框面积不变，按面积比较会漏检；按维度比较宽度增长
                // 超过阈值，必须触发重解码。
                metrics.ResizeTo(new PixelSize(2000, 1300));
                await WaitUntilAsync(
                    () => !ReferenceEquals(viewModel.BackgroundImageSource, initial),
                    TimeSpan.FromSeconds(5));

                var reloaded = (Bitmap)viewModel.BackgroundImageSource!;
                Assert.True(reloaded.PixelSize.Width >= 2000, $"Reloaded width {reloaded.PixelSize.Width} does not cover 2000.");
                Assert.True(reloaded.PixelSize.Height >= 1300, $"Reloaded height {reloaded.PixelSize.Height} does not cover 1300.");
            }
            finally
            {
                viewModel.Dispose();
                File.Delete(wallpaperPath);
            }
        }
        finally
        {
            BackgroundViewModel.ResizeReloadDebounce = originalDebounce;
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenWindowShrinksBeforeDecodeFinishes_DecodesAtRequestedTarget()
    {
        using var context = HeadlessTestHost.CreateContext();
        var metrics = new MutableWindowMetrics(new PixelSize(2600, 1500));
        var wallpaperPath = Path.Combine(context.Directory.Path, "shrink-midflight-wallpaper.png");
        HeadlessTestHost.WriteSolidPng(wallpaperPath, Brushes.DarkSlateBlue, 3000, 1600);
        var decodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requestedTargets = new List<PixelSize>();
        var viewModel = new BackgroundViewModel(
            context.Provider.GetRequiredService<RemoteImageStore>(),
            context.Provider.GetRequiredService<LocalDiagnostics>(),
            _ => { },
            (path, target) =>
            {
                lock (requestedTargets)
                {
                    requestedTargets.Add(target);
                }

                decodeStarted.TrySetResult();
                Assert.True(releaseDecode.Task.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release decode.");
                return BackgroundImageDecoder.Decode(path, target);
            },
            () => null,
            metrics);
        try
        {
            var settings = CreateCustomBackgroundSettings(wallpaperPath);
            var load = viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
            await decodeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // 解码进行中窗口缩小：解码与 lastDecodeTarget 记录必须共用发起时的
            // 同一尺寸快照，不能改成解码时刻的实时窗口尺寸。
            metrics.ResizeTo(new PixelSize(1300, 754));
            releaseDecode.TrySetResult();
            await load;

            PixelSize requested;
            lock (requestedTargets)
            {
                Assert.Single(requestedTargets);
                requested = requestedTargets[0];
            }

            Assert.Equal(new PixelSize(2600, 1500), requested);
            var decoded = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);
            Assert.True(decoded.PixelSize.Width >= 2600, $"Width {decoded.PixelSize.Width} does not cover 2600.");
            Assert.True(decoded.PixelSize.Height >= 1500, $"Height {decoded.PixelSize.Height} does not cover 1500.");
        }
        finally
        {
            releaseDecode.TrySetResult();
            viewModel.Dispose();
            File.Delete(wallpaperPath);
        }
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_WhenFolderWallpaperReloadsForResize_ReusesResolvedImage()
    {
        var originalDebounce = BackgroundViewModel.ResizeReloadDebounce;
        BackgroundViewModel.ResizeReloadDebounce = TimeSpan.FromMilliseconds(50);
        try
        {
            using var context = HeadlessTestHost.CreateContext();
            var metrics = new MutableWindowMetrics(new PixelSize(1300, 754));
            var wallpaperFolder = Path.Combine(context.Directory.Path, "wallpapers");
            Directory.CreateDirectory(wallpaperFolder);
            HeadlessTestHost.WriteSolidPng(
                Path.Combine(wallpaperFolder, "first.png"),
                Brushes.DarkSlateBlue,
                3000,
                1600);
            HeadlessTestHost.WriteSolidPng(
                Path.Combine(wallpaperFolder, "second.png"),
                Brushes.IndianRed,
                3000,
                1600);
            var loadedPaths = new List<string>();
            var viewModel = new BackgroundViewModel(
                context.Provider.GetRequiredService<RemoteImageStore>(),
                context.Provider.GetRequiredService<LocalDiagnostics>(),
                _ => { },
                (path, target) =>
                {
                    lock (loadedPaths)
                    {
                        loadedPaths.Add(path);
                    }

                    return BackgroundImageDecoder.Decode(path, target);
                },
                () => null,
                metrics);
            try
            {
                var settings = CreateCustomBackgroundSettings(wallpaperFolder);
                await viewModel.UpdateBackgroundImageAsync(settings, snapshot: null, CancellationToken.None);
                var selectedPath = viewModel.CurrentBackgroundFilePath;
                metrics.ResizeTo(new PixelSize(2600, 1500));
                await WaitUntilAsync(
                    () =>
                    {
                        lock (loadedPaths)
                        {
                            return loadedPaths.Count >= 2;
                        }
                    },
                    TimeSpan.FromSeconds(5));

                string[] paths;
                lock (loadedPaths)
                {
                    paths = loadedPaths.ToArray();
                }

                Assert.Equal(paths[0], paths[1]);
                Assert.Equal(selectedPath, viewModel.CurrentBackgroundFilePath);
                Assert.Equal(wallpaperFolder, settings.CustomBackgroundPath);
            }
            finally
            {
                viewModel.Dispose();
            }
        }
        finally
        {
            BackgroundViewModel.ResizeReloadDebounce = originalDebounce;
        }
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
        var secondPath = Path.Combine(context.Directory.Path, "second-wallpaper.png");
        HeadlessTestHost.WriteSolidPng(firstPath, Brushes.DarkSlateBlue, 320, 200);
        HeadlessTestHost.WriteSolidPng(secondPath, Brushes.IndianRed, 320, 200);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new ManualResetEventSlim(initialState: false);
        Bitmap? secondBitmap = null;
        var viewModel = new BackgroundViewModel(
            context.Provider.GetRequiredService<RemoteImageStore>(),
            context.Provider.GetRequiredService<LocalDiagnostics>(),
            _ => { },
            (path, target) =>
            {
                if (string.Equals(path, firstPath, StringComparison.Ordinal))
                {
                    firstStarted.TrySetResult();
                    Assert.True(releaseFirst.Wait(TimeSpan.FromSeconds(5)), "Timed out waiting to release first decode.");
                }

                var bitmap = BackgroundImageDecoder.Decode(path, target);
                if (string.Equals(path, secondPath, StringComparison.Ordinal))
                {
                    secondBitmap = bitmap;
                }

                return bitmap;
            },
            () => null);
        try
        {
            var firstSettings = CreateCustomBackgroundSettings(fromFolder ? firstFolder : firstPath);
            var secondSettings = CreateCustomBackgroundSettings(secondPath);

            var firstLoad = viewModel.UpdateBackgroundImageAsync(
                firstSettings,
                snapshot: null,
                CancellationToken.None);
            await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await viewModel.UpdateBackgroundImageAsync(
                secondSettings,
                snapshot: null,
                CancellationToken.None);
            releaseFirst.Set();
            await firstLoad;

            Assert.Same(secondBitmap, viewModel.BackgroundImageSource);
            Assert.Equal(secondPath, viewModel.CurrentBackgroundFilePath);
            Assert.True(viewModel.IsCurrentBackgroundSelection(secondSettings));
        }
        finally
        {
            releaseFirst.Set();
            releaseFirst.Dispose();
            viewModel.Dispose();
        }
    }

    /// <summary>
    /// 等背景加载状态落定。条件读的是 ViewModel 属性、不涉及控件，因此不用
    /// HeadlessTestHost 的 UI 调度包装；机制与超时语义在 <see cref="TestWait"/>。
    /// </summary>
    private static Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout) =>
        TestWait.UntilAsync(condition, timeout, "Background load state did not settle.");

    private static LauncherSettings CreateCustomBackgroundSettings(string path) => new()
    {
        BackgroundSource = BackgroundSources.Custom,
        CustomBackgroundPath = path,
        ThemeColorMode = ThemeColorModes.Default
    };

    private static BackgroundViewModel CreateResizeAwareViewModel(
        LauncherHeadlessContext context,
        IWindowMetricsService metrics) =>
        new(
            context.Provider.GetRequiredService<RemoteImageStore>(),
            context.Provider.GetRequiredService<LocalDiagnostics>(),
            _ => { },
            (path, target) => BackgroundImageDecoder.Decode(path, target),
            () => null,
            metrics);

    [AvaloniaFact]
    public void Constructor_WhenDecemberEighthEasterEggActive_LoadsEasterEggBundledAsset()
    {
        var clockCalls = 0;
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment
            {
                GetLocalNow = () =>
                {
                    clockCalls++;
                    return new DateTime(2026, 12, 8);
                }
            }));

        // 通过真实 DI 接线解析，验证 BackgroundViewModel 复用 ShellViewModel 的单次启动判定并加载 12/8 内置壁纸。
        var viewModel = context.Provider.GetRequiredService<BackgroundViewModel>();
        var shell = context.Provider.GetRequiredService<ShellViewModel>();

        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.Equal(1, clockCalls);
        var displayed = Assert.IsType<Bitmap>(viewModel.BackgroundImageSource);
        using var expectedStream = AssetLoader.Open(
            new Uri("avares://Cafe.Launcher.UI/Assets/launcher-background-1208.png"));
        using var expected = new Bitmap(expectedStream);
        Assert.Equal(expected.PixelSize, displayed.PixelSize);
    }

    [AvaloniaFact]
    public async Task RefreshBundledBackgroundAsync_OnDateTransition_SwapsBundledAssetWithoutOverridingCustomWallpaper()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment { GetLocalNow = () => now }));
        var shell = context.Provider.GetRequiredService<ShellViewModel>();
        var background = context.Provider.GetRequiredService<BackgroundViewModel>();

        using var regularStream = AssetLoader.Open(new Uri("avares://Cafe.Launcher.UI/Assets/launcher-background.png"));
        using var regularExpected = new Bitmap(regularStream);
        using var eggStream = AssetLoader.Open(new Uri("avares://Cafe.Launcher.UI/Assets/launcher-background-1208.png"));
        using var eggExpected = new Bitmap(eggStream);

        Assert.Equal(regularExpected.PixelSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        // 跨入 12/8 且当前使用内置壁纸：原地替换为 12/8 内置壁纸。
        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        Assert.Equal(eggExpected.PixelSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        // 跨出 2026 宽限期到 12/11：恢复常规内置壁纸。
        now = new DateTime(2026, 12, 11, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        Assert.Equal(regularExpected.PixelSize, Assert.IsType<Bitmap>(background.BackgroundImageSource).PixelSize);

        // 用户选择了自定义静态壁纸后跨入 12/8：不覆盖自定义壁纸。
        var customPath = Path.Combine(context.Directory.Path, "custom.png");
        HeadlessTestHost.WriteSolidPng(customPath, Brushes.CadetBlue, 64, 48);
        var customSettings = new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Custom,
            CustomBackgroundPath = customPath
        };
        await background.UpdateBackgroundImageAsync(customSettings, null, CancellationToken.None);
        var customDisplayed = Assert.IsType<Bitmap>(background.BackgroundImageSource);
        Assert.Equal(customPath, background.CurrentBackgroundFilePath);
        Assert.NotEqual(eggExpected.PixelSize, customDisplayed.PixelSize);

        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        await background.RefreshBundledBackgroundAsync(customSettings, CancellationToken.None);
        Assert.Same(customDisplayed, background.BackgroundImageSource);
    }

    [AvaloniaFact]
    public async Task UpdateBackgroundImageAsync_ColdStartOnDecemberEighthWithPersistedWallpaperPalette_RefreshesPaletteFromEasterEggWallpaper()
    {
        using var context = HeadlessTestHost.CreateContext(configure: services =>
            services.AddSingleton(new PresentationEnvironment
            {
                GetLocalNow = static () => new DateTime(2026, 12, 8, 9, 0, 0)
            }));
        var main = context.Provider.GetRequiredService<MainWindowViewModel>();
        var persistedSettings = new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Bundled,
            ThemeColorMode = ThemeColorModes.Wallpaper,
            ThemeColorPalette = ["#FF010203"],
            SelectedThemeColorPaletteIndex = 0
        };
        main.Settings.ApplyLauncherSettings(persistedSettings);

        await main.Background.UpdateBackgroundImageAsync(persistedSettings, null, CancellationToken.None);
        await main.Settings.Appearance.PendingThemeRefresh.WaitAsync(TimeSpan.FromSeconds(5));

        var refreshedHexes = main.Settings.Appearance.GetThemeColorPaletteHexes();
        Assert.NotEmpty(refreshedHexes);
        Assert.DoesNotContain("#FF010203", refreshedHexes, StringComparer.OrdinalIgnoreCase);
        Assert.False(main.Settings.IsSettingsDirty);
    }

    private sealed class FixedWindowMetrics(PixelSize size) : IWindowMetricsService
    {
        // 固定尺寸 fake 永不触发尺寸变化。
        public event Action? PhysicalSizeChanged
        {
            add { }
            remove { }
        }

        public PixelSize GetPhysicalClientSize() => size;
    }

    private sealed class MutableWindowMetrics : IWindowMetricsService
    {
        private PixelSize size;

        public MutableWindowMetrics(PixelSize initialSize)
        {
            size = initialSize;
        }

        public event Action? PhysicalSizeChanged;

        public PixelSize GetPhysicalClientSize() => size;

        public void ResizeTo(PixelSize newSize)
        {
            size = newSize;
            PhysicalSizeChanged?.Invoke();
        }
    }
}
