using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 视频背景的首帧/封面截取流程：每次选中视频按文件指纹发起一次截取，换源时取消
/// 在途任务但保留已交付的帧供切回复用；迟到的旧结果按指纹与代数丢弃。只产出预览
/// 用的缩略图，不改变壁纸本身。
/// </summary>
internal sealed class VideoThumbnailFlow : IDisposable
{
    private readonly Func<string, CancellationToken, Task<IImage?>> loader;
    private readonly LatestRefresh refresh = new();
    private IImage? thumbnail;
    private string? sourceKey;
    private int generation;
    private bool disposed;

    public VideoThumbnailFlow(Func<string, CancellationToken, Task<IImage?>>? loader = null)
    {
        this.loader = loader ?? ((_, _) => Task.FromResult<IImage?>(null));
    }

    /// <summary>当已交付的缩略图发生变更或被清空时触发。</summary>
    public event Action? ThumbnailChanged;

    /// <summary>当前在途的截帧任务，独立于设置界面的展示预览。</summary>
    public Task Pending => refresh.Pending;

    /// <summary>已交付的首帧缩略图；若尚未到达或已清空则为 <see langword="null"/>。</summary>
    public IImage? Thumbnail => thumbnail;

    /// <summary>发起首帧截取；若当前文件指纹对应的缩略图已存在则直接复用。</summary>
    public void Request(string path, string? fingerprint)
    {
        // 同一文件指纹的缩略图可跨「切回静态再选中」复用：每次重新截帧都要再起一个
        // 临时 libmpv 解码器，既耗 CPU 又会导致原生内存分配随切换次数累积。
        if (fingerprint is not null && sourceKey == fingerprint && thumbnail is not null)
        {
            return;
        }

        Clear();
        sourceKey = fingerprint;
        var requestGeneration = generation;
        refresh.Run(null, async cancellationToken =>
        {
            try
            {
                var image = await loader(path, cancellationToken);
                // 只按「指纹 + 代数」判定陈旧：静态背景下完成的首帧仍属于该视频，
                // 保留下来供下次选中复用；换了来源或文件内容则丢弃。
                if (disposed || cancellationToken.IsCancellationRequested || requestGeneration != generation
                    || sourceKey != fingerprint)
                {
                    (image as IDisposable)?.Dispose();
                    return;
                }

                thumbnail = image;
                ThumbnailChanged?.Invoke();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        });
    }

    /// <summary>
    /// 获取当前选中视频的首帧缩略图，等待在途截帧完成但不取消它；调用方仅借用返回的位图。
    /// </summary>
    public async Task<Bitmap?> GetThumbnailAsync(CancellationToken cancellationToken)
    {
        if (sourceKey is null)
        {
            return null;
        }

        await refresh.Pending.WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return thumbnail as Bitmap;
    }

    /// <summary>取消在途截帧但保留已交付的缩略图，供再次选中同一文件时复用。</summary>
    public void CancelPending()
    {
        generation++;
        refresh.Cancel();
    }

    /// <summary>取消在途截帧，并在数据绑定稳定后释放已交付的缩略图。</summary>
    public void Clear()
    {
        generation++;
        refresh.Cancel();
        sourceKey = null;
        var old = thumbnail;
        thumbnail = null;
        ThumbnailChanged?.Invoke();
        BitmapLifetime.ReleaseAfterBindingsSettle(old);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Clear();
    }
}
