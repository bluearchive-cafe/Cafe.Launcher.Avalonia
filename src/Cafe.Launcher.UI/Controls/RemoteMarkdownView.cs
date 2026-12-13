using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Markdig;
using MarkView.Avalonia;
using MarkView.Avalonia.Extensions;
using MarkView.Avalonia.Rendering;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Markdown 表面：远程图片经宿主提供的缓存加载，外部链接经协议校验后打开。
/// </summary>
internal sealed class RemoteMarkdownView : MarkdownViewer
{
    /// <summary>提供启动器统一网络与缓存路径的图片字节加载器。</summary>
    public static readonly StyledProperty<Func<string, CancellationToken, Task<byte[]>>?> ImageLoaderProperty =
        AvaloniaProperty.Register<RemoteMarkdownView, Func<string, CancellationToken, Task<byte[]>>?>(nameof(ImageLoader));

    /// <summary>跟随覆盖层实际可见性，在退出动效结束后取消加载并释放图片。</summary>
    public static readonly StyledProperty<bool> IsDocumentActiveProperty =
        AvaloniaProperty.Register<RemoteMarkdownView, bool>(nameof(IsDocumentActive), true);

    private ImageScope? imageScope;

    /// <summary>至少一张远程图片仍在加载，正文和更新动作保持可用。</summary>
    public static readonly DirectProperty<RemoteMarkdownView, bool> IsImageLoadingProperty =
        AvaloniaProperty.RegisterDirect<RemoteMarkdownView, bool>(nameof(IsImageLoading), owner => owner.IsImageLoading);

    /// <summary>当前文档中至少一张远程图片加载失败。</summary>
    public static readonly DirectProperty<RemoteMarkdownView, bool> HasImageLoadFailedProperty =
        AvaloniaProperty.RegisterDirect<RemoteMarkdownView, bool>(nameof(HasImageLoadFailed), owner => owner.HasImageLoadFailed);

    private bool isImageLoading;
    private bool hasImageLoadFailed;

    /// <summary>当前文档是否仍有远程图片正在加载。</summary>
    public bool IsImageLoading => isImageLoading;
    /// <summary>当前文档是否存在加载失败的远程图片。</summary>
    public bool HasImageLoadFailed => hasImageLoadFailed;

    static RemoteMarkdownView()
    {
        // Documents own decoded bitmaps. MarkView's shared cache keys loader types, so reopening
        // would reuse a bitmap disposed with the previous document. Encoded bytes already use
        // the launcher's RemoteImageStore; keep decoded images within their document scope.
        MarkdownViewerDefaults.ImageCacheSize = 0;
    }

    /// <summary>构造 XAML 使用的 Markdown 查看器。</summary>
    public RemoteMarkdownView() : this(ExternalLinkService.Open)
    {
    }

    /// <summary>通过导航替身验证链接行为，测试不会启动系统浏览器。</summary>
    internal RemoteMarkdownView(Action<string?> openLink)
    {
        Extensions.Add(new RemoteImagesExtension(this));
        Pipeline = CreatePipeline();
        LinkClicked += (_, args) =>
        {
            args.Handled = true;
            if (ExternalLinkService.TryCreateAllowedUri(args.Url, out var uri))
            {
                openLink(uri.AbsoluteUri);
            }
        };
    }

    /// <summary>只提供字节加载行为，查看器负责位图的展示与释放。</summary>
    public Func<string, CancellationToken, Task<byte[]>>? ImageLoader
    {
        get => GetValue(ImageLoaderProperty);
        set => SetValue(ImageLoaderProperty, value);
    }

