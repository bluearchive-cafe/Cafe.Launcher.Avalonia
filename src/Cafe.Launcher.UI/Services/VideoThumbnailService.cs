using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Controls.VideoBackground;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Services;

/// <summary>加载 MP4 内嵌封面图或静音抓取的小尺寸视频首帧。返回的图像由调用方负责释放。</summary>
internal sealed class VideoThumbnailService(ILauncherDiagnostics diagnostics)
{
    /// <summary>首帧抓取超时预算；测试可缩短该值以快速验证超时清理逻辑。</summary>
    internal static TimeSpan CaptureTimeout = TimeSpan.FromSeconds(5);

    /// <summary>优先加载 MP4 内嵌封面，其次抓取首帧；两者均不可用时返回 <see langword="null"/>。</summary>
    public async Task<IImage?> LoadThumbnailAsync(string? path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path) || !VideoBackgroundRuntime.IsVideoFile(path) || !File.Exists(path)) return null;
        try
        {
            var image = await Task.Run(() => LoadThumbnail(path, cancellationToken), cancellationToken);
            BitmapLifetime.ThrowIfCancellationRequested(image, cancellationToken);
            return image;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync("Background",
                $"Video thumbnail capture failed\npath: {path}\nexception: {exception.Message}", CancellationToken.None);
            return null;
        }
    }

    private static Bitmap? LoadThumbnail(string path, CancellationToken cancellationToken)
    {
        if (Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            && TryLoadEmbeddedCover(path, cancellationToken) is { } cover)
            return cover;
        cancellationToken.ThrowIfCancellationRequested();
        var library = VideoBackgroundRuntime.FindLibraryPath();
        if (library is null) return null;
        var frame = CaptureFirstFrame(library, path, cancellationToken);
        if (frame is null) return null;
        cancellationToken.ThrowIfCancellationRequested();
        // bgr0 的填充字节内容未定义，需统一规范为不透明：色板提取会直接拷贝这些字节到 BGRA 缓冲区，
        // 若填充字节为 0 会被误判为完全透明。
        for (var offset = 3; offset < frame.Pixels.Length; offset += 4)
            frame.Pixels[offset] = byte.MaxValue;
        var pinned = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pinned.AddrOfPinnedObject(),
                new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.Width * 4);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static Bitmap? TryLoadEmbeddedCover(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var file = File.OpenRead(path);
            var bytes = Mp4CoverReader.Read(file, cancellationToken);
            if (bytes is null) return null;
            using var encoded = new MemoryStream(bytes, writable: false);
            var image = Bitmap.DecodeToHeight(encoded, 176, BitmapInterpolationMode.HighQuality);
            if (image.PixelSize.Width > 256)
            {
                image.Dispose();
                encoded.Position = 0;
                image = Bitmap.DecodeToWidth(encoded, 256, BitmapInterpolationMode.HighQuality);
            }
            BitmapLifetime.ThrowIfCancellationRequested(image, cancellationToken);
            return image;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 内嵌封面为可选项：元数据损坏或图像无法解码时，仍可回退到抓取视频首帧。
            return null;
        }
    }

    private static MpvNative.VideoFrame? CaptureFirstFrame(string library, string path, CancellationToken cancellationToken)
    {
        using var native = VideoBackgroundRuntime.OpenLibrary(library);
        var player = native.NewPlayer();
        if (player == 0) throw new InvalidOperationException("mpv_create failed.");
        try
        {
            VideoBackgroundControl.ConfigurePlayer(native, player, playbackPaused: true);
            foreach (var option in new[]
            {
                ("vo", "null"), ("audio", "no"), ("hwdec", "no"), ("loop-file", "no"),
                ("start", "0"), ("resume-playback", "no"),
                ("vf", "lavfi=[scale=256:176:force_original_aspect_ratio=decrease]")
            }) MpvNative.Check(native.SetOption(player, option.Item1, option.Item2), option.Item1);
            MpvNative.Check(native.InitializePlayer(player), "initialize thumbnail");
            native.Load(player, path);
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < CaptureTimeout)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var eventPointer = native.WaitEvent(player, 0.05);
                if (eventPointer == 0) continue;
                var playerEvent = Marshal.PtrToStructure<MpvNative.PlayerEvent>(eventPointer);
                if (playerEvent.Id == 7) return null;
                if (native.Read(player, "video-params/w") != "unavailable"
                    && native.CaptureVideoFrame(player) is { } frame)
                    return frame;
            }
            throw new TimeoutException("Video thumbnail capture timed out.");
        }
        finally
        {
            native.DestroyPlayer(player);
        }
    }
}
