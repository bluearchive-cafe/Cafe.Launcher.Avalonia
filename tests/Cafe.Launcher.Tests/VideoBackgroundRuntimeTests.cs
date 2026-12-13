using System.Net.Sockets;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Cafe.Launcher.UI.Controls.VideoBackground;

namespace Cafe.Launcher.Tests;

public sealed class VideoBackgroundRuntimeTests
{
    private static byte[] TwoByTwoYuv4Mpeg() =>
        [.. Encoding.ASCII.GetBytes("YUV4MPEG2 W2 H2 F1:1 Ip A1:1 C420jpeg\nFRAME\n"), 16, 16, 16, 16, 128, 128];

    private static string RequireMpvLibrary()
    {
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        return library;
    }

    private static Task WaitForEndFileErrorAsync(MpvNative native, nint player, string reason) =>
        TestWait.UntilAsync(() =>
        {
            var ev = Marshal.PtrToStructure<MpvNative.PlayerEvent>(native.WaitEvent(player, 0));
            return ev.Id == 7 && ev.Data != 0 && Marshal.ReadInt32(ev.Data) == 4;
        }, TimeSpan.FromSeconds(5), reason);

    private static void ConfigureHeadlessPlayer(MpvNative native, nint player, bool paused)
    {
        VideoBackgroundControl.ConfigurePlayer(native, player, playbackPaused: paused);
        MpvNative.Check(native.SetOption(player, "vo", "null"), "vo");
        MpvNative.Check(native.SetOption(player, "audio", "no"), "audio");
    }

    [Fact]
    public void GetLibraryPaths_UsesArchitectureSpecificTrustedLocations()
    {
        var linux = VideoBackgroundRuntime.GetLibraryPaths(OSPlatform.Linux, Architecture.X64, "base");
        Assert.Equal(Path.Combine("base", "libmpv", "linux-x64", "libmpv.so.2"), linux[0]);
        Assert.Contains("/usr/lib/x86_64-linux-gnu/libmpv.so.2", linux);
        var mac = VideoBackgroundRuntime.GetLibraryPaths(OSPlatform.OSX, Architecture.Arm64, "base");
        Assert.Equal(Path.Combine("base", "libmpv", "osx-arm64", "libmpv.2.dylib"), mac[0]);
        Assert.Contains("/opt/homebrew/lib/libmpv.2.dylib", mac);
        Assert.DoesNotContain("/usr/local/lib/libmpv.2.dylib", mac);
        Assert.Empty(VideoBackgroundRuntime.GetLibraryPaths(OSPlatform.Linux, Architecture.X86, "base"));
    }

    [Fact]
    public void LinuxSystemLibraryPaths_UseOnlyAbsoluteArchitectureSpecificLocations()
    {
        var paths = VideoBackgroundRuntime.GetLinuxSystemLibraryPaths(Architecture.X64, "libasound.so.2");
        Assert.Contains("/usr/lib/x86_64-linux-gnu/libasound.so.2", paths);
        Assert.All(paths, p => Assert.StartsWith("/", p, StringComparison.Ordinal));
        Assert.Empty(VideoBackgroundRuntime.GetLinuxSystemLibraryPaths(Architecture.X86, "libasound.so.2"));
    }

    [Fact]
    public async Task OpenLibraryCandidates_WhenFirstLibraryIsInvalid_LoadsTheNextRuntime()
    {
        var available = RequireMpvLibrary();
        using var dir = TestDirectory.Create();
        var invalid = dir.Sub("invalid-library");
        await File.WriteAllTextAsync(invalid, "not a native library");
        var before = MpvNative.ActiveLibraryCount;
        using (var native = VideoBackgroundRuntime.OpenLibraryCandidates([invalid, invalid, available]))
        {
            var player = native.NewPlayer();
            Assert.NotEqual(0, player);
            native.DestroyPlayer(player);
        }
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
    }

