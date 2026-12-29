using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class BackgroundViewModelTests : IDisposable
{
    private static readonly byte[] PngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=");

    private readonly TestDirectory rootDir = TestDirectory.Create();
    private readonly string tempDir;

    public BackgroundViewModelTests()
    {
        tempDir = Path.Combine(rootDir, LauncherDataRoot.ImageCacheFolderName);
        Directory.CreateDirectory(tempDir);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VideoThumbnail_WhenFileOrFolderSelectsVideo_UsesFirstFrameWithoutChangingWallpaper(bool fromFolder)
    {
        var path = await WriteTempFileAsync("thumbnail.mp4");
        var thumbnail = new TestImage();
        var paletteRefreshes = 0;
        string? requestedPath = null;
        using var h = CreateHarness(
            onPaletteRefresh: _ => paletteRefreshes++,
            videoThumbnailLoader: (selectedPath, _) => { requestedPath = selectedPath; return Task.FromResult<IImage?>(thumbnail); });

        await h.UpdateAsync(CustomSettings(fromFolder ? tempDir : path, ThemeColorModes.Wallpaper));
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(path, requestedPath);
        Assert.Same(thumbnail, h.Vm.BackgroundPreviewImage);
        Assert.NotSame(thumbnail, h.Vm.BackgroundImageSource);
        Assert.Equal(1, paletteRefreshes);

        await h.UpdateAsync(new LauncherSettings());
        Assert.Same(h.Vm.BackgroundImageSource, h.Vm.BackgroundPreviewImage);
    }

    [Fact]
    public async Task VideoThumbnail_WhenSourceReusedAtNewWindowSize_DoesNotRecaptureFirstFrame()
    {
        var path = await WriteTempFileAsync("cached-thumbnail.mp4");
        var thumbnail = new TestImage();
        var (requests, paletteRefreshes) = (0, 0);
        var metrics = new SteppedWindowMetrics();
        using var h = CreateHarness(
            onPaletteRefresh: _ => paletteRefreshes++,
            metrics: metrics,
            videoThumbnailLoader: (_, _) => { requests++; return Task.FromResult<IImage?>(thumbnail); });
        var settings = CustomSettings(path, ThemeColorModes.Wallpaper);

        await h.UpdateAsync(settings);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));
        settings.BackgroundVideoVolume = 35;
        h.Vm.ApplyBackgroundPresentation(settings);
        metrics.ReportRealWindowSize();
        await h.UpdateAsync(settings);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, requests);
        Assert.Equal(1, paletteRefreshes);
        Assert.Same(thumbnail, h.Vm.BackgroundPreviewImage);
        Assert.Equal(35, h.Vm.BackgroundVideoVolume);

        settings.BackgroundVideoMuted = true;
        settings.BackgroundFit = BackgroundFits.Uniform;
        await h.UpdateAsync(settings);
        Assert.Equal(1, requests);
        Assert.Equal(1, paletteRefreshes);

        await File.WriteAllBytesAsync(path, [1]);
        await h.UpdateAsync(settings);
        Assert.Equal(2, requests);
        Assert.Equal(2, paletteRefreshes);
    }

    [Fact]
    public async Task VideoThumbnail_WhenReturningFromStaticBackground_ReusesCapturedFrame()
    {
        var path = await WriteTempFileAsync("retained-thumbnail.mp4");
        var requests = 0;
        using var h = CreateHarness(
            videoThumbnailLoader: (_, _) => { requests++; return Task.FromResult<IImage?>(new TestImage()); });
        var video = CustomSettings(path);

        await h.UpdateAsync(video);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));
        await h.UpdateAsync(new LauncherSettings());
        await h.UpdateAsync(video);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, requests);
        Assert.NotNull(h.Vm.BackgroundPreviewImage);
    }

    [Fact]
    public async Task VideoThumbnail_WhenOlderCaptureFinishesLast_DisposesItAndKeepsNewPreview()
    {
        var first = await WriteTempFileAsync("old.mp4");
        var second = await WriteTempFileAsync("new.mp4");
        var oldResult = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (oldThumbnail, newThumbnail) = (new TestImage(), new TestImage());
        using var h = CreateHarness(
            videoThumbnailLoader: (path, _) => path == first ? oldResult.Task : Task.FromResult<IImage?>(newThumbnail));
        var settings = CustomSettings(first);

        await h.UpdateAsync(settings);
        var oldCapture = h.Vm.PendingVideoThumbnail;
        settings.CustomBackgroundPath = second;
        await h.UpdateAsync(settings);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));
        oldResult.SetResult(oldThumbnail);
        await oldCapture.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(oldThumbnail.IsDisposed);
        Assert.Same(newThumbnail, h.Vm.BackgroundPreviewImage);
        Assert.Equal(second, h.Vm.CurrentBackgroundFilePath);
    }

    [Fact]
    public async Task VideoThumbnail_WhenSelectionChanges_CancelsPendingCapture()
    {
        var path = await WriteTempFileAsync("cancel-capture.mp4");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var h = CreateHarness(videoThumbnailLoader: async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return null;
        });

        await h.UpdateAsync(CustomSettings(path));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var capture = h.Vm.PendingVideoThumbnail;

        await h.UpdateAsync(new LauncherSettings());
        await capture.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(h.Vm.BackgroundImageSource, h.Vm.BackgroundPreviewImage);
        Assert.False(h.Vm.IsVideoBackgroundSelected);
    }

    [Fact]
    public async Task VideoThumbnail_WhenDisposedDuringCapture_ReleasesLateImage()
    {
        var path = await WriteTempFileAsync("closing.mp4");
        var completion = new TaskCompletionSource<IImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thumbnail = new TestImage();
        using var h = CreateHarness(videoThumbnailLoader: (_, _) => completion.Task);

        await h.UpdateAsync(CustomSettings(path));
        var capture = h.Vm.PendingVideoThumbnail;
        h.Vm.Dispose();
        completion.SetResult(thumbnail);
        await capture.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(thumbnail.IsDisposed);
        Assert.Null(h.Vm.BackgroundPreviewImage);
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(0, 0)]
    [InlineData(35, 35)]
    [InlineData(110, 100)]
    public void ApplyBackgroundPresentation_WhenMuted_RetainsVolumeAndRestoresItOnUnmute(int volume, int expected)
    {
        using var h = CreateHarness();
        var settings = new LauncherSettings { BackgroundVideoVolume = volume, BackgroundVideoMuted = true };
        h.Vm.ApplyBackgroundPresentation(settings);
        Assert.Equal(0, h.Vm.BackgroundVideoVolume);
        Assert.Equal(volume, settings.BackgroundVideoVolume);
        settings.BackgroundVideoMuted = false;
        h.Vm.ApplyBackgroundPresentation(settings);
        Assert.Equal(expected, h.Vm.BackgroundVideoVolume);
    }

    [Fact]
    public void Constructor_WithWindowMetrics_SubscribesUntilDisposed()
    {
        using var cache = CreateCache(_ => PngBytes);
        var metrics = new SubscriptionWindowMetrics();
        using var viewModel = new BackgroundViewModel(cache, new LocalDiagnostics(), _ => { }, metrics);
        Assert.Equal(1, metrics.Subscriptions);
        viewModel.Dispose();
        Assert.Equal(0, metrics.Subscriptions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VideoBackground_WhenSelected_UsesStaticFallbackAndClearsOnImageSelection(bool fromFolder)
    {
        var path = await WriteTempFileAsync("background.MP4");
        using var h = CreateHarness(
            fileLoader: (_, _) => throw new InvalidOperationException("Video must not enter the bitmap decoder."));
        var settings = CustomSettings(fromFolder ? tempDir : path, volume: 35);

        await h.UpdateAsync(settings);

        Assert.Equal(path, h.Vm.BackgroundVideoPath);
        Assert.Equal(35, h.Vm.BackgroundVideoVolume);
        Assert.Equal(path, h.Vm.CurrentBackgroundFilePath);
        Assert.True(h.Vm.IsVideoBackgroundSelected);
        Assert.IsType<TestImage>(h.Vm.BackgroundImageSource);
        h.Vm.ReportVideoFailure("superseded.mp4", new InvalidOperationException());
        Assert.Equal(path, h.Vm.BackgroundVideoPath);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
        h.Vm.ReportVideoFailure(path, new InvalidOperationException());
        Assert.Null(h.Vm.BackgroundVideoPath);
        Assert.True(h.Vm.HasBackgroundLoadFailure);
        await h.UpdateAsync(settings);
        Assert.Null(h.Vm.BackgroundVideoPath);

        settings.BackgroundSource = BackgroundSources.Bundled;
        await h.UpdateAsync(settings);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
        settings.BackgroundSource = BackgroundSources.Custom;
        await h.UpdateAsync(settings);
        Assert.Equal(path, h.Vm.BackgroundVideoPath);
        settings.BackgroundSource = BackgroundSources.Bundled;
        await h.UpdateAsync(settings);
        Assert.Null(h.Vm.BackgroundVideoPath);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenCustomFileMissing_ExposesFallbackUntilSourceRecovers()
    {
        using var h = CreateHarness();
        var settings = CustomSettings(Path.Combine(tempDir, "missing.png"));
        await h.UpdateAsync(settings);
        Assert.True(h.Vm.HasBackgroundLoadFailure);
        Assert.NotNull(h.Vm.BackgroundImageSource);

        settings.BackgroundSource = BackgroundSources.Bundled;
        await h.UpdateAsync(settings);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
        settings.BackgroundSource = BackgroundSources.Custom;
        settings.CustomBackgroundPath = string.Empty;
        await h.UpdateAsync(settings);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
    }

    [Theory]
    [InlineData(false, "MP4")]
    [InlineData(true, "MP4")]
    [InlineData(false, "mkv")]
    [InlineData(true, "mkv")]
    [InlineData(false, "webm")]
    [InlineData(true, "webm")]
    public async Task UpdateBackgroundImageAsync_WhenFileOrFolderSelectsVideo_UsesVideoPipeline(bool fromFolder, string extension)
    {
        var folder = Path.Combine(tempDir, "videos");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"background.{extension}");
        await File.WriteAllBytesAsync(path, []);
        var imageLoads = 0;
        using var h = CreateHarness(fileLoader: (_, _) => { imageLoads++; return new TestImage(); });
        var settings = CustomSettings(fromFolder ? folder : path, volume: 35);

        await h.UpdateAsync(settings);

        Assert.Equal(path, h.Vm.BackgroundVideoPath);
        Assert.Equal(35, h.Vm.BackgroundVideoVolume);
        Assert.Equal(0, imageLoads);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
        Assert.Equal(fromFolder ? folder : path, settings.CustomBackgroundPath);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenRemoteImageIsValid_LoadsAndCachesImage()
    {
        var hash = await ComputeHashAsync(PngBytes);
        var themeRefreshCount = 0;
        using var h = CreateHarness(onPaletteRefresh: _ => themeRefreshCount++);

        await h.UpdateAsync(
            new LauncherSettings { BackgroundSource = BackgroundSources.Remote, ThemeColorMode = ThemeColorModes.Wallpaper },
            CreateRemoteSnapshot(hash));

        Assert.IsType<TestImage>(h.Vm.BackgroundImageSource);
        Assert.Equal(1, themeRefreshCount);
        Assert.True(File.Exists(Path.Combine(tempDir, $"{hash}.cache")));
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenRemoteImageFails_FallsBackToBundledImage()
    {
        using var h = CreateHarness(responder: _ => new HttpRequestException("bad gateway", null, HttpStatusCode.BadGateway));
        var initialImage = h.Vm.BackgroundImageSource;

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot("1"));

        Assert.Same(initialImage, h.Vm.BackgroundImageSource);
        Assert.IsType<TestImage>(h.Vm.BackgroundImageSource);
        Assert.True(h.Vm.HasBackgroundLoadFailure);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenTogglingVideoAndBundled_ReusesSingleBundledDecode()
    {
        var video = await WriteTempFileAsync("toggle.mp4");
        var bundled = new TestImage();
        var bundledDecodes = 0;
        using var h = CreateHarness(
            bundledLoader: () => { bundledDecodes++; return bundled; },
            videoThumbnailLoader: (_, _) => Task.FromResult<IImage?>(null));
        var videoSettings = CustomSettings(video);

        await h.UpdateAsync(videoSettings);
        Assert.Same(bundled, h.Vm.BackgroundImageSource);

        await h.UpdateAsync(new LauncherSettings());
        Assert.Same(bundled, h.Vm.BackgroundImageSource);
        Assert.False(bundled.IsDisposed);

        await h.UpdateAsync(videoSettings);
        Assert.Same(bundled, h.Vm.BackgroundImageSource);
        Assert.False(bundled.IsDisposed);
        Assert.Equal(1, bundledDecodes);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenBundledImageFadesOut_KeepsCachedInstanceAlive()
    {
        var path = await WriteTempFileAsync("fade-from-bundled.png", PngBytes);
        var bundled = new TestImage();
        using var h = CreateHarness(bundledLoader: () => bundled);
        var fadingOut = new List<TestImage>();
        h.Vm.PreviousWallpaperFadingOut += (image, _) => fadingOut.Add((TestImage)image);

        await h.UpdateAsync(CustomSettings(path));

        var fading = Assert.Single(fadingOut);
        Assert.Same(bundled, fading);
        h.Vm.OnWallpaperOverlayReleased(fading);
        Assert.False(bundled.IsDisposed);

        await h.UpdateAsync(new LauncherSettings());
        Assert.Same(bundled, h.Vm.BackgroundImageSource);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenCustomFileIsInvalid_UsesFallback()
    {
        var path = Path.Combine(tempDir, "invalid.png");
        await File.WriteAllTextAsync(path, "not-an-image");
        using var h = CreateHarness(useRealDecoders: true);

        await h.UpdateAsync(CustomSettings(path));

        Assert.True(h.Vm.HasBackgroundLoadFailure);
        Assert.Equal(path, h.Vm.CurrentBackgroundFilePath);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenCustomPathDoesNotExist_UsesFallback()
    {
        using var h = CreateHarness(useRealDecoders: true);

        await h.UpdateAsync(CustomSettings(Path.Combine(tempDir, "missing.png")));

        Assert.True(h.Vm.HasBackgroundLoadFailure);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenFolderHasNoSupportedFiles_UsesFallback()
    {
        var folder = Path.Combine(tempDir, "empty");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "readme.txt"), "text");
        using var h = CreateHarness(useRealDecoders: true);

        await h.UpdateAsync(CustomSettings(folder));

        Assert.True(h.Vm.HasBackgroundLoadFailure);
        Assert.Null(h.Vm.CurrentBackgroundFilePath);
        Assert.False(h.Vm.IsVideoBackgroundSelected);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenSourceUnchanged_SkipsReloadWithoutFade()
    {
        var hash = await ComputeHashAsync(PngBytes);
        using var h = CreateHarness();

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot(hash));
        var firstSwap = (TestImage)h.Vm.BackgroundImageSource!;
        var fadingOut = new List<TestImage>();
        h.Vm.PreviousWallpaperFadingOut += (image, _) => fadingOut.Add((TestImage)image);

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot(hash));

        Assert.Same(firstSwap, h.Vm.BackgroundImageSource);
        Assert.Empty(fadingOut);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenBundledSource_FirstRefreshReusesTheConstructorsBitmap()
    {
        var bundledDecodeCount = 0;
        var metrics = new SteppedWindowMetrics();
        using var h = CreateHarness(
            bundledLoader: () => { bundledDecodeCount++; return new TestImage(); },
            metrics: metrics);
        var delivered = h.Vm.BackgroundImageSource;

        metrics.ReportRealWindowSize();
        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Bundled });

        Assert.Equal(1, bundledDecodeCount);
        Assert.Same(delivered, h.Vm.BackgroundImageSource);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenBundledSourceButConstructorLoadFailed_RetriesTheDecode()
    {
        var bundledDecodeCount = 0;
        using var h = CreateHarness(bundledLoader: () => ++bundledDecodeCount == 1 ? null : new TestImage());

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Bundled });

        Assert.Equal(2, bundledDecodeCount);
        Assert.IsType<TestImage>(h.Vm.BackgroundImageSource);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenRemoteSource_StillReplacesTheConstructorBitmap()
    {
        var hash = await ComputeHashAsync(PngBytes);
        var bundledDecodeCount = 0;
        using var h = CreateHarness(bundledLoader: () => { bundledDecodeCount++; return new TestImage(); });
        var placeholder = h.Vm.BackgroundImageSource;

        await h.UpdateAsync(
            new LauncherSettings { BackgroundSource = BackgroundSources.Remote, ThemeColorMode = ThemeColorModes.Wallpaper },
            CreateRemoteSnapshot(hash));

        Assert.NotSame(placeholder, h.Vm.BackgroundImageSource);
        Assert.Equal(1, bundledDecodeCount);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenSourceChangedToBundled_FadesPreviousWallpaper()
    {
        var hash = await ComputeHashAsync(PngBytes);
        using var h = CreateHarness();

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot(hash));
        var firstSwap = (TestImage)h.Vm.BackgroundImageSource!;
        var fadingOut = new List<TestImage>();
        h.Vm.PreviousWallpaperFadingOut += (image, _) => fadingOut.Add((TestImage)image);

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Bundled }, CreateRemoteSnapshot(hash));

        Assert.NotSame(firstSwap, h.Vm.BackgroundImageSource);
        Assert.Equal([firstSwap], fadingOut);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhileOverlayStillHoldsPreviousImage_DefersDisposalUntilOverlayReleases()
    {
        var path = await WriteTempFileAsync("fading.png", PngBytes);
        using var h = CreateHarness();
        var settings = CustomSettings(path);

        await h.UpdateAsync(settings);
        var fadingOut = new List<TestImage>();
        h.Vm.PreviousWallpaperFadingOut += (image, _) => fadingOut.Add((TestImage)image);

        await File.WriteAllBytesAsync(path, [1]);
        await h.UpdateAsync(settings);
        var fading = Assert.Single(fadingOut);

        await TestWait.HoldsForAsync(
            MotionTokens.NormalDuration,
            () => !fading.IsDisposed,
            "ViewModel 在覆盖层仍持有旧图时释放了位图；渲染帧会读到已释放位图。");

        h.Vm.OnWallpaperOverlayReleased(fading);
        Assert.True(fading.IsDisposed);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenMotionReduced_SkipsCrossFadeOverlay()
    {
        var bundled = new TestImage();
        using var h = CreateHarness(bundledLoader: () => bundled);
        var fadingOut = new List<IImage>();
        h.Vm.PreviousWallpaperFadingOut += (image, _) => fadingOut.Add(image);
        h.Vm.ApplyMotionPreference(reduceMotion: true);

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot("1"));

        Assert.Empty(fadingOut);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenRemoteDownloadIsCanceled_PropagatesCancellation()
    {
        using var h = CreateHarness(responder: _ => new OperationCanceledException("canceled"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, CreateRemoteSnapshot("1"), cts.Token));
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenRemoteFieldsAreMissing_UsesBundledImage()
    {
        var bundled = new TestImage();
        using var h = CreateHarness(bundledLoader: () => bundled);

        await h.UpdateAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Remote }, new LauncherStatusSnapshot());

        Assert.Same(bundled, h.Vm.BackgroundImageSource);
    }

    [Theory]
    [InlineData(false, "png")]
    [InlineData(true, "png")]
    [InlineData(false, "JPG")]
    [InlineData(true, "JPG")]
    [InlineData(false, "jpeg")]
    [InlineData(true, "jpeg")]
    [InlineData(false, "bmp")]
    [InlineData(true, "bmp")]
    [InlineData(false, "webp")]
    [InlineData(true, "webp")]
    public async Task UpdateBackgroundImageAsync_WhenFileOrFolderSelectsImage_UsesImagePipeline(bool fromFolder, string extension)
    {
        var path = await WriteTempFileAsync($"custom.{extension}", PngBytes);
        var custom = new TestImage();
        using var h = CreateHarness(fileLoader: (_, _) => custom);

        await h.UpdateAsync(CustomSettings(fromFolder ? tempDir : path));

        Assert.Same(custom, h.Vm.BackgroundImageSource);
        Assert.Equal(path, h.Vm.CurrentBackgroundFilePath);
        Assert.False(h.Vm.IsVideoBackgroundSelected);
        Assert.Null(h.Vm.BackgroundVideoPath);
    }

    [Theory]
    [InlineData("png")]
    [InlineData("mp4")]
    public async Task UpdateBackgroundImageAsync_WhenFolderAndManualSelectionResolveSameFile_ReusesMedia(string extension)
    {
        var path = await WriteTempFileAsync($"same-media.{extension}");
        using var h = CreateHarness();
        var settings = CustomSettings(tempDir);
        await h.UpdateAsync(settings);
        var first = h.Vm.BackgroundImageSource;

        settings.CustomBackgroundPath = path;
        await h.UpdateAsync(settings);

        Assert.Same(first, h.Vm.BackgroundImageSource);
        Assert.Equal(path, h.Vm.CurrentBackgroundFilePath);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateBackgroundImageAsync_WhenFileOrFolderDecodeIsCancelled_ReleasesImageAndPreservesCurrentFile(bool fromFolder)
    {
        var path = await WriteTempFileAsync("cancelled.png");
        using var cancellation = new CancellationTokenSource();
        var decoded = new TestImage();
        using var h = CreateHarness(fileLoader: (_, _) => { cancellation.Cancel(); return decoded; });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.UpdateAsync(CustomSettings(fromFolder ? tempDir : path), cancellationToken: cancellation.Token));

        Assert.True(decoded.IsDisposed);
        Assert.Null(h.Vm.CurrentBackgroundFilePath);
        Assert.False(h.Vm.IsVideoBackgroundSelected);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenReturningFromFallback_ReloadsPreviousFile()
    {
        var path = await WriteTempFileAsync("previous.png");
        var imageLoads = 0;
        using var h = CreateHarness(fileLoader: (_, _) => { imageLoads++; return new TestImage(); });
        var settings = CustomSettings(path);
        await h.UpdateAsync(settings);
        settings.CustomBackgroundPath = Path.Combine(tempDir, "missing.png");
        await h.UpdateAsync(settings);
        Assert.True(h.Vm.HasBackgroundLoadFailure);

        settings.CustomBackgroundPath = path;
        await h.UpdateAsync(settings);

        Assert.Equal(2, imageLoads);
        Assert.Equal(path, h.Vm.CurrentBackgroundFilePath);
        Assert.False(h.Vm.HasBackgroundLoadFailure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateBackgroundImageAsync_WhenCustomFileChangesAtSamePath_DoesNotSkipReload(bool fromFolder)
    {
        var path = await WriteTempFileAsync("custom-reswap.png", PngBytes);
        using var h = CreateHarness();
        var settings = CustomSettings(fromFolder ? tempDir : path);

        await h.UpdateAsync(settings);
        var firstSwap = (TestImage)h.Vm.BackgroundImageSource!;

        await File.WriteAllBytesAsync(path, [..PngBytes, 0x0A]);
        await h.UpdateAsync(settings);

        Assert.NotSame(firstSwap, h.Vm.BackgroundImageSource);
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenCustomFileUnchanged_SkipsReload()
    {
        var path = await WriteTempFileAsync("custom-skip.png", PngBytes);
        using var h = CreateHarness();

        await h.UpdateAsync(CustomSettings(path));
        var firstSwap = (TestImage)h.Vm.BackgroundImageSource!;
        await h.UpdateAsync(CustomSettings(path));

        Assert.Same(firstSwap, h.Vm.BackgroundImageSource);
    }

    [Fact]
    public void ApplyBackgroundPresentation_WhenUniform_UsesConfiguredFillColor()
    {
        using var h = CreateHarness(useRealDecoders: true);
        h.Vm.ApplyBackgroundPresentation(new LauncherSettings
        {
            BackgroundFit = BackgroundFits.Uniform,
            BackgroundFillColor = "#FF123456"
        });

        Assert.Equal(Stretch.Uniform, h.Vm.BackgroundStretch);
        Assert.Equal(Color.Parse("#FF123456"), Assert.IsType<SolidColorBrush>(h.Vm.BackgroundFillBrush).Color);
    }

    [Fact]
    public void Dispose_WhenCalledTwice_DoesNotThrow()
    {
        using var h = CreateHarness();
        h.Vm.Dispose();
        h.Vm.Dispose();
    }

    [Fact]
    public async Task UpdateBackgroundImageAsync_WhenCustomLoadIsCanceled_PropagatesCancellation()
    {
        using var h = CreateHarness(useRealDecoders: true);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.UpdateAsync(CustomSettings(tempDir), cancellationToken: cts.Token));
    }

    [Theory]
    [InlineData("image.png", true)]
    [InlineData("image.JPG", true)]
    [InlineData("image.jpeg", true)]
    [InlineData("image.bmp", true)]
    [InlineData("image.webp", true)]
    [InlineData("image.gif", false)]
    public void IsSupportedBackgroundImage_RecognizesExactExtensions(string path, bool expected) =>
        Assert.Equal(expected, BackgroundViewModel.IsSupportedBackgroundImage(path));

    [Theory]
    [InlineData(BackgroundFits.Fill, Stretch.Fill)]
    [InlineData(BackgroundFits.Uniform, Stretch.Uniform)]
    [InlineData(BackgroundFits.UniformToFill, Stretch.UniformToFill)]
    [InlineData("invalid", Stretch.UniformToFill)]
    public void ToStretch_MapsFitCodes(string fit, Stretch expected) =>
        Assert.Equal(expected, BackgroundViewModel.ToStretch(fit));

    [Fact]
    public async Task RefreshBundledBackgroundAsync_WhenOlderDecodeFinishesLast_KeepsNewerAssetAndDisposesStaleBitmap()
    {
        var isEggActive = false;
        var staleDecodeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStaleDecode = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (staleImage, latestImage) = (new TestImage(), new TestImage());
        var loadCall = 0;

        using var h = CreateHarness(
            bundledLoader: () =>
            {
                var call = Interlocked.Increment(ref loadCall);
                if (call == 1)
                {
                    return new TestImage();
                }

                if (call == 2)
                {
                    staleDecodeStarted.TrySetResult();
                    releaseStaleDecode.Task.GetAwaiter().GetResult();
                    return staleImage;
                }

                return latestImage;
            },
            isDecemberEighthEasterEggActive: () => isEggActive);

        isEggActive = true;
        var firstRefresh = h.Vm.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        await staleDecodeStarted.Task;

        isEggActive = false;
        await h.Vm.RefreshBundledBackgroundAsync(new LauncherSettings(), CancellationToken.None);
        Assert.Same(latestImage, h.Vm.BackgroundImageSource);

        releaseStaleDecode.SetResult();
        await firstRefresh;

        Assert.Same(latestImage, h.Vm.BackgroundImageSource);
        Assert.True(staleImage.IsDisposed);
        Assert.False(latestImage.IsDisposed);
    }

    [Fact]
    public async Task RefreshBundledBackgroundAsync_WhenVideoHasNoThumbnail_NotifiesPaletteOnDateTransition()
    {
        var isEggActive = false;
        var wallpaperNotifications = 0;
        var videoPath = await WriteTempFileAsync("bg.mp4", [0x00, 0x00, 0x00, 0x18]);
        using var h = CreateHarness(
            onPaletteRefresh: _ => wallpaperNotifications++,
            videoThumbnailLoader: (_, _) => Task.FromResult<IImage?>(null),
            isDecemberEighthEasterEggActive: () => isEggActive);
        var videoSettings = CustomSettings(videoPath, ThemeColorModes.Wallpaper);

        await h.UpdateAsync(videoSettings);
        await h.Vm.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));
        var notificationsAfterSelect = wallpaperNotifications;

        isEggActive = true;
        await h.Vm.RefreshBundledBackgroundAsync(videoSettings, CancellationToken.None);

        Assert.Equal(notificationsAfterSelect + 1, wallpaperNotifications);
    }

    private BackgroundHarness CreateHarness(
        Func<Uri, object?>? responder = null,
        Action<LauncherSettings>? onPaletteRefresh = null,
        Func<string, PixelSize, IImage?>? fileLoader = null,
        Func<IImage?>? bundledLoader = null,
        IWindowMetricsService? metrics = null,
        Func<string, CancellationToken, Task<IImage?>>? videoThumbnailLoader = null,
        Func<bool>? isDecemberEighthEasterEggActive = null,
        bool useRealDecoders = false)
    {
        var cache = CreateCache(responder ?? (_ => PngBytes));
        var vm = useRealDecoders
            ? new BackgroundViewModel(cache, new LocalDiagnostics(), onPaletteRefresh ?? (_ => { }))
            : new BackgroundViewModel(
                cache,
                new LocalDiagnostics(),
                onPaletteRefresh ?? (_ => { }),
                windowMetrics: metrics,
                videoThumbnailLoader: videoThumbnailLoader,
                imageLoader: fileLoader ?? ((_, _) => new TestImage()),
                bundledImageLoader: bundledLoader ?? (() => new TestImage()),
                isDecemberEighthEasterEggActive: isDecemberEighthEasterEggActive);
        return new BackgroundHarness(cache, vm);
    }

    private async Task<string> WriteTempFileAsync(string name, byte[]? content = null)
    {
        var path = Path.Combine(tempDir, name);
        await File.WriteAllBytesAsync(path, content ?? []);
        return path;
    }

    private static LauncherSettings CustomSettings(string path, string? themeColorMode = null, int? volume = null)
    {
        var settings = new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Custom,
            CustomBackgroundPath = path
        };
        if (themeColorMode is not null)
        {
            settings.ThemeColorMode = themeColorMode;
        }

        if (volume.HasValue)
        {
            settings.BackgroundVideoVolume = volume.Value;
        }

        return settings;
    }

    private static LauncherStatusSnapshot CreateRemoteSnapshot(string hash) => new()
    {
        Settings = new LauncherSettings { ProxyMode = ProxyModes.Direct },
        Remote = new LauncherRemoteState
        {
            BaseConfig = new BaseConfigResponse
            {
                LauncherBackgroundImg = "https://images.example.invalid/background.png",
                LauncherBackgroundImgCrc64 = hash
            }
        }
    };

    private RemoteImageStore CreateCache(Func<Uri, object?> responder) =>
        new(new StubRemoteHttpTransport(responder), new Crc64Service(), TestDataRoot.ForDirectory(rootDir));

    private async Task<string> ComputeHashAsync(byte[] bytes)
    {
        var path = await WriteTempFileAsync("hash-source.png", bytes);
        return await new Crc64Service().ComputeFileAsync(path);
    }

    public void Dispose() => rootDir.Dispose();

    [Fact]
    public void ResolveRandomBackgroundFile_WhenMultipleFilesExist_SkipsCurrentFile()
    {
        using var dir = TestDirectory.Create();
        var first = dir.Sub("first.png");
        File.WriteAllText(first, "");
        Assert.Equal(first, BackgroundViewModel.ResolveRandomBackgroundFile(dir.Path, first));
        var next = dir.Sub("second.jpg");
        File.WriteAllText(next, "");
        Assert.Equal(next, BackgroundViewModel.ResolveRandomBackgroundFile(dir.Path, first));
    }

    private sealed class BackgroundHarness(RemoteImageStore cache, BackgroundViewModel vm) : IDisposable
    {
        public BackgroundViewModel Vm { get; } = vm;

        public Task UpdateAsync(
            LauncherSettings settings,
            LauncherStatusSnapshot? snapshot = null,
            CancellationToken cancellationToken = default) =>
            Vm.UpdateBackgroundImageAsync(settings, snapshot, cancellationToken);

        public void Dispose()
        {
            Vm.Dispose();
            cache.Dispose();
        }
    }

    private sealed class SubscriptionWindowMetrics : IWindowMetricsService
    {
        public int Subscriptions { get; private set; }
        public PixelSize GetPhysicalClientSize() => new(1300, 754);
        public event Action? PhysicalSizeChanged
        {
            add => Subscriptions++;
            remove => Subscriptions--;
        }
    }

    private sealed class SteppedWindowMetrics : IWindowMetricsService
    {
        private PixelSize size = BackgroundImageDecoder.FallbackTarget;
        public event Action? PhysicalSizeChanged { add { } remove { } }
        public void ReportRealWindowSize() => size = new PixelSize(1300, 754);
        public PixelSize GetPhysicalClientSize() => size;
    }

    private sealed class TestImage : IImage, IDisposable
    {
        public Size Size => new(1, 1);
        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect) { }
        public void Dispose() => IsDisposed = true;
        public bool IsDisposed { get; private set; }
    }
}
