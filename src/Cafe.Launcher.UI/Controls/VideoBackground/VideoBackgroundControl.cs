using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Cafe.Launcher.UI.Controls.VideoBackground;

/// <summary>可合成的视频背景。GL 资源仅在 OpenGlControlBase 的 GL 生命周期内创建和释放。</summary>
internal sealed class VideoBackgroundControl : OpenGlControlBase
{
    internal static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, string?>(nameof(Source));
    internal static readonly StyledProperty<bool> PlaybackPausedProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, bool>(nameof(PlaybackPaused), true);
    /// <summary>展示暂停播放器的画面，以便减弱动态效果模式显示静帧而非回退背景。</summary>
    internal static readonly StyledProperty<bool> ShowStillFrameProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, bool>(nameof(ShowStillFrame));
    internal static readonly StyledProperty<int> VolumeProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, int>(nameof(Volume));
    internal static readonly StyledProperty<Stretch> StretchProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, Stretch>(nameof(Stretch), Stretch.UniformToFill);
    internal static readonly StyledProperty<Color> FillColorProperty =
        AvaloniaProperty.Register<VideoBackgroundControl, Color>(nameof(FillColor), Colors.Black);

    private readonly string libraryPath;
    private readonly Action requestFrame;
    private readonly DispatcherTimer eventTimer;
    private MpvNative? native;
    private MpvNative.GetProc? getProc;
    private MpvNative.UpdateCallback? update;
    private nint player;
    private nint renderer;
    private nint framebuffer;
    private nint renderParameters;
    private string? loadedSource;
    private int pendingFrame;
    private int generation;
    private bool failed;
    private bool firstFrame;
    private bool videoSizeKnown;

    internal VideoBackgroundControl(string libraryPath)
    {
        this.libraryPath = libraryPath;
        IsHitTestVisible = false;
        Focusable = false;
        requestFrame = RequestFrameOnUiThread;
        eventTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        eventTimer.Tick += ReadPlayerEvents;
    }

    internal string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    internal bool PlaybackPaused { get => GetValue(PlaybackPausedProperty); set => SetValue(PlaybackPausedProperty, value); }
    internal bool ShowStillFrame { get => GetValue(ShowStillFrameProperty); set => SetValue(ShowStillFrameProperty, value); }
    internal int Volume { get => GetValue(VolumeProperty); set => SetValue(VolumeProperty, value); }
    internal Stretch Stretch { get => GetValue(StretchProperty); set => SetValue(StretchProperty, value); }
    internal Color FillColor { get => GetValue(FillColorProperty); set => SetValue(FillColorProperty, value); }

#if VIDEO_RETENTION_TEST
    internal (int Players, int Renderers, int Allocations) NativeResourceCounts =>
        (player == 0 ? 0 : 1, renderer == 0 ? 0 : 1, native?.AllocationCount ?? 0);
    internal long DiagnosticFrames { get; private set; }
#endif