    [Fact]
    public void OpenLibraryCandidates_WhenNoneExist_ReportsUnavailable()
    {
        using var dir = TestDirectory.Create();
        Assert.Throws<DllNotFoundException>(() => VideoBackgroundRuntime.OpenLibraryCandidates([dir.Sub("missing")]));
    }

    [Fact]
    public void CaptureVideoFrame_WhenFrameUnavailable_ReusesCommandArgumentsAndReleasesThem()
    {
        var native = new MpvNative(RequireMpvLibrary());
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            MpvNative.Check(native.SetOption(player, "vo", "null"), "vo");
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            Assert.Null(native.CaptureVideoFrame(player));
            var allocations = native.AllocationCount;
            Assert.Null(native.CaptureVideoFrame(player));
            Assert.Equal(allocations, native.AllocationCount);
        }
        finally { native.DestroyPlayer(player); native.Dispose(); }
        Assert.Equal(0, native.AllocationCount);
        Assert.Throws<ObjectDisposedException>(() => native.CaptureVideoFrame(0));
    }

    [Fact]
    public void FormatFillColor_WhenAvaloniaUsesNamedColor_ReturnsNumericMpvSyntax()
    {
        Assert.Equal("#FF000000", VideoBackgroundControl.FormatFillColor(Colors.Black));
        Assert.Equal("#80112233", VideoBackgroundControl.FormatFillColor(Color.FromArgb(128, 17, 34, 51)));
    }

    [Theory]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, true, true, true, true)]
    [InlineData(false, false, true, true, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, true, false)]
    public void CanPresentFirstFrame_RequiresKnownSizeAndEitherPlaybackOrStillFrame(
        bool alreadyPresented, bool sizeKnown, bool paused, bool showStillFrame, bool expected) =>
        Assert.Equal(expected, VideoBackgroundControl.CanPresentFirstFrame(alreadyPresented, sizeKnown, paused, showStillFrame));

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("wallpaper.png", false)]
    [InlineData("movie.MP4", true)]
    [InlineData("movie.mkv", true)]
    [InlineData("movie.webm", true)]
    public void IsVideoFile_RecognizesOnlySupportedExtensions(string? path, bool expected) =>
        Assert.Equal(expected, VideoBackgroundRuntime.IsVideoFile(path));

    [Theory]
    [InlineData(1, 1300, 754)]
    [InlineData(1.25, 1625, 942)]
    [InlineData(1.5, 1950, 1131)]
    [InlineData(2, 2600, 1508)]
    public void FramebufferSize_UsesAvaloniaPhysicalPixelTruncation(double scale, int width, int height) =>
        Assert.Equal(new PixelSize(width, height), VideoBackgroundControl.GetFramebufferSize(new Size(1300, 754), scale));

    [Fact]
    public void NativeRenderParameters_MatchCAbiAlignment()
    {
        // mpv_render_param is { enum, void* }; an incorrectly packed struct corrupts
        // the parameter list before a managed exception can be raised.
        Assert.Equal(IntPtr.Size == 8 ? 16 : 8, Marshal.SizeOf<MpvNative.Parameter>());
        Assert.Equal(IntPtr.Size, Marshal.OffsetOf<MpvNative.Parameter>("Data").ToInt32());
        Assert.Equal(16, Marshal.SizeOf<MpvNative.Framebuffer>());
        Assert.Equal(IntPtr.Size * 2, Marshal.SizeOf<MpvNative.GlInit>());
    }

    [Fact]
    public void NativeRuntime_WhenExportIsMissing_ReleasesLibrary()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses a known Windows library without mpv exports.");
        var before = MpvNative.ActiveLibraryCount;
        Assert.Throws<EntryPointNotFoundException>(() => new MpvNative(Path.Combine(Environment.SystemDirectory, "kernel32.dll")));
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
    }

    [Fact]
    public void SafeHandles_DisposeIsIdempotentAndTracksActiveLibraryCount()
    {
        using var memory = new MpvNative.SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(16));
        Assert.False(memory.IsClosed);
        memory.Dispose();
        Assert.True(memory.IsClosed);
        memory.Dispose();

        var libraryPath = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "kernel32.dll")
            : OperatingSystem.IsLinux() ? "libc.so.6"
            : OperatingSystem.IsMacOS() ? "/usr/lib/libSystem.B.dylib"
            : null;
        Assert.SkipUnless(libraryPath is not null, "Requires Windows, Linux, or macOS.");
        Assert.NotNull(libraryPath);

        var before = MpvNative.ActiveLibraryCount;
        using var library = new MpvNative.SafeNativeLibraryHandle(NativeLibrary.Load(libraryPath), trackActiveCount: true);
        Assert.False(library.IsClosed);
        Assert.Equal(before + 1, MpvNative.ActiveLibraryCount);
        library.Dispose();
        Assert.True(library.IsClosed);
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
        library.Dispose();
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
    }

    [Fact]
    public async Task BundledRuntime_AppliesPlaybackSettingsReportsInvalidMediaAndReleasesArena()
    {
        var library = RequireMpvLibrary();
        var before = MpvNative.ActiveLibraryCount;
        var native = new MpvNative(library);
        using var dir = TestDirectory.Create();
        var invalidMedia = dir.Sub("invalid.mp4");
        await File.WriteAllTextAsync(invalidMedia, "not a movie");
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            foreach (var (k, v) in new[] { ("config", "no"), ("vo", "null"), ("audio", "no") }) MpvNative.Check(native.SetOption(player, k, v), k);
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            foreach (var (k, v) in new[] { ("pause", "yes"), ("volume", "35"), ("keepaspect", "yes"), ("panscan", "1") }) MpvNative.Check(native.SetProperty(player, k, v), k);
            VideoBackgroundControl.SetBackgroundColor(native, player, Colors.Black);
            Assert.Equal("yes", native.Read(player, "pause"));
            MpvNative.Check(native.SetProperty(player, "pause", "no"), "resume");
            Assert.Equal("no", native.Read(player, "pause"));
            Assert.Equal("unavailable", native.Read(player, "nonexistent-property"));
            Assert.Contains("mpv", native.Read(player, "mpv-version"), StringComparison.OrdinalIgnoreCase);
            if (library.StartsWith(Path.Combine(AppContext.BaseDirectory, "libmpv") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                Assert.Contains("-Dgpl=false", native.Read(player, "mpv-configuration"), StringComparison.Ordinal);

            native.Load(player, invalidMedia);
            await WaitForEndFileErrorAsync(native, player, "Invalid media should produce an END_FILE error");

            native.Allocate(new MpvNative.Framebuffer(1, 100, 200));
            var utf8 = native.String("背景");
            Assert.Equal("背景", Marshal.PtrToStringUTF8(utf8));
            var parameters = native.Parameters(new MpvNative.Parameter(1, utf8));
            Assert.Equal(0, Marshal.PtrToStructure<MpvNative.Parameter>(parameters + Marshal.SizeOf<MpvNative.Parameter>()).Type);
            Assert.Equal(3, native.AllocationCount);
            Assert.Throws<InvalidOperationException>(() => MpvNative.Check(-1, "expected failure"));
        }
        finally { native.DestroyPlayer(player); native.Dispose(); native.Dispose(); }

        Assert.Equal(0, native.AllocationCount);
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
        Assert.Throws<ObjectDisposedException>(() => native.String("disposed"));
        Assert.Throws<ObjectDisposedException>(() => native.Parameters());
        Assert.Throws<ObjectDisposedException>(() => native.Allocate(0));
        Assert.Throws<ObjectDisposedException>(() => native.Read(0, "pause"));
        Assert.Throws<ObjectDisposedException>(() => native.Load(0, invalidMedia));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BundledRuntime_WhenLocalVideoContainsNetworkReferences_RejectsWithoutHttpRequests(bool hls)
    {
        var library = RequireMpvLibrary();
        using var dir = TestDirectory.Create();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var media = dir.Sub("background.mp4");
        await File.WriteAllTextAsync(media, hls
            ? $"#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXTINF:10,\nhttp://127.0.0.1:{port}/segment.ts\n#EXT-X-ENDLIST\n"
            : $"#EXTM3U\nhttp://127.0.0.1:{port}/video.mp4\n");
        using var cts = new CancellationTokenSource();
        var observation = ObserveHttpRequestAsync(listener, cts.Token);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            ConfigureHeadlessPlayer(native, player, paused: false);
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            native.Load(player, media);
            await WaitForEndFileErrorAsync(native, player, "Network references must end in a media error.");
        }
        finally { native.DestroyPlayer(player); await cts.CancelAsync(); }

        Assert.False(await observation, "A local background must not issue native HTTP requests.");
    }

    [Fact]
    public async Task Runtime_WhenGivenHttpAddress_DoesNotOpenNetworkConnection()
    {
        var library = RequireMpvLibrary();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource();
        var observation = ObserveHttpRequestAsync(listener, cts.Token);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            ConfigureHeadlessPlayer(native, player, paused: false);
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            var rejectedByPath = false;
            try { native.Load(player, $"http://127.0.0.1:{port}/background.mp4"); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { rejectedByPath = true; }
            if (!rejectedByPath) await WaitForEndFileErrorAsync(native, player, "A URI-like path must fail as a local file.");
        }
        finally { native.DestroyPlayer(player); await cts.CancelAsync(); }
        Assert.False(await observation, "The player must not open a top-level HTTP URL.");
    }

    [Fact]
    public async Task BundledRuntime_WithProductionAccessPolicy_DecodesLocalVideo()
    {
        var library = RequireMpvLibrary();
        using var dir = TestDirectory.Create();
        var media = dir.Sub("local.mp4");
        await File.WriteAllBytesAsync(media, TwoByTwoYuv4Mpeg());
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            ConfigureHeadlessPlayer(native, player, paused: true);
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            native.Load(player, media);
            await TestWait.UntilAsync(() => native.Read(player, "video-params/w") == "2",
                TimeSpan.FromSeconds(5), "Local media must still decode with network references disabled.");
        }
        finally { native.DestroyPlayer(player); }
    }

    [Fact]
    public async Task Runtime_WithThumbnailOptions_CapturesTheFirstFrame()
    {
        var library = RequireMpvLibrary();
        using var dir = TestDirectory.Create();
        var media = dir.Sub("frame.mp4");
        await File.WriteAllBytesAsync(media, TwoByTwoYuv4Mpeg());
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            ConfigureHeadlessPlayer(native, player, paused: true);
            foreach (var (k, v) in new[]
            {
                ("hwdec", "no"), ("loop-file", "no"), ("start", "0"), ("resume-playback", "no"),
                ("vf", "lavfi=[scale=256:176:force_original_aspect_ratio=decrease]")
            }) MpvNative.Check(native.SetOption(player, k, v), k);
            MpvNative.Check(native.InitializePlayer(player), "initialize thumbnail");
            native.Load(player, media);
            MpvNative.VideoFrame? frame = null;
            await TestWait.UntilAsync(() => { _ = native.WaitEvent(player, 0); frame = native.CaptureVideoFrame(player); return frame is not null; },
                TimeSpan.FromSeconds(5), "The thumbnail player must return a decoded frame.");
            Assert.NotNull(frame);
            Assert.InRange(frame.Width, 1, 256);
            Assert.InRange(frame.Height, 1, 176);
            Assert.Equal(frame.Width * frame.Height * 4, frame.Pixels.Length);
        }
        finally { native.DestroyPlayer(player); }
    }

    [Fact]
    public void SafeNativeLibraryHandle_AndGlInit_HonorInvariants()
    {
        var before = MpvNative.ActiveLibraryCount;
        using var invalid = new MpvNative.SafeNativeLibraryHandle(0, trackActiveCount: true);
        Assert.True(invalid.IsInvalid);
        Assert.Equal(before, MpvNative.ActiveLibraryCount);

        var init = new MpvNative.GlInit(0x1234);
        Assert.Equal((nint)0x1234, init.Callback);
        Assert.Equal(0, init.Context);
    }

    [Fact]
    public void TryReadVideoFrame_WhenNodeHeaderOrListIsInvalid_ReturnsNull()
    {
        using var arena = new UnmanagedNodeArena();
        var nonZero = arena.AllocBytes([0]);
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Pointer = 1 }));
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node { Format = MpvNative.MpvFormatNodeMap, Pointer = 0 }));
        foreach (var list in new[]
        {
            new MpvNative.NodeList { Count = -1, Keys = nonZero, Values = nonZero },
            new MpvNative.NodeList { Count = 1, Keys = 0, Values = nonZero },
            new MpvNative.NodeList { Count = 1, Keys = nonZero, Values = 0 }
        })
            Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node { Format = MpvNative.MpvFormatNodeMap, Pointer = arena.AllocStruct(list) }));
    }

    [Theory]
    [InlineData("missing-w"), InlineData("wrong-w-format"), InlineData("missing-h"), InlineData("wrong-h-format")]
    [InlineData("missing-stride"), InlineData("wrong-stride-format"), InlineData("missing-data"), InlineData("wrong-data-format"), InlineData("null-data-pointer")]
    public void TryReadVideoFrame_WhenRequiredFieldIsMissingOrMalformed_ReturnsNull(string scenario)
    {
        using var arena = new UnmanagedNodeArena();
        var byteArrayPtr = arena.AllocStruct(new MpvNative.ByteArray { Data = arena.AllocBytes(new byte[16]), Size = 16 });
        var entries = new List<(string? Key, MpvNative.Node Value)>();
        if (scenario != "missing-w") entries.Add(("w", new() { Format = scenario == "wrong-w-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64, Integer = 2 }));
        if (scenario != "missing-h") entries.Add(("h", new() { Format = scenario == "wrong-h-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64, Integer = 2 }));
        if (scenario != "missing-stride") entries.Add(("stride", new() { Format = scenario == "wrong-stride-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64, Integer = 8 }));
        if (scenario != "missing-data") entries.Add(("data", new() { Format = scenario == "wrong-data-format" ? MpvNative.MpvFormatInt64 : MpvNative.MpvFormatByteArray, Pointer = scenario == "null-data-pointer" ? 0 : byteArrayPtr }));
        Assert.Null(MpvNative.TryReadVideoFrame(arena.CreateNodeMap(entries)));
    }

    [Theory]
    [InlineData(0L, 2L, 8L), InlineData(-1L, 2L, 8L), InlineData((long)(int.MaxValue / 4) + 1L, 1L, 8L)]
    [InlineData(2L, 0L, 8L), InlineData(2L, (long)int.MaxValue + 1L, 8L), InlineData(100_000L, 10_000L, 400_000L)]
    [InlineData(2L, 2L, -8L), InlineData(2L, 2L, 7L), InlineData(2L, 2L, (long)int.MaxValue + 1L)]
    public void TryReadVideoFrame_WhenDimensionsOrStrideAreOutOfRange_ReturnsNull(long width, long height, long stride)
    {
        using var arena = new UnmanagedNodeArena();
        var ba = arena.AllocStruct(new MpvNative.ByteArray { Data = arena.AllocBytes(new byte[16]), Size = 16 });
        Assert.Null(MpvNative.TryReadVideoFrame(FrameMap(arena, width, height, stride, ba)));
    }

    [Fact]
    public void TryReadVideoFrame_WhenPixelBufferIsNullOrTruncated_ReturnsNull()
    {
        using var arena = new UnmanagedNodeArena();
        Assert.Null(MpvNative.TryReadVideoFrame(FrameMap(arena, 2, 2, 12, arena.AllocStruct(new MpvNative.ByteArray { Data = 0, Size = 32 }))));
        Assert.Null(MpvNative.TryReadVideoFrame(FrameMap(arena, 2, 2, 12, arena.AllocStruct(new MpvNative.ByteArray { Data = arena.AllocBytes(new byte[19]), Size = 19 }))));
    }

    [Fact]
    public void TryReadVideoFrame_WhenRowsArePaddedAndMapHasNullKey_CopiesTightlyPackedPixels()
    {
        using var arena = new UnmanagedNodeArena();
        byte[] raw = [1, 2, 3, 4, 5, 6, 7, 8, 0xAA, 0xBB, 0xCC, 0xDD, 9, 10, 11, 12, 13, 14, 15, 16];
        var ba = arena.AllocStruct(new MpvNative.ByteArray { Data = arena.AllocBytes(raw), Size = (nuint)raw.Length });
        var frame = MpvNative.TryReadVideoFrame(FrameMap(arena, 2, 2, 12, ba, includeNullKey: true));

        Assert.NotNull(frame);
        Assert.Equal(2, frame.Width);
        Assert.Equal(2, frame.Height);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }, frame.Pixels);
    }

    private static MpvNative.Node FrameMap(UnmanagedNodeArena arena, long w, long h, long stride, nint byteArrayPtr, bool includeNullKey = false)
    {
        var list = new List<(string?, MpvNative.Node)>();
        if (includeNullKey) list.Add((null, new() { Format = MpvNative.MpvFormatInt64, Integer = 999 }));
        list.Add(("w", new() { Format = MpvNative.MpvFormatInt64, Integer = w }));
        list.Add(("h", new() { Format = MpvNative.MpvFormatInt64, Integer = h }));
        list.Add(("stride", new() { Format = MpvNative.MpvFormatInt64, Integer = stride }));
        list.Add(("data", new() { Format = MpvNative.MpvFormatByteArray, Pointer = byteArrayPtr }));
        return arena.CreateNodeMap(list);
    }

    private sealed class UnmanagedNodeArena : IDisposable
    {
        private readonly List<nint> pointers = [];

        public nint AllocStruct<T>(T value) where T : struct
        {
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<T>());
            pointers.Add(ptr);
            Marshal.StructureToPtr(value, ptr, fDeleteOld: false);
            return ptr;
        }

        public nint AllocBytes(byte[] data)
        {
            var ptr = Marshal.AllocHGlobal(Math.Max(1, data.Length));
            pointers.Add(ptr);
            if (data.Length > 0) Marshal.Copy(data, 0, ptr, data.Length);
            return ptr;
        }

        public MpvNative.Node CreateNodeMap(IReadOnlyList<(string? Key, MpvNative.Node Value)> entries)
        {
            var keysPtr = Marshal.AllocHGlobal(Math.Max(1, IntPtr.Size * entries.Count));
            pointers.Add(keysPtr);
            var nodeSize = Marshal.SizeOf<MpvNative.Node>();
            var valuesPtr = Marshal.AllocHGlobal(Math.Max(1, nodeSize * entries.Count));
            pointers.Add(valuesPtr);
            for (var i = 0; i < entries.Count; i++)
            {
                var (key, value) = entries[i];
                Marshal.WriteIntPtr(keysPtr, i * IntPtr.Size, key is null ? 0 : AllocBytes(Encoding.UTF8.GetBytes(key + '\0')));
                Marshal.StructureToPtr(value, valuesPtr + i * nodeSize, fDeleteOld: false);
            }
            return new MpvNative.Node
            {
                Format = MpvNative.MpvFormatNodeMap,
                Pointer = AllocStruct(new MpvNative.NodeList { Count = entries.Count, Keys = keysPtr, Values = valuesPtr })
            };
        }

        public void Dispose()
        {
            for (var i = pointers.Count - 1; i >= 0; i--) Marshal.FreeHGlobal(pointers[i]);
            pointers.Clear();
        }
    }

    private static async Task<bool> ObserveHttpRequestAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        var connected = false;
        try
        {
            using var client = await listener.AcceptTcpClientAsync(cancellationToken);
            connected = true;
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, leaveOpen: true);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(cancellationToken))) { }
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return connected; }
    }
}
