using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public partial class MainWindowViewModelTests
{
    [Fact]
    public async Task InitializeAsync_WithReducedMotion_AppliesMotionPreference()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Reduced;
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(() => true));

        await viewModel.InitializeAsync();

        Assert.True(viewModel.IsMotionReduced);
        Assert.False(viewModel.IsMotionEnabled);
    }

    [Fact]
    public async Task SaveSettingsAsync_WithFullMotion_AppliesMotionPreferenceImmediately()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Reduced;
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            gameOperationsBackend: new StubGameOperationExecutor { IsDownloadRunning = true },
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(() => false));
        await viewModel.InitializeAsync();
        viewModel.Settings.Editor.Current.MotionMode = MotionModes.Full;

        await SaveSettingsAsync(viewModel);

        Assert.False(viewModel.IsMotionReduced);
        Assert.True(viewModel.IsMotionEnabled);
    }

    [Fact]
    public async Task InitializeAsync_WithReducedMotionAndBanners_DoesNotStartBannerCarousel()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Reduced;
        snapshot.Remote.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            BannerLoop = true,
            OperationsBannerList = [new(), new()]
        };
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(() => true));

        await viewModel.InitializeAsync();

        Assert.True(viewModel.IsMotionReduced);
        Assert.False(viewModel.RemoteContent.IsCarouselTimerRunning);
    }

    [Fact]
    public async Task SaveSettingsAsync_WithReducedMotionAndBanners_StopsBannerCarouselImmediately()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Full;
        snapshot.Remote.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            BannerLoop = true,
            OperationsBannerList = [new(), new()]
        };
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            gameOperationsBackend: new StubGameOperationExecutor { IsDownloadRunning = true },
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(() => true));
        await viewModel.InitializeAsync();
        Assert.True(viewModel.RemoteContent.IsCarouselTimerRunning);

        viewModel.Settings.Editor.Current.MotionMode = MotionModes.Reduced;
        await SaveSettingsAsync(viewModel);

        Assert.True(viewModel.IsMotionReduced);
        Assert.False(viewModel.RemoteContent.IsCarouselTimerRunning);
    }

    [Fact]
    public async Task RefreshSystemMotionPreference_SystemMode_ReevaluatesEffectiveMotion()
    {
        var animationsEnabled = true;
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.System;
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(
                () => animationsEnabled));
        await viewModel.InitializeAsync();
        Assert.False(viewModel.IsMotionReduced);
        animationsEnabled = false;

        viewModel.RefreshSystemMotionPreference();

        Assert.True(viewModel.IsMotionReduced);
    }

    [Fact]
    public async Task RefreshSystemMotionPreference_UnchangedSystemValue_RetainsChildStateAndReadsProvider()
    {
        var providerReadCount = 0;
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.System;
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(
                () =>
                {
                    providerReadCount++;
                    return true;
                }));
        await viewModel.InitializeAsync();
        var carouselTransition = viewModel.RemoteContent.CarouselTransition;
        var readsBeforeRefresh = providerReadCount;

        viewModel.RefreshSystemMotionPreference();

        Assert.Same(carouselTransition, viewModel.RemoteContent.CarouselTransition);
        Assert.Equal(readsBeforeRefresh + 1, providerReadCount);
    }

    [Theory]
    [InlineData(MotionModes.Full)]
    [InlineData(MotionModes.Reduced)]
    public async Task RefreshSystemMotionPreference_ExplicitMode_NeverReadsProvider(string motionMode)
    {
        var providerReadCount = 0;
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = motionMode;
        using var savedSettings = new SavedSettingsTestRig(
            tempDir.Sub(LauncherPaths.LauncherSettingsFileName));
        await savedSettings.SeedAsync(snapshot.Settings);
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            savedSettings: savedSettings,
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(
                () =>
                {
                    providerReadCount++;
                    return false;
                }));

        await viewModel.InitializeAsync();
        viewModel.RefreshSystemMotionPreference();

        Assert.Equal(0, providerReadCount);
    }

    [Fact]
    public async Task RefreshSystemMotionPreference_BeforeSettingsSnapshotInitialized_DoesNotReadProvider()
    {
        var providerReadCount = 0;
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Full;
        using var savedSettings = new SavedSettingsTestRig(
            tempDir.Sub(LauncherPaths.LauncherSettingsFileName));
        await savedSettings.SeedAsync(snapshot.Settings);
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            savedSettings: savedSettings,
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(
                () =>
                {
                    providerReadCount++;
                    return true;
                }));

        viewModel.RefreshSystemMotionPreference();

        Assert.Equal(0, providerReadCount);
        Assert.True(viewModel.IsMotionReduced);

        await viewModel.InitializeAsync();

        Assert.Equal(0, providerReadCount);
        Assert.False(viewModel.IsMotionReduced);
    }

    [Fact]
    public async Task RefreshSystemMotionPreference_CoreLoadFails_UsesPersistedSystemSnapshot()
    {
        var animationsEnabled = true;
        var providerReadCount = 0;
        var persistedSettings = new LauncherSettings
        {
            GamePath = "persisted-game-path",
            MotionMode = MotionModes.System
        };
        using var savedSettings = new SavedSettingsTestRig(
            tempDir.Sub(LauncherPaths.LauncherSettingsFileName));
        await savedSettings.SeedAsync(persistedSettings);
        using var viewModel = await CreateViewModelAsync(
            CountingCoreService.Throwing(new InvalidOperationException("load failed")),
            savedSettings: savedSettings,
            systemAnimationSettingsProvider: new SystemAnimationSettingsProvider(
                () =>
                {
                    providerReadCount++;
                    return animationsEnabled;
                }));

        await viewModel.InitializeAsync();
        Assert.Equal(
            persistedSettings.GamePath,
            viewModel.Settings.Editor.GetSavedSnapshot().GamePath);
        Assert.False(viewModel.IsMotionReduced);
        var readsBeforeRefresh = providerReadCount;
        animationsEnabled = false;

        viewModel.RefreshSystemMotionPreference();

        Assert.Equal(readsBeforeRefresh + 1, providerReadCount);
        Assert.True(viewModel.IsMotionReduced);
    }

    [Fact]
    public async Task InitializeAsync_InitialReducedValue_SynchronizesChildMotionPreferences()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.MotionMode = MotionModes.Reduced;
        using var savedSettings = new SavedSettingsTestRig(
            tempDir.Sub(LauncherPaths.LauncherSettingsFileName));
        await savedSettings.SeedAsync(snapshot.Settings);
        var snackbarService = new SnackbarService();
        var displayDelay = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var exitDelayCalls = 0;
        using var viewModel = await CreateViewModelAsync(
            new CountingCoreService(snapshot),
            savedSettings: savedSettings,
            snackbarService: snackbarService,
            snackbarDelayAsync: (delay, cancellationToken) =>
            {
                if (delay == AnimationTimings.ExitAnimationDuration)
                {
                    Interlocked.Increment(ref exitDelayCalls);
                    return Task.CompletedTask;
                }

                return displayDelay.Task.WaitAsync(cancellationToken);
            });
        viewModel.RemoteContent.ApplyMotionPreference(reduceMotion: false);
        viewModel.Snackbars.ApplyMotionPreference(reduceMotion: false);

        await viewModel.InitializeAsync();
        snackbarService.Show("reduced");
        var snackbar = Assert.Single(viewModel.Snackbars.ActiveSnackbars);
        viewModel.Snackbars.Dismiss(snackbar);

        Assert.True(viewModel.IsMotionReduced);
        Assert.Equal(
            TimeSpan.Zero,
            Assert.IsType<global::Cafe.Launcher.UI.Helpers.BannerCarouselTransition>(
                viewModel.RemoteContent.CarouselTransition).Duration);
        Assert.Empty(viewModel.Snackbars.ActiveSnackbars);
        Assert.False(snackbar.IsExiting);
        Assert.Equal(0, exitDelayCalls);
        displayDelay.TrySetResult();
    }
}
