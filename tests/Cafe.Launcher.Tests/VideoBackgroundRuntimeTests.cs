using System.Runtime.InteropServices;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Controls.VideoBackground;

namespace Cafe.Launcher.Tests;

public sealed class VideoBackgroundRuntimeTests
{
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
        Assert.All(paths, path => Assert.StartsWith("/", path, StringComparison.Ordinal));
        Assert.Empty(VideoBackgroundRuntime.GetLinuxSystemLibraryPaths(Architecture.X86, "libasound.so.2"));
    }

    [Fact]
    public async Task OpenLibraryCandidates_WhenFirstLibraryIsInvalid_LoadsTheNextRuntime()
    {
        var available = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(available is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(available);
        using var directory = TestDirectory.Create();
        var invalid = directory.Sub("invalid-library");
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
        using var directory = TestDirectory.Create();
        Assert.Throws<DllNotFoundException>(() => VideoBackgroundRuntime.OpenLibraryCandidates([directory.Sub("missing")]));
    }

    [Fact]
    public void CaptureVideoFrame_WhenFrameUnavailable_ReusesCommandArgumentsAndReleasesThem()
    {
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        var native = new MpvNative(library);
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
        finally
        {
            native.DestroyPlayer(player);
            native.Dispose();
        }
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
        Assert.Equal(expected,
            VideoBackgroundControl.CanPresentFirstFrame(alreadyPresented, sizeKnown, paused, showStillFrame));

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

        // Test handle ownership with a system library so the test does not bypass
        // MpvNative's dependency preloading for the bundled Linux libmpv.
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
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        var before = MpvNative.ActiveLibraryCount;
        var native = new MpvNative(library);
        using var directory = TestDirectory.Create();
        var invalidMedia = directory.Sub("invalid.mp4");
        await File.WriteAllTextAsync(invalidMedia, "not a movie");
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            foreach (var option in new[] { ("config", "no"), ("vo", "null"), ("audio", "no") })
                MpvNative.Check(native.SetOption(player, option.Item1, option.Item2), option.Item1);
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            foreach (var property in new[]
            {
                ("pause", "yes"), ("volume", "35"), ("keepaspect", "yes"),
                ("panscan", "1")
            }) MpvNative.Check(native.SetProperty(player, property.Item1, property.Item2), property.Item1);
            VideoBackgroundControl.SetBackgroundColor(native, player, Colors.Black);
            Assert.Equal("yes", native.Read(player, "pause"));
            Assert.Equal("unavailable", native.Read(player, "nonexistent-property"));
            Assert.Contains("mpv", native.Read(player, "mpv-version"), StringComparison.OrdinalIgnoreCase);
            // System libraries use their distribution's licensing configuration;
            // only the runtime that we redistribute must match our LGPL build.
            if (library.StartsWith(Path.Combine(AppContext.BaseDirectory, "libmpv") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                Assert.Contains("-Dgpl=false", native.Read(player, "mpv-configuration"), StringComparison.Ordinal);
            native.Load(player, invalidMedia);
            var failed = false;
            await TestWait.UntilAsync(() =>
            {
                var value = Marshal.PtrToStructure<MpvNative.PlayerEvent>(native.WaitEvent(player, 0));
                failed = value.Id == 7 && value.Data != 0 && Marshal.ReadInt32(value.Data) == 4;
                return failed;
            }, TimeSpan.FromSeconds(5), "Invalid media should produce an END_FILE error");
            Assert.True(failed);
            native.Allocate(new MpvNative.Framebuffer(1, 100, 200));
            var utf8 = native.String("背景");
            Assert.Equal("背景", Marshal.PtrToStringUTF8(utf8));
            var parameters = native.Parameters(new MpvNative.Parameter(1, utf8));
            Assert.Equal(0, Marshal.PtrToStructure<MpvNative.Parameter>(parameters + Marshal.SizeOf<MpvNative.Parameter>()).Type);
            Assert.Equal(3, native.AllocationCount);
            Assert.Throws<InvalidOperationException>(() => MpvNative.Check(-1, "expected failure"));
        }
        finally
        {
            native.DestroyPlayer(player);
            native.Dispose();
            native.Dispose();
        }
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
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        using var directory = TestDirectory.Create();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var media = directory.Sub("background.mp4");
        await File.WriteAllTextAsync(media, hls
            ? $"#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXTINF:10,\nhttp://127.0.0.1:{port}/segment.ts\n#EXT-X-ENDLIST\n"
            : $"#EXTM3U\nhttp://127.0.0.1:{port}/video.mp4\n");
        using var cancellation = new CancellationTokenSource();
        var observation = ObserveHttpRequestAsync(listener, cancellation.Token);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            // The production configuration is shared; only GPU/audio output is disabled here.
            VideoBackgroundControl.ConfigurePlayer(native, player, playbackPaused: false);
            MpvNative.Check(native.SetOption(player, "vo", "null"), "vo");
            MpvNative.Check(native.SetOption(player, "audio", "no"), "audio");
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            native.Load(player, media);
            await TestWait.UntilAsync(() =>
            {
                var value = Marshal.PtrToStructure<MpvNative.PlayerEvent>(native.WaitEvent(player, 0));
                return value.Id == 7 && value.Data != 0 && Marshal.ReadInt32(value.Data) == 4;
            }, TimeSpan.FromSeconds(5), "Network references must end in a media error.");
        }
        finally
        {
            native.DestroyPlayer(player);
            await cancellation.CancelAsync();
        }

        Assert.False(await observation, "A local background must not issue native HTTP requests.");
    }

    [Fact]
    public async Task Runtime_WhenGivenHttpAddress_DoesNotOpenNetworkConnection()
    {
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancellation = new CancellationTokenSource();
        var observation = ObserveHttpRequestAsync(listener, cancellation.Token);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            VideoBackgroundControl.ConfigurePlayer(native, player, playbackPaused: false);
            MpvNative.Check(native.SetOption(player, "vo", "null"), "vo");
            MpvNative.Check(native.SetOption(player, "audio", "no"), "audio");
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            var rejectedByPath = false;
            try { native.Load(player, $"http://127.0.0.1:{port}/background.mp4"); }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                // Windows rejects URI syntax as an invalid filesystem path.
                rejectedByPath = true;
            }
            if (!rejectedByPath)
            {
                await TestWait.UntilAsync(() =>
                {
                    var value = Marshal.PtrToStructure<MpvNative.PlayerEvent>(native.WaitEvent(player, 0));
                    return value.Id == 7 && value.Data != 0 && Marshal.ReadInt32(value.Data) == 4;
                }, TimeSpan.FromSeconds(5), "A URI-like path must fail as a local file.");
            }
        }
        finally
        {
            native.DestroyPlayer(player);
            await cancellation.CancelAsync();
        }
        Assert.False(await observation, "The player must not open a top-level HTTP URL.");
    }

    [Fact]
    public async Task BundledRuntime_WithProductionAccessPolicy_DecodesLocalVideo()
    {
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        using var directory = TestDirectory.Create();
        var media = directory.Sub("local.mp4");
        // A self-contained 2x2 YUV frame exercises real demux/decode without an
        // external encoder or downloaded fixture; mpv detects the container by content.
        await File.WriteAllBytesAsync(media,
            [.. Encoding.ASCII.GetBytes("YUV4MPEG2 W2 H2 F1:1 Ip A1:1 C420jpeg\nFRAME\n"), 16, 16, 16, 16, 128, 128]);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
        try
        {
            VideoBackgroundControl.ConfigurePlayer(native, player, playbackPaused: true);
            MpvNative.Check(native.SetOption(player, "vo", "null"), "vo");
            MpvNative.Check(native.SetOption(player, "audio", "no"), "audio");
            MpvNative.Check(native.InitializePlayer(player), "initialize");
            native.Load(player, media);
            await TestWait.UntilAsync(() => native.Read(player, "video-params/w") == "2",
                TimeSpan.FromSeconds(5), "Local media must still decode with network references disabled.");
        }
        finally
        {
            native.DestroyPlayer(player);
        }
    }

    [Fact]
    public async Task Runtime_WithThumbnailOptions_CapturesTheFirstFrame()
    {
        var library = VideoBackgroundRuntime.FindLibraryPath();
        Assert.SkipUnless(library is not null, "Requires an available libmpv runtime.");
        Assert.NotNull(library);
        using var directory = TestDirectory.Create();
        var media = directory.Sub("frame.mp4");
        await File.WriteAllBytesAsync(media,
            [.. Encoding.ASCII.GetBytes("YUV4MPEG2 W2 H2 F1:1 Ip A1:1 C420jpeg\nFRAME\n"), 16, 16, 16, 16, 128, 128]);
        using var native = new MpvNative(library);
        var player = native.NewPlayer();
        Assert.NotEqual(0, player);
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
            native.Load(player, media);
            MpvNative.VideoFrame? frame = null;
            await TestWait.UntilAsync(() =>
            {
                _ = native.WaitEvent(player, 0);
                frame = native.CaptureVideoFrame(player);
                return frame is not null;
            }, TimeSpan.FromSeconds(5), "The thumbnail player must return a decoded frame.");
            Assert.NotNull(frame);
            Assert.InRange(frame.Width, 1, 256);
            Assert.InRange(frame.Height, 1, 176);
            Assert.Equal(frame.Width * frame.Height * 4, frame.Pixels.Length);
        }
        finally { native.DestroyPlayer(player); }
    }

    [Fact]
    public void SafeNativeLibraryHandle_WhenHandleIsInvalid_DoesNotIncrementActiveLibraryCount()
    {
        var before = MpvNative.ActiveLibraryCount;
        using var invalid = new MpvNative.SafeNativeLibraryHandle(0, trackActiveCount: true);
        Assert.True(invalid.IsInvalid);
        Assert.Equal(before, MpvNative.ActiveLibraryCount);
    }

    [Fact]
    public void GlInit_SetsCallbackAndZeroesContext()
    {
        var init = new MpvNative.GlInit(0x1234);
        Assert.Equal((nint)0x1234, init.Callback);
        Assert.Equal(0, init.Context);
    }

    [Fact]
    public void TryReadVideoFrame_WhenNodeHeaderOrListIsInvalid_ReturnsNull()
    {
        using var arena = new UnmanagedNodeArena();

        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node
        {
            Format = MpvNative.MpvFormatInt64,
            Pointer = 1
        }));
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node
        {
            Format = MpvNative.MpvFormatNodeMap,
            Pointer = 0
        }));

        var nonZero = arena.AllocBytes([0]);
        var negativeCountList = arena.AllocStruct(new MpvNative.NodeList
        {
            Count = -1,
            Keys = nonZero,
            Values = nonZero
        });
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node
        {
            Format = MpvNative.MpvFormatNodeMap,
            Pointer = negativeCountList
        }));

        var nullKeysList = arena.AllocStruct(new MpvNative.NodeList
        {
            Count = 1,
            Keys = 0,
            Values = nonZero
        });
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node
        {
            Format = MpvNative.MpvFormatNodeMap,
            Pointer = nullKeysList
        }));

        var nullValuesList = arena.AllocStruct(new MpvNative.NodeList
        {
            Count = 1,
            Keys = nonZero,
            Values = 0
        });
        Assert.Null(MpvNative.TryReadVideoFrame(new MpvNative.Node
        {
            Format = MpvNative.MpvFormatNodeMap,
            Pointer = nullValuesList
        }));
    }

    [Theory]
    [InlineData("missing-w")]
    [InlineData("wrong-w-format")]
    [InlineData("missing-h")]
    [InlineData("wrong-h-format")]
    [InlineData("missing-stride")]
    [InlineData("wrong-stride-format")]
    [InlineData("missing-data")]
    [InlineData("wrong-data-format")]
    [InlineData("null-data-pointer")]
    public void TryReadVideoFrame_WhenRequiredFieldIsMissingOrMalformed_ReturnsNull(string scenario)
    {
        using var arena = new UnmanagedNodeArena();
        var pixelPtr = arena.AllocBytes(new byte[16]);
        var byteArrayPtr = arena.AllocStruct(new MpvNative.ByteArray
        {
            Data = pixelPtr,
            Size = 16
        });

        var entries = new List<(string? Key, MpvNative.Node Value)>();
        if (scenario != "missing-w")
        {
            entries.Add(("w", new MpvNative.Node
            {
                Format = scenario == "wrong-w-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64,
                Integer = 2
            }));
        }

        if (scenario != "missing-h")
        {
            entries.Add(("h", new MpvNative.Node
            {
                Format = scenario == "wrong-h-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64,
                Integer = 2
            }));
        }

        if (scenario != "missing-stride")
        {
            entries.Add(("stride", new MpvNative.Node
            {
                Format = scenario == "wrong-stride-format" ? MpvNative.MpvFormatNodeMap : MpvNative.MpvFormatInt64,
                Integer = 8
            }));
        }

        if (scenario != "missing-data")
        {
            entries.Add(("data", new MpvNative.Node
            {
                Format = scenario == "wrong-data-format" ? MpvNative.MpvFormatInt64 : MpvNative.MpvFormatByteArray,
                Pointer = scenario == "null-data-pointer" ? 0 : byteArrayPtr
            }));
        }

        var mapNode = arena.CreateNodeMap(entries);
        Assert.Null(MpvNative.TryReadVideoFrame(mapNode));
    }

    [Theory]
    [InlineData(0L, 2L, 8L)]
    [InlineData(-1L, 2L, 8L)]
    [InlineData((long)(int.MaxValue / 4) + 1L, 1L, 8L)]
    [InlineData(2L, 0L, 8L)]
    [InlineData(2L, (long)int.MaxValue + 1L, 8L)]
    [InlineData(100_000L, 10_000L, 400_000L)]
    [InlineData(2L, 2L, -8L)]
    [InlineData(2L, 2L, 7L)]
    [InlineData(2L, 2L, (long)int.MaxValue + 1L)]
    public void TryReadVideoFrame_WhenDimensionsOrStrideAreOutOfRange_ReturnsNull(
        long width,
        long height,
        long stride)
    {
        using var arena = new UnmanagedNodeArena();
        var pixelPtr = arena.AllocBytes(new byte[16]);
        var byteArrayPtr = arena.AllocStruct(new MpvNative.ByteArray
        {
            Data = pixelPtr,
            Size = 16
        });
        var mapNode = arena.CreateNodeMap(
        [
            ("w", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = width }),
            ("h", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = height }),
            ("stride", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = stride }),
            ("data", new MpvNative.Node { Format = MpvNative.MpvFormatByteArray, Pointer = byteArrayPtr })
        ]);

        Assert.Null(MpvNative.TryReadVideoFrame(mapNode));
    }

    [Fact]
    public void TryReadVideoFrame_WhenPixelBufferIsNullOrTruncated_ReturnsNull()
    {
        using var arena = new UnmanagedNodeArena();

        var nullDataArray = arena.AllocStruct(new MpvNative.ByteArray { Data = 0, Size = 32 });
        var nullDataMap = arena.CreateNodeMap(
        [
            ("w", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("h", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("stride", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 12 }),
            ("data", new MpvNative.Node { Format = MpvNative.MpvFormatByteArray, Pointer = nullDataArray })
        ]);
        Assert.Null(MpvNative.TryReadVideoFrame(nullDataMap));

        // 2x2 with stride=12 requires (2 - 1) * 12 + 8 = 20 bytes; 19 bytes must be rejected.
        var shortBuffer = arena.AllocBytes(new byte[19]);
        var shortArray = arena.AllocStruct(new MpvNative.ByteArray { Data = shortBuffer, Size = 19 });
        var shortMap = arena.CreateNodeMap(
        [
            ("w", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("h", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("stride", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 12 }),
            ("data", new MpvNative.Node { Format = MpvNative.MpvFormatByteArray, Pointer = shortArray })
        ]);
        Assert.Null(MpvNative.TryReadVideoFrame(shortMap));
    }

    [Fact]
    public void TryReadVideoFrame_WhenRowsArePaddedAndMapHasNullKey_CopiesTightlyPackedPixels()
    {
        using var arena = new UnmanagedNodeArena();
        // 2x2 BGRX (rowBytes = 8) with stride = 12 -> 4 padding bytes between row 0 and row 1;
        // exact required size is 12 + 8 = 20 bytes.
        byte[] raw =
        [
            1, 2, 3, 4, 5, 6, 7, 8,
            0xAA, 0xBB, 0xCC, 0xDD,
            9, 10, 11, 12, 13, 14, 15, 16
        ];
        var pixelPtr = arena.AllocBytes(raw);
        var byteArrayPtr = arena.AllocStruct(new MpvNative.ByteArray
        {
            Data = pixelPtr,
            Size = (nuint)raw.Length
        });
        var mapNode = arena.CreateNodeMap(
        [
            (null, new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 999 }),
            ("w", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("h", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 2 }),
            ("stride", new MpvNative.Node { Format = MpvNative.MpvFormatInt64, Integer = 12 }),
            ("data", new MpvNative.Node { Format = MpvNative.MpvFormatByteArray, Pointer = byteArrayPtr })
        ]);

        var frame = MpvNative.TryReadVideoFrame(mapNode);

        Assert.NotNull(frame);
        Assert.Equal(2, frame.Width);
        Assert.Equal(2, frame.Height);
        Assert.Equal(
            new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 },
            frame.Pixels);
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
            if (data.Length > 0)
            {
                Marshal.Copy(data, 0, ptr, data.Length);
            }

            return ptr;
        }

        public nint AllocUtf8(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text + '\0');
            return AllocBytes(bytes);
        }

        public MpvNative.Node CreateNodeMap(IReadOnlyList<(string? Key, MpvNative.Node Value)> entries)
        {
            var keysPtr = Marshal.AllocHGlobal(Math.Max(1, IntPtr.Size * entries.Count));
            pointers.Add(keysPtr);
            var nodeSize = Marshal.SizeOf<MpvNative.Node>();
            var valuesPtr = Marshal.AllocHGlobal(Math.Max(1, nodeSize * entries.Count));
            pointers.Add(valuesPtr);

            for (var index = 0; index < entries.Count; index++)
            {
                var (key, value) = entries[index];
                Marshal.WriteIntPtr(keysPtr, index * IntPtr.Size, key is null ? 0 : AllocUtf8(key));
                Marshal.StructureToPtr(value, valuesPtr + index * nodeSize, fDeleteOld: false);
            }

            var listPtr = AllocStruct(new MpvNative.NodeList
            {
                Count = entries.Count,
                Keys = keysPtr,
                Values = valuesPtr
            });
            return new MpvNative.Node
            {
                Format = MpvNative.MpvFormatNodeMap,
                Pointer = listPtr
            };
        }

        public void Dispose()
        {
            for (var index = pointers.Count - 1; index >= 0; index--)
            {
                Marshal.FreeHGlobal(pointers[index]);
            }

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
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return connected;
        }
    }
}
