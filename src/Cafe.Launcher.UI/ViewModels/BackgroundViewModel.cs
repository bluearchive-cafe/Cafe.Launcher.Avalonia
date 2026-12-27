using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Cafe.Launcher.UI.Controls.VideoBackground;
using Cafe.Launcher.UI.Constants;
using Avalonia.Platform;
using Avalonia.Threading;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class BackgroundViewModel : ObservableObject, IDisposable
{
    private readonly IRemoteImageStore remoteImageStore;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Action<LauncherSettings> wallpaperChanged;
    private readonly Func<string, PixelSize, IImage?> imageLoader;
    private readonly Func<bool, IImage?> bundledImageLoader;
    private readonly Func<bool> isDecemberEighthEasterEggActive;
    private readonly IWindowMetricsService? windowMetrics;
    private readonly VideoThumbnailFlow videoThumbnails;
    private readonly Lock bundledImageLock = new();
    private string? currentDecodedImagePath;
    private PixelSize lastDecodeTarget;
    private string? lastBackgroundSourceKey;
    private string appliedBackgroundSource = BackgroundSources.Bundled;
    private string? appliedCustomBackgroundPath;
    private bool hasAppliedSelection;
    private int backgroundLoadGeneration;
    private int bundledRefreshGeneration;
    private readonly LatestRefresh resizeReloadRefresh = new();
    private volatile bool disposed;

    /// <summary>
    /// 按原生分辨率解码的内置壁纸，与窗口尺寸无关，同一资源名下像素恒定。
    /// 每次回落到内置图都重新解码一份 2560×1388 位图，会让 Skia/原生分配随
    /// 切换次数留下阶梯式增长（AUD-PERF-009）；这里按资源名缓存并复用。
    /// </summary>
    private sealed record CachedBundledImage(string AssetName, IImage Image);
    private CachedBundledImage? bundledImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackgroundPreviewImage))]
    private IImage? backgroundImageSource;

    [ObservableProperty]
    private Stretch backgroundStretch = Stretch.UniformToFill;

    [ObservableProperty]
    private IBrush? backgroundFillBrush;

    /// <summary>
    /// Raised right after the logical wallpaper source switches, carrying the previous image for
    /// the view to fade out. Raised only under full motion; subscribers must not block.
    /// </summary>
    internal event Action<IImage, CancellationToken>? PreviousWallpaperFadingOut;

    private bool isMotionReduced;
    private IDisposable? fadingOutWallpaper;
    private CancellationTokenSource? wallpaperFadeCancellation;
    private readonly ToastService? toastService;
    private readonly LocalizationService? localizer;

    [ObservableProperty]
    private string? backgroundVideoPath;

    /// <summary>The concrete file selected for the custom background; a folder stays in the settings draft.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVideoBackgroundSelected))]
    [NotifyPropertyChangedFor(nameof(BackgroundPreviewImage))]
    [NotifyPropertyChangedFor(nameof(IsRemoteBackgroundDisplayed))]
    private string? currentBackgroundFilePath;

    [ObservableProperty] private bool canCycleWallpaper;

    /// <summary>The displayed remote URL or resolved custom path; null identifies the bundled wallpaper.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRemoteBackgroundDisplayed))]
    private string? currentBackgroundLocation;

    /// <summary>Remote wallpaper names are localized separately from their URL tooltip.</summary>
    public bool IsRemoteBackgroundDisplayed => CurrentBackgroundLocation is not null && CurrentBackgroundFilePath is null;

    /// <summary>Audio controls follow the resolved file, including videos selected from a folder.</summary>
    public bool IsVideoBackgroundSelected => VideoBackgroundRuntime.IsVideoFile(CurrentBackgroundFilePath);

    /// <summary>Video previews and palette extraction share cover art or the first frame; the playback fallback stays static.</summary>
    public IImage? BackgroundPreviewImage => IsVideoBackgroundSelected
        ? videoThumbnails.Thumbnail ?? BackgroundImageSource
        : BackgroundImageSource;

    /// <summary>The current thumbnail request, independent of presentation-only settings previews.</summary>
    internal Task PendingVideoThumbnail => videoThumbnails.Pending;

    [ObservableProperty]
    private int backgroundVideoVolume;

    /// <summary>The selected source failed to load; the shared static fallback is being displayed.</summary>
    [ObservableProperty]
    private bool hasBackgroundLoadFailure;

    public BackgroundViewModel(
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        SettingsViewModel settings,
        VideoThumbnailService videoThumbnailService,
        ShellViewModel shell,
        IWindowMetricsService? windowMetrics = null,
        ToastService? toastService = null,
        LocalizationService? localizer = null)
        : this(
            remoteImageStore,
            diagnostics,
            settings,
            windowMetrics,
            toastService,
            localizer,
            videoThumbnailService.LoadThumbnailAsync,
            isEggActive => LoadBundledBackground(diagnostics, isEggActive),
            () => shell.IsDecemberEighthEasterEggActive)
    {
    }

    internal BackgroundViewModel(
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        SettingsViewModel settings,
        IWindowMetricsService? windowMetrics = null,
        ToastService? toastService = null,
        LocalizationService? localizer = null,
        Func<string, CancellationToken, Task<IImage?>>? videoThumbnailLoader = null,
        Func<bool, IImage?>? bundledImageLoader = null,
        Func<bool>? isDecemberEighthEasterEggActive = null)
        : this(
            remoteImageStore,
            diagnostics,
            previewSettings =>
            {
                // Every source previews the current wallpaper; only the selected
                // wallpaper source may apply its palette to the live scheme.
                _ = settings.Appearance.RefreshThemeColorPaletteFromCurrentBackgroundAsync(
                    markDirty: false,
                    applySchemeAfter: true);
            },
            (path, targetPhysicalSize) => BackgroundImageDecoder.Decode(path, targetPhysicalSize),
            bundledImageLoader ?? (isEggActive => LoadBundledBackground(diagnostics, isEggActive)),
            windowMetrics,
            videoThumbnailLoader,
            isDecemberEighthEasterEggActive)
    {
        this.toastService = toastService;
        this.localizer = localizer;
    }

    internal BackgroundViewModel(
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        Action<LauncherSettings> wallpaperChanged,
        IWindowMetricsService? windowMetrics = null,
        Func<string, CancellationToken, Task<IImage?>>? videoThumbnailLoader = null,
        Func<string, PixelSize, IImage?>? imageLoader = null,
        Func<IImage?>? bundledImageLoader = null,
        Func<bool>? isDecemberEighthEasterEggActive = null)
        : this(
            remoteImageStore,
            diagnostics,
            wallpaperChanged,
            imageLoader ?? ((path, targetPhysicalSize) => BackgroundImageDecoder.Decode(path, targetPhysicalSize)),
            bundledImageLoader is not null
                ? _ => bundledImageLoader()
                : isEggActive => LoadBundledBackground(diagnostics, isEggActive),
            windowMetrics,
            videoThumbnailLoader,
            isDecemberEighthEasterEggActive)
    {
    }

    private BackgroundViewModel(
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        Action<LauncherSettings> wallpaperChanged,
        Func<string, PixelSize, IImage?> imageLoader,
        Func<bool, IImage?> bundledImageLoader,
        IWindowMetricsService? windowMetrics,
        Func<string, CancellationToken, Task<IImage?>>? videoThumbnailLoader,
        Func<bool>? isDecemberEighthEasterEggActive)
    {
        this.remoteImageStore = remoteImageStore;
        this.diagnostics = diagnostics;
        this.wallpaperChanged = wallpaperChanged;
        this.imageLoader = imageLoader;
        this.bundledImageLoader = bundledImageLoader;
        this.isDecemberEighthEasterEggActive = isDecemberEighthEasterEggActive ?? (static () => false);
        this.windowMetrics = windowMetrics;
        videoThumbnails = new VideoThumbnailFlow(videoThumbnailLoader);
        videoThumbnails.ThumbnailChanged += OnVideoThumbnailChanged;
        if (windowMetrics is not null)
        {
            // 首次解码可能发生在窗口达到最终尺寸（布局/恢复保存状态/最大化）之前；
            // 尺寸随后显著变大时按需重解码，否则驻留位图被放大采样显示为模糊。
            windowMetrics.PhysicalSizeChanged += OnPhysicalSizeChanged;
        }

        var (initialImage, initialAsset) = LoadBundledImageSync();
        backgroundImageSource = initialImage;

        // 构造期交付的那张内置图，就是首次刷新要的同一张：内置图由 `LoadBundledBackground`
        // 按原生分辨率解码、**忽略目标尺寸**（该图也没有更大的一档可解），因此把来源键与解码
        // 目标一并记为「已满足」，首次刷新即可走跳过卫、不再重解码一遍。
        // 此前两个字段都为空，窗口尺寸落定后的第一次刷新必然重跑整条管线——实测那次冗余
        // 解码 32–46 ms，并短暂多驻留一份 2560×1388 位图（约 14 MB），外加一次无意义的
        // 交叉淡化与一次重复的主题取色（AUD-PERF-005 残留）。
        // 注意构造点早于窗口 Attach（App.axaml.cs 先解析 VM 再构造 MainWindow），所以这里
        // 取到的是兜底尺寸——正因为如此，首次刷新的目标与它不同，光播种还不够，守卫必须
        // 知道内置来源的目标比较是无意义的（见下）。
        // 位图为 null（内置图加载失败）时不记：守卫的 not-null 条件自会让它重试。
        if (backgroundImageSource is not null)
        {
            lastBackgroundSourceKey = FormatBundledSourceKey(initialAsset);
            // 只用作重解码路径的增长基准；内置来源的实际解码与目标无关。
            lastDecodeTarget = BackgroundImageDecoder.GetTargetBox(GetPhysicalSize());
        }
    }

    /// <summary>窗口显著变大后的壁纸重解码去抖窗口；测试可调小。</summary>
    internal static TimeSpan ResizeReloadDebounce = TimeSpan.FromMilliseconds(500);

    /// <summary>任一边（按维度）增长超过该比例才触发重解码：按维度而非面积，
    /// 覆盖纯高度、DPI 变化与竖长↔横宽的宽高比翻转（后者面积可能不变）。</summary>
    private const double SignificantGrowRatio = 1.2;

    /// <summary>当前窗口物理客户区尺寸；无窗口时退回默认目标。</summary>
    private PixelSize GetPhysicalSize() =>
        windowMetrics?.GetPhysicalClientSize() ?? BackgroundImageDecoder.FallbackTarget;

    /// <summary>Whether at least one background selection has been applied (initial load or preview).</summary>
    public bool HasAppliedSelection => hasAppliedSelection;

    /// <summary>
    /// Whether the displayed selection already represents these source settings. A presentation-only
    /// preview must finish a source change if it cancelled the preview that was still loading it.
    /// </summary>
    public bool IsCurrentBackgroundSelection(LauncherSettings settings) =>
        appliedBackgroundSource == settings.BackgroundSource
        && (settings.BackgroundSource != BackgroundSources.Custom
            || appliedCustomBackgroundPath == settings.CustomBackgroundPath);

    public void ApplyBackgroundPresentation(LauncherSettings settings)
    {
        BackgroundVideoVolume = settings.BackgroundVideoMuted ? 0 : Math.Clamp(settings.BackgroundVideoVolume, 0, 100);
        BackgroundStretch = ToStretch(settings.BackgroundFit);
        BackgroundFillBrush = settings.BackgroundFit == BackgroundFits.Uniform
            ? new SolidColorBrush(ColorUtils.ParseColorOrDefault(settings.BackgroundFillColor))
            : null;
    }

    /// <summary>Selects one supported image or video from the folder itself, without scanning subfolders.</summary>
    public static string? ResolveRandomBackgroundFile(string folderPath, string? exclude = null)
    {
        if (!Directory.Exists(folderPath))
            return null;

        var filePaths = Directory
            .EnumerateFiles(folderPath)
            .Where(path => IsSupportedBackgroundImage(path) || VideoBackgroundRuntime.IsVideoFile(path))
            .ToArray();

        if (filePaths.Length > 1 && exclude is not null)
        {
            filePaths = filePaths.Where(path => !string.Equals(path, exclude, StringComparison.Ordinal)).ToArray();
        }

        return filePaths.Length == 0
            ? null
            : filePaths[Random.Shared.Next(filePaths.Length)];
    }

    public static bool IsSupportedBackgroundImage(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>12/8 彩蛋激活时默认壁纸改用 Midori＆Momoi 生日图（B 站 UP主 与星bot，已获原作者授权使用），其余时间用内置默认图。</summary>
    internal static string ResolveBundledBackgroundAsset(bool isDecemberEighthEasterEggActive) =>
        isDecemberEighthEasterEggActive ? "launcher-background-1208.png" : "launcher-background.png";

    public static Stretch ToStretch(string fit) => fit switch
    {
        BackgroundFits.Fill => Stretch.Fill,
        BackgroundFits.Uniform => Stretch.Uniform,
        _ => Stretch.UniformToFill
    };

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        videoThumbnails.Dispose();
        BackgroundVideoPath = null;
        CurrentBackgroundFilePath = null;
        CurrentBackgroundLocation = null;
        Interlocked.Increment(ref backgroundLoadGeneration);
        resizeReloadRefresh.Cancel();
        windowMetrics?.PhysicalSizeChanged -= OnPhysicalSizeChanged;
        wallpaperFadeCancellation?.Cancel();
        // 先摘除属性引用（绑定同步清空 Image.Source），再释放位图：即使窗口尚在收尾
        // 渲染，视觉树也不会拿到已释放的位图实现。
        var current = BackgroundImageSource as IDisposable;
        BackgroundImageSource = null;
        var fading = fadingOutWallpaper;
        fadingOutWallpaper = null;
        IImage? bundled;
        lock (bundledImageLock)
        {
            bundled = bundledImage?.Image;
            bundledImage = null;
        }
        if (!ReferenceEquals(current, bundled)) current?.Dispose();
        if (!ReferenceEquals(fading, current) && !ReferenceEquals(fading, bundled)) fading?.Dispose();
        (bundled as IDisposable)?.Dispose();
    }
}
