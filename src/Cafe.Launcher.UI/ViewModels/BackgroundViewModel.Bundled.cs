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

internal partial class BackgroundViewModel
{
    /// <summary>
    /// 运行期彩蛋日期变化时刷新内置壁纸缓存：仅当当前实际显示内置壁纸（含远端/自定义失败
    /// 回退或视频底层静帧）时原地替换为新日期的内置资源并按需刷新取色；当前显示成功的远端
    /// 或自定义静态壁纸时只失效旧缓存，不覆盖用户壁纸。
    /// </summary>
    public async Task RefreshBundledBackgroundAsync(
        LauncherSettings previewSettings,
        CancellationToken cancellationToken)
    {
        if (disposed)
        {
            return;
        }

        var refreshGeneration = Interlocked.Increment(ref bundledRefreshGeneration);
        var targetAsset = ResolveBundledBackgroundAsset(isDecemberEighthEasterEggActive());
        // 先摘除与当前日期不符的旧缓存：在途的 UpdateBackgroundImageAsync 若未命中缓存
        // 会在回到调用上下文时核对目标资源名并释放陈旧结果，不会把已摘除的旧图重新上屏。
        var retired = RetireStaleBundledImage(targetAsset);

        if (currentDecodedImagePath is not null)
        {
            ReleaseRetiredBundledIfUnused(retired);
            return;
        }

        var expectedGeneration = Volatile.Read(ref backgroundLoadGeneration);
        IImage? replacement;
        string loadedAsset;
        try
        {
            (replacement, loadedAsset) = await LoadBundledImageAsync(cancellationToken);
        }
        catch
        {
            ReleaseRetiredBundledIfUnused(retired);
            throw;
        }

        if (disposed
            || refreshGeneration != Volatile.Read(ref bundledRefreshGeneration)
            || expectedGeneration != Volatile.Read(ref backgroundLoadGeneration)
            || currentDecodedImagePath is not null)
        {
            ReleaseRetiredBundledIfUnused(retired);
            return;
        }

        if (appliedBackgroundSource == BackgroundSources.Bundled)
        {
            lastBackgroundSourceKey = replacement is not null
                ? FormatBundledSourceKey(loadedAsset)
                : null;
        }

        var previousDisplayed = BackgroundImageSource;
        // 视频无可用封面/首帧（或截帧已完成且无图）时取色源回落至内置图，跨日需同步刷新取色。
        var notifyPalette = !IsVideoBackgroundSelected
            || (videoThumbnails.Thumbnail is null && videoThumbnails.Pending.IsCompleted);
        SetBackgroundImage(replacement, previewSettings, notifyPalette);
        if (!ReferenceEquals(retired, previousDisplayed))
        {
            ReleaseRetiredBundledIfUnused(retired);
        }
    }

    private IImage? RetireStaleBundledImage(string targetAsset)
    {
        lock (bundledImageLock)
        {
            if (bundledImage is { } cached && cached.AssetName != targetAsset)
            {
                bundledImage = null;
                return cached.Image;
            }
        }

        return null;
    }

    private void ReleaseRetiredBundledIfUnused(IImage? retired)
    {
        if (retired is null
            || IsBundledImage(retired)
            || ReferenceEquals(retired, BackgroundImageSource)
            || ReferenceEquals(retired, fadingOutWallpaper))
        {
            return;
        }

        ReleaseAfterBindings(retired);
    }

    private static string FormatBundledSourceKey(string assetName) =>
        $"{BackgroundSources.Bundled}|{assetName}";

    private string GetBundledSourceKey() =>
        FormatBundledSourceKey(ResolveBundledBackgroundAsset(isDecemberEighthEasterEggActive()));

    /// <summary>构造期同步解码内置壁纸以保证首帧。</summary>
    private (IImage? Image, string AssetName) LoadBundledImageSync()
    {
        var isEggActive = isDecemberEighthEasterEggActive();
        var assetName = ResolveBundledBackgroundAsset(isEggActive);
        var loaded = bundledImageLoader(isEggActive);
        if (loaded is not null)
        {
            lock (bundledImageLock)
            {
                bundledImage = new CachedBundledImage(assetName, loaded);
            }
        }

        return (loaded, assetName);
    }

    /// <summary>
    /// 按当前彩蛋状态解码或复用内置壁纸：彩蛋标志在调用线程采集，解码放线程池，
    /// 缓存命中直接同步返回；若解码期间日期再次翻转，释放陈旧位图并按最新日期重取。
    /// </summary>
    private async Task<(IImage? Image, string AssetName)> LoadBundledImageAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isEggActive = isDecemberEighthEasterEggActive();
            var expectedAsset = ResolveBundledBackgroundAsset(isEggActive);

            lock (bundledImageLock)
            {
                if (bundledImage is { } cached && cached.AssetName == expectedAsset)
                {
                    return (cached.Image, expectedAsset);
                }
            }

            var loaded = await Task.Run(() => bundledImageLoader(isEggActive), cancellationToken);
            if (disposed || cancellationToken.IsCancellationRequested)
            {
                (loaded as IDisposable)?.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
                return (null, expectedAsset);
            }

            var currentAsset = ResolveBundledBackgroundAsset(isDecemberEighthEasterEggActive());
            if (currentAsset != expectedAsset)
            {
                (loaded as IDisposable)?.Dispose();
                continue;
            }

            if (loaded is null)
            {
                return (null, expectedAsset);
            }

            IImage? retired = null;
            IImage result;
            lock (bundledImageLock)
            {
                if (bundledImage is { } existing && existing.AssetName == expectedAsset)
                {
                    result = existing.Image;
                }
                else
                {
                    retired = bundledImage?.Image;
                    bundledImage = new CachedBundledImage(expectedAsset, loaded);
                    result = loaded;
                }
            }

            if (!ReferenceEquals(result, loaded))
            {
                (loaded as IDisposable)?.Dispose();
            }

            ReleaseRetiredBundledIfUnused(retired);
            return (result, expectedAsset);
        }
    }

    /// <summary>缓存的内置图由 ViewModel 持有到 Dispose，任何换图路径都不得释放它。</summary>
    private bool IsBundledImage(object? image)
    {
        if (image is null)
        {
            return false;
        }

        lock (bundledImageLock)
        {
            return ReferenceEquals(image, bundledImage?.Image);
        }
    }

    /// <summary>释放调用方交出的位图；内置壁纸的释放权归本类，所有路径统一经此判定。</summary>
    private void DisposeUnlessBundled(object? image)
    {
        if (!IsBundledImage(image))
        {
            (image as IDisposable)?.Dispose();
        }
    }

    private void ReleaseAfterBindings(IImage? image)
    {
        if (!IsBundledImage(image))
        {
            BitmapLifetime.ReleaseAfterBindingsSettle(image);
        }
    }

    private static Bitmap? LoadBundledBackground(ILauncherDiagnostics diagnostics, bool isDecemberEighthEasterEggActive)
    {
        try
        {
            var uri = new Uri($"avares://Cafe.Launcher.UI/Assets/{ResolveBundledBackgroundAsset(isDecemberEighthEasterEggActive)}");
            using var stream = AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            _ = diagnostics.WarningAsync(
                "LoadBundledBackground",
                $"Failed to load bundled background image: {ErrorDiagnostics.Describe(ex)}");
            return null;
        }
    }

}