    /// <summary>首帧进入合成路径后通知窗口隐藏被完全遮挡的静态壁纸。</summary>
    internal event Action? FirstFrameReady;
    /// <summary>在 UI 调度中报告当前文件的播放失败；调用方切回静态背景。</summary>
    internal event Action<string, Exception>? PlaybackFailed;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            failed = false;
            firstFrame = false;
            videoSizeKnown = false;
            generation++;
            RequestNextFrameRendering();
        }
        else if (change.Property == PlaybackPausedProperty || change.Property == VolumeProperty
                 || change.Property == StretchProperty || change.Property == FillColorProperty)
        {
            try { ApplyPlaybackProperties(); }
            catch (Exception exception) { ReportFailure(exception); }
            if (change.Property == PlaybackPausedProperty && !PlaybackPaused) RequestNextFrameRendering();
        }
        else if (change.Property == ShowStillFrameProperty && ShowStillFrame)
        {
            // 播放中途切入静帧模式时应显示视频首帧，
            // 而非开启减弱动态效果当下所处的任意帧。
            if (firstFrame) SeekToStart();
            if (this.IsAttachedToVisualTree()) RequestNextFrameRendering();
        }
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        // 当前视频源延迟到 OnOpenGlRender 中初始化，
        // 避免快速切换草稿时初始化已被取代的旧源。
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (string.IsNullOrWhiteSpace(Source))
        {
            // 保留窗口的 GL 承载面，释放媒体资源并交回透明帧。反复分离承载面会在
            // 当前 Avalonia/驱动组合中逐轮保留 GPU 内存，纯 GL 对照也能复现。
            ReleasePlayer();
            gl.ClearColor(0, 0, 0, 0);
            gl.Clear(GlConsts.GL_COLOR_BUFFER_BIT);
            return;
        }
        if (failed) return;
        try
        {
            if (native is null) InitializePlayer(gl);
            if (native is null) return;
            if (loadedSource != Source)
            {
                loadedSource = Source;
                native.Load(player, loadedSource);
            }
            var size = GetFramebufferSize(Bounds.Size, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
            Marshal.StructureToPtr(new MpvNative.Framebuffer(fb, size.Width, size.Height), framebuffer, false);
            MpvNative.Check(native.Draw(renderer, renderParameters), "render");
#if VIDEO_RETENTION_TEST
            DiagnosticFrames++;
#endif
            if (CanPresentFirstFrame(firstFrame, videoSizeKnown, PlaybackPaused, ShowStillFrame))
            {
                firstFrame = true;
                var currentGeneration = generation;
                Dispatcher.UIThread.Post(() =>
                {
                    if (currentGeneration != generation || renderer == 0 || failed) return;
                    // 暂停状态可能在渲染完成之后、此 UI 回调执行之前到达。
                    if (PlaybackPaused && !ShowStillFrame) { firstFrame = false; return; }
                    FirstFrameReady?.Invoke();
                });
            }
        }
        catch (Exception exception)
        {
            ReleasePlayer();
            ReportFailure(exception);
        }
    }

    /// <summary>
    /// 判断是否允许呈现首帧：初始暂停的播放器尚未输出画面时保留不透明回退背景；
    /// 静帧模式除外，此时由暂停帧直接替代回退背景。
    /// </summary>
    internal static bool CanPresentFirstFrame(bool alreadyPresented, bool sizeKnown, bool playbackPaused, bool showStillFrame) =>
        !alreadyPresented && sizeKnown && (!playbackPaused || showStillFrame);

    private void InitializePlayer(GlInterface gl)
    {
        native = VideoBackgroundRuntime.OpenLibrary(libraryPath);
        player = native.NewPlayer();
        if (player == 0) throw new InvalidOperationException("mpv_create failed.");
        ConfigurePlayer(native, player, PlaybackPaused);
        MpvNative.Check(native.InitializePlayer(player), "initialize");
        getProc = (_, name) =>
        {
            try
            {
                return gl.GetProcAddress(name);
            }
            catch
            {
                // 严禁托管异常跨越 libmpv C ABI 边界向上展开。
                return 0;
            }
        };
        var init = native.Allocate(new MpvNative.GlInit(Marshal.GetFunctionPointerForDelegate(getProc)));
        MpvNative.Check(native.NewRender(out renderer, player,
            native.Parameters(new(1, native.String("opengl")), new(2, init))), "render_context_create");
        framebuffer = native.Allocate(new MpvNative.Framebuffer(0, 1, 1));
        renderParameters = native.Parameters(new(3, framebuffer), new(4, native.Allocate(1)), new(12, native.Allocate(0)));
        update = _ =>
        {
            try
            {
                QueueFrame();
            }
            catch
            {
                // 严禁托管异常跨越 libmpv C ABI 边界向上展开。
            }
        };
        native.SetUpdateCallback(renderer, Marshal.GetFunctionPointerForDelegate(update), 0);
        ApplyPlaybackProperties();
        eventTimer.Start();
    }

    /// <summary>在初始化前配置背景播放器的播放参数与媒体访问限制。</summary>
    internal static void ConfigurePlayer(MpvNative native, nint player, bool playbackPaused)
    {
        foreach (var option in new[]
        {
            ("config", "no"), ("load-scripts", "no"), ("vo", "libmpv"),
            ("hwdec", "auto"), ("loop-file", "inf"), ("volume", "0"),
            ("pause", playbackPaused ? "yes" : "no"), ("sub-auto", "no"),
            // 背景仅允许播放本地媒体，不作为播放列表或网络客户端使用；
            // 分别禁用 mpv 外部引用与 FFmpeg 嵌套协议。
            ("access-references", "no"), ("autoload-files", "no"),
            ("demuxer-lavf-o", "protocol_whitelist=[file]"),
            ("stream-lavf-o", "protocol_whitelist=[file]"),
        })
        {
            MpvNative.Check(native.SetOption(player, option.Item1, option.Item2), option.Item1);
        }
    }

    private void ApplyPlaybackProperties()
    {
        if (native is null || player == 0) return;
        MpvNative.Check(native.SetProperty(player, "pause", PlaybackPaused ? "yes" : "no"), "pause");
        MpvNative.Check(native.SetProperty(player, "volume", Math.Clamp(Volume, 0, 100).ToString(CultureInfo.InvariantCulture)), "volume");
        MpvNative.Check(native.SetProperty(player, "keepaspect", Stretch == Stretch.Fill ? "no" : "yes"), "keepaspect");
        MpvNative.Check(native.SetProperty(player, "panscan", Stretch == Stretch.UniformToFill ? "1" : "0"), "panscan");
        SetBackgroundColor(native, player, FillColor);
    }

    /// <summary>优先使用新版属性名设置背景色，仅在属性不存在时回退到 mpv 0.38 之前的旧属性名。</summary>
    internal static void SetBackgroundColor(MpvNative native, nint player, Color color)
    {
        const int PropertyNotFound = -8; // MPV_ERROR_PROPERTY_NOT_FOUND
        var value = FormatFillColor(color);
        var result = native.SetProperty(player, "background-color", value);
        if (result == PropertyNotFound) result = native.SetProperty(player, "background", value);
        MpvNative.Check(result, "background color");
    }

    /// <summary>将暂停中的播放器定位回首帧，且不开始播放。</summary>
    private void SeekToStart()
    {
        if (native is null || player == 0) return;
        try { MpvNative.Check(native.SetProperty(player, "time-pos", "0"), "time-pos"); }
        catch (Exception exception) { ReportFailure(exception); }
    }

    private void QueueFrame()
    {
        try
        {
            if (Interlocked.Exchange(ref pendingFrame, 1) == 0)
            {
                Dispatcher.UIThread.Post(requestFrame, DispatcherPriority.Render);
            }
        }
        catch
        {
            // 严禁托管异常逃逸回 libmpv 的渲染更新回调。
        }
    }

    private void RequestFrameOnUiThread()
    {
        Interlocked.Exchange(ref pendingFrame, 0);
        if (renderer != 0 && !failed && this.IsAttachedToVisualTree()) RequestNextFrameRendering();
    }

    private void ReadPlayerEvents(object? sender, EventArgs e)
    {
        if (native is null || player == 0) return;
        if (!videoSizeKnown && int.TryParse(native.Read(player, "video-params/w"), out var width) && width > 0)
        {
            videoSizeKnown = true;
            RequestNextFrameRendering();
        }
        for (var i = 0; i < 32; i++)
        {
            var eventPointer = native.WaitEvent(player, 0);
            if (eventPointer == 0) break;
            var playerEvent = Marshal.PtrToStructure<MpvNative.PlayerEvent>(eventPointer);
            if (playerEvent.Id == 0) break;
            // MPV_EVENT_END_FILE：错误原因（4）后紧跟 libmpv 错误码。
            if (playerEvent.Id == 7 && playerEvent.Data != 0 && Marshal.ReadInt32(playerEvent.Data) == 4)
            {
                ReportFailure(new InvalidOperationException($"libmpv playback failed: {Marshal.ReadInt32(playerEvent.Data, sizeof(int))}"));
                break;
            }
        }
    }

    private void ReportFailure(Exception exception)
    {
        if (failed || Source is not { } source) return;
        failed = true;
        var currentGeneration = generation;
        Dispatcher.UIThread.Post(() =>
        {
            if (currentGeneration == generation && Source == source) PlaybackFailed?.Invoke(source, exception);
        });
    }

    protected override void OnOpenGlDeinit(GlInterface gl) => ReleasePlayer();

    private void ReleasePlayer()
    {
        generation++;
        eventTimer.Stop();
        if (native is null) return;
        if (renderer != 0)
        {
            native.SetUpdateCallback(renderer, 0, 0);
            native.DestroyRender(renderer);
            renderer = 0;
        }
        if (player != 0)
        {
            native.DestroyPlayer(player);
            player = 0;
        }
        native.Dispose();
        native = null;
        loadedSource = null;
        GC.KeepAlive(getProc);
        GC.KeepAlive(update);
        getProc = null;
        update = null;
    }

    /// <summary>与 Avalonia OpenGlControlBase 的物理 FBO 截断规则一致。</summary>
    internal static PixelSize GetFramebufferSize(Size size, double scaling) =>
        new(Math.Max(1, (int)(size.Width * scaling)), Math.Max(1, (int)(size.Height * scaling)));

    /// <summary>将颜色格式化为 mpv 要求的十六进制数值语法（Avalonia 可能把命名色格式化为 "Black"）。</summary>
    internal static string FormatFillColor(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