    /// <summary>覆盖层实际可见时为 true，包括退出动效期间。</summary>
    public bool IsDocumentActive
    {
        get => GetValue(IsDocumentActiveProperty);
        set => SetValue(IsDocumentActiveProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MarkdownProperty && string.IsNullOrEmpty(Markdown))
        {
            ReleaseImages();
            return;
        }
        if (change.Property == IsDocumentActiveProperty || change.Property == ImageLoaderProperty)
        {
            if (IsDocumentActive)
            {
                Pipeline = CreatePipeline();
            }
            else
            {
                ReleaseImages();
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsDocumentActive && Content is null && !string.IsNullOrEmpty(Markdown))
        {
            Pipeline = CreatePipeline();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseImages();
        base.OnDetachedFromVisualTree(e);
    }

    private static MarkdownPipeline CreatePipeline() => new MarkdownPipelineBuilder()
        .UseSupportedExtensions()
        .UseAlertBlocks()
        .Build();

    private void ReleaseImages()
    {
        // 先分离旧内容，避免任何渲染帧仍引用即将释放的位图。
        foreach (var image in this.GetVisualDescendants().OfType<Avalonia.Controls.Image>())
        {
            image.Source = null;
        }
        Content = null;
        imageScope?.Dispose();
        imageScope = null;
        SetImageState(false, false);
    }

    private void SetImageState(bool loading, bool failed)
    {
        SetAndRaise(IsImageLoadingProperty, ref isImageLoading, loading);
        SetAndRaise(HasImageLoadFailedProperty, ref hasImageLoadFailed, failed);
    }

    private sealed class RemoteImagesExtension(RemoteMarkdownView owner) : IMarkViewExtension
    {
        public void Register(AvaloniaRenderer renderer)
        {
            owner.ReleaseImages();
            var scope = new ImageScope(owner, owner.IsDocumentActive ? owner.ImageLoader : null);
            owner.imageScope = scope;
            // 替换库内默认 HTTP/data/资源加载器，所有出站请求仅经过启动器网络层。
            renderer.ImageLoaders.Clear();
            renderer.ImageLoaders.Add(scope);
        }
    }

    private sealed class ImageScope : IImageLoader, IDisposable
    {
        private readonly RemoteMarkdownView owner;
        private readonly Func<string, CancellationToken, Task<byte[]>>? loadBytes;
        private readonly CancellationTokenSource lifetime = new();
        private readonly CancellationToken lifetimeToken;
        private readonly List<Bitmap> bitmaps = [];
        private bool disposed;
        private int pendingImages;
        private bool hasFailedImages;

        public ImageScope(RemoteMarkdownView owner, Func<string, CancellationToken, Task<byte[]>>? loadBytes)
        {
            this.owner = owner;
            this.loadBytes = loadBytes;
            lifetimeToken = lifetime.Token;
        }

        private void ReportState()
        {
            if (!disposed && ReferenceEquals(owner.imageScope, this))
                owner.SetImageState(pendingImages > 0, hasFailedImages);
        }

        public bool CanLoad(string url) => loadBytes is not null
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http";

        public async Task<IImage?> LoadAsync(string url, CancellationToken cancellationToken = default)
        {
            if (disposed || !CanLoad(url)) return null;

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetimeToken);
            Bitmap? bitmap = null;
            try
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    pendingImages++;
                    ReportState();
                });
                var bytes = await loadBytes!(url, linked.Token).ConfigureAwait(false);
                bitmap = await Task.Run(() => BannerImageDecoder.Decode(bytes), linked.Token).ConfigureAwait(false);
                var decoded = bitmap;
                return await Dispatcher.UIThread.InvokeAsync<IImage?>(() =>
                {
                    if (disposed || linked.IsCancellationRequested)
                    {
                        decoded.Dispose();
                        return null;
                    }

                    bitmaps.Add(decoded);
                    return decoded;
                });
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                bitmap?.Dispose();
                return null;
            }
            catch (Exception)
            {
                // 图片失败不影响 Markdown 正文、下载动作或其他图片。
                bitmap?.Dispose();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    hasFailedImages = true;
                });
                return null;
            }
            finally
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    pendingImages--;
                    ReportState();
                });
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            foreach (var bitmap in bitmaps)
            {
                bitmap.Dispose();
            }
            bitmaps.Clear();
        }
    }
}
