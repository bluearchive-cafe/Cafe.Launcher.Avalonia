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
    private void OnVideoThumbnailChanged() => OnPropertyChanged(nameof(BackgroundPreviewImage));

    /// <summary>只接受当前文件的失败，保留静态回退；相同文件指纹不会在每次刷新时重复报错。</summary>
    internal void ReportVideoFailure(string path, Exception exception)
    {
        if (BackgroundVideoPath != path) return;
        BackgroundVideoPath = null;
        HasBackgroundLoadFailure = true;
        _ = diagnostics.ErrorAsync("Background", $"Video background failed: {path}", exception, CancellationToken.None);
        if (toastService is not null && localizer is not null)
            toastService.ShowWarning(localizer.T(LocalizationKeys.VideoBackgroundFailed));
    }

    /// <summary>ADR-016: reduced motion cancels any in-flight wallpaper cross-fade immediately.</summary>
    public void ApplyMotionPreference(bool reduceMotion)
    {
        if (disposed) return;
        isMotionReduced = reduceMotion;
        if (!reduceMotion)
        {
            return;
        }

        wallpaperFadeCancellation?.Cancel();
        FinishWallpaperFade();
    }

    /// <summary>
    /// Gets the palette source, awaiting the current video's cover/first frame without cancelling
    /// the shared thumbnail request when a palette refresh is superseded. The caller borrows the bitmap.
    /// </summary>
    public async Task<Bitmap?> GetBackgroundBitmapAsync(CancellationToken cancellationToken)
    {
        if (IsVideoBackgroundSelected
            && await videoThumbnails.GetThumbnailAsync(cancellationToken) is { } thumbnail)
        {
            return thumbnail;
        }

        return BackgroundImageSource as Bitmap;
    }

    private void SetBackgroundImage(IImage? bitmap, LauncherSettings previewSettings, bool notifyPalette)
    {
        var old = BackgroundImageSource;
        if (ReferenceEquals(old, bitmap))
        {
            // 重新显示同一张内置图时像素没有变化。不能把仍在使用的缓存位图交给
            // 淡化或延迟释放路径：那会让下一次显示或渲染帧读到已释放实现。
            if (notifyPalette) wallpaperChanged(previewSettings);
            return;
        }

        BackgroundImageSource = bitmap;
        if (notifyPalette)
        {
            // 主题取色在后台执行（不再阻塞 UI 线程），完成后 tokens 落色；
            // 期间沿用旧色板渲染，不会闪到默认色。
            wallpaperChanged(previewSettings);
        }

        if (!isMotionReduced && old is IDisposable oldDisposable && bitmap is not null && PreviousWallpaperFadingOut is not null)
        {
            StartWallpaperCrossFade(oldDisposable);
        }
        else
        {
            ReleaseAfterBindings(old);
        }
    }

    private bool TrySetBackgroundImage(
        IImage? bitmap,
        LauncherSettings previewSettings,
        int loadGeneration,
        string? decodedPath,
        PixelSize decodeTarget,
        bool isFallback = false,
        string? currentFilePath = null,
        string? currentLocation = null,
        bool notifyPalette = true)
    {
        if (disposed || loadGeneration != Volatile.Read(ref backgroundLoadGeneration))
        {
            DisposeUnlessBundled(bitmap);
            return false;
        }

        currentDecodedImagePath = decodedPath;
        // 切到静态背景时只取消在途截帧，已交付的缩略图按文件指纹保留：
        // 预览只在选中视频时使用它，跨切换复用可避免每次重新截帧（AUD-PERF-009）。
        if (isFallback || !VideoBackgroundRuntime.IsVideoFile(currentFilePath)) videoThumbnails.CancelPending();
        RememberBackgroundSelection(previewSettings);
        lastBackgroundSourceKey = null;
        CurrentBackgroundFilePath = currentFilePath;
        CurrentBackgroundLocation = currentLocation ?? currentFilePath;
        // 记录解码实际使用的目标框（与 imageLoader 收到的同一快照），而不是位图尺寸；
        // 竖图按高解码后宽度可能小于目标框，以位图尺寸为基准会造成重复重解码。
        lastDecodeTarget = decodeTarget;
        HasBackgroundLoadFailure = isFallback;
        BackgroundVideoPath = !isFallback && VideoBackgroundRuntime.IsVideoFile(currentFilePath) ? currentFilePath : null;
        SetBackgroundImage(bitmap, previewSettings, notifyPalette);
        return true;
    }

    private void RememberBackgroundSelection(LauncherSettings settings)
    {
        hasAppliedSelection = true;
        appliedBackgroundSource = settings.BackgroundSource;
        appliedCustomBackgroundPath = settings.CustomBackgroundPath;
    }

    private void ReplaceBackgroundImageAfterResize(IImage? bitmap)
    {
        var old = BackgroundImageSource;
        BackgroundImageSource = bitmap;
        // 分辨率刷新没有改变逻辑壁纸，不重放交叉淡化或主题取色。
        ReleaseAfterBindings(old);
    }

    /// <summary>
    /// ADR-016 壁纸交叉淡化：逻辑源立即切换（主题取色后台进行），旧图所有权移交视图层作为
    /// 覆盖层淡出，视图在摘除引用后经 <see cref="OnWallpaperOverlayReleased"/> 归还释放权。
    /// 快速连续更换时以“最新状态优先”直接释放上一张在途旧图（此刻同一调度回调内
    /// 覆盖层 Source 会被新事件同步替换，不存在残留引用的渲染帧）。
    /// </summary>
    private void StartWallpaperCrossFade(IDisposable oldBitmap)
    {
        var superseded = Interlocked.Exchange(ref fadingOutWallpaper, oldBitmap);
        if (superseded is not null && !ReferenceEquals(superseded, oldBitmap))
        {
            DisposeUnlessBundled(superseded);
        }

        PreviousWallpaperFadingOut?.Invoke((IImage)oldBitmap, GetFadeToken());
    }

    /// <summary>
    /// 视图层在覆盖层已摘除旧图引用（Source 置空）后回调；只有此刻释放才保证没有
    /// 任何视觉树引用残留——否则渲染帧会在 Image.Render 读取已释放位图抛
    /// ObjectDisposedException 使进程崩溃。禁止用固定延时“宽限”替代该确认。
    /// </summary>
    internal void OnWallpaperOverlayReleased(IImage previousImage)
    {
        if (disposed
            || previousImage is not IDisposable fading
            || !ReferenceEquals(fadingOutWallpaper, fading))
        {
            return;
        }

        fadingOutWallpaper = null;
        DisposeUnlessBundled(fading);
    }

    private CancellationToken GetFadeToken()
    {
        wallpaperFadeCancellation?.Cancel();
        wallpaperFadeCancellation?.Dispose();
        wallpaperFadeCancellation = new CancellationTokenSource();
        return wallpaperFadeCancellation.Token;
    }

    /// <summary>ADR-016：降动效切换时取消在途淡化动画；释放仍由视图摘除引用后回调完成。</summary>
    private void FinishWallpaperFade()
    {
        wallpaperFadeCancellation?.Cancel();
    }

}
