using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 管理横幅图片的并发下载、经由 <see cref="BannerImageDecoder"/> 的后台线程解码、
/// UI 线程位图替换、取消与释放。
/// </summary>
internal sealed class BannerImagePreloader : IDisposable
{
    private const int MaxConcurrentBannerImageLoads = 4;

    private readonly RemoteImageStore remoteImageStore;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Func<Action, Task> invokeOnUiAsync;
    private CancellationTokenSource? preloadCts;
    private bool disposed;

    /// <summary>初始化横幅图片预加载器。</summary>
    public BannerImagePreloader(
        RemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        Func<Action, Task> invokeOnUiAsync)
    {
        this.remoteImageStore = remoteImageStore;
        this.diagnostics = diagnostics;
        this.invokeOnUiAsync = invokeOnUiAsync;
    }

    /// <summary>取消并释放当前进行中的预加载批次。</summary>
    public void CancelPending()
    {
        preloadCts?.Cancel();
        preloadCts?.Dispose();
        preloadCts = null;
    }

    /// <summary>为指定横幅条目启动新一轮预加载批次，并取代之前的在途批次。</summary>
    public void StartPreload(
        IReadOnlyList<RemoteContentItem> items,
        Func<RemoteContentItem, bool> isStillActive)
    {
        if (disposed)
        {
            return;
        }

        CancelPending();
        preloadCts = new CancellationTokenSource();
        var token = preloadCts.Token;
        var snapshot = items.ToArray();
        _ = PreloadBannerImagesAsync(snapshot, isStillActive, token);
    }

    /// <summary>摘除并释放指定横幅条目上已加载的全部位图。</summary>
    public static void DisposeBitmaps(IEnumerable<RemoteContentItem> items)
    {
        foreach (var item in items)
        {
            var previous = item.BannerBitmap;
            item.BannerBitmap = null;
            previous?.Dispose();
        }
    }

    /// <summary>取消进行中的预加载任务并标记预加载器已释放。</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancelPending();
    }

    private async Task PreloadBannerImagesAsync(
        RemoteContentItem[] snapshot,
        Func<RemoteContentItem, bool> isStillActive,
        CancellationToken cancellationToken)
    {
        foreach (var item in snapshot)
        {
            if (string.IsNullOrWhiteSpace(item.ImageUrl))
            {
                item.MarkImageLoadFailed();
                continue;
            }

            item.MarkImageLoading();
        }

        using var concurrencyGate = new SemaphoreSlim(MaxConcurrentBannerImageLoads);
        var imageLoads = snapshot
            .Where(item => !string.IsNullOrWhiteSpace(item.ImageUrl))
            .Select(item => PreloadBannerImageAsync(item, concurrencyGate, isStillActive, cancellationToken));
        await Task.WhenAll(imageLoads);
    }

    private async Task PreloadBannerImageAsync(
        RemoteContentItem item,
        SemaphoreSlim concurrencyGate,
        Func<RemoteContentItem, bool> isStillActive,
        CancellationToken cancellationToken)
    {
        try
        {
            await concurrencyGate.WaitAsync(cancellationToken);
            try
            {
                var bytes = await remoteImageStore.GetCachedOrDownloadImageBytesAsync(
                    item.ImageUrl,
                    cancellationToken);
                if (bytes is null)
                {
                    if (!disposed)
                    {
                        await InvokeOnUiThreadAsync(item.MarkImageLoadFailed);
                    }

                    return;
                }

                // 解码放线程池：横幅每轮刷新全部重建，UI 线程解码会造成可感知
                // 卡顿。常规图不降采样（UniformToFill 全宽显示），仅钳制超大图的
                // 驻留尺寸（见 BannerImageDecoder）。
                var banner = await Task.Run(() => BannerImageDecoder.Decode(bytes));
                if (disposed || cancellationToken.IsCancellationRequested)
                {
                    banner.Dispose();
                    return;
                }

                await InvokeOnUiThreadAsync(() =>
                {
                    if (disposed || !isStillActive(item))
                    {
                        // 条目已被下一轮刷新丢弃：解码产物无人接收，就地释放。
                        banner.Dispose();
                        return;
                    }

                    // 先替换绑定引用再释放旧位图：绑定同步清空 Image.Source，保证任何
                    // 渲染帧都不会读到已释放的位图实现（ObjectDisposedException 崩溃面）。
                    var previous = item.BannerBitmap;
                    item.BannerBitmap = banner;
                    previous?.Dispose();
                    item.MarkImageLoaded();
                });
            }
            finally
            {
                concurrencyGate.Release();
            }
        }
        catch (OperationCanceledException) when (disposed || cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (disposed)
            {
                return;
            }

            await diagnostics.WarningAsync(
                "RemoteContent",
                $"Banner image load failed: {Services.ErrorDiagnostics.Describe(ex)}",
                CancellationToken.None);
            if (!disposed)
            {
                await InvokeOnUiThreadAsync(item.MarkImageLoadFailed);
            }
        }
    }

    private async Task InvokeOnUiThreadAsync(Action action)
    {
        if (disposed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await invokeOnUiAsync(action);
    }
}
