using System.Diagnostics;
using System.Text.Json;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI;
using Cafe.Launcher.UI.Composition;
using Cafe.Launcher.UI.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

/// <summary>
/// <see cref="LauncherPresentationSession"/> 生命周期接缝契约测试。
/// </summary>
public sealed class LauncherPresentationSessionTests
{
    [Fact]
    public void AddLauncherPresentationServices_WithoutAServiceCollection_Throws() =>
        Assert.Throws<ArgumentNullException>(() =>
            LauncherPresentationServiceRegistrations.AddLauncherPresentationServices(
                null!,
                new LauncherDataRoot(Path.GetTempPath()),
                new LauncherBuildIdentity("1.0.0", "test", "", "Debug")));

    [Fact]
    public void Session_WithoutCoreCollaborators_FailsToResolve()
    {
        using var directory = TestDirectory.Create();
        using var provider = new ServiceCollection()
            .AddLauncherPresentationServices(
                new LauncherDataRoot(directory.Path),
                new LauncherBuildIdentity("1.0.0", "test", "", "Debug"))
            .BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<LauncherPresentationSession>());
    }

    [AvaloniaFact]
    public void Session_IsRegisteredAsASingleton()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        Assert.Same(provider.GetRequiredService<LauncherPresentationSession>(), provider.GetRequiredService<LauncherPresentationSession>());
    }

    [AvaloniaFact]
    public async Task Session_BeforeTheWindowExists_ReportsTheMissingPresentation()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        var ct = TestContext.Current.CancellationToken;

        Assert.Throws<InvalidOperationException>(() => session.AttachStartupBehavior(false, false, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.InitializeAsync(ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.LaunchGameAsync(ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.PrepareForShutdownAsync(ct));
    }

    [AvaloniaFact]
    public async Task Session_AfterDispose_RejectsEveryLifecycleCall()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        session.Dispose();
        session.Dispose();

        Assert.Throws<ObjectDisposedException>(() => session.CreateMainWindow());
        Assert.Throws<ObjectDisposedException>(() => session.ShowWindow());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.InitializeAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.LaunchGameAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.PrepareForShutdownAsync());
    }

    [AvaloniaFact]
    public void Session_CreatesTheWindowAndTrayFromTheContainer()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        var session = provider.GetRequiredService<LauncherPresentationSession>();

        var window = session.CreateMainWindow();
        Assert.IsType<MainWindow>(window);
        Assert.Same(window, session.CreateMainWindow());
        session.ShowWindow();
        session.AttachStartupBehavior(false, false, TestContext.Current.CancellationToken);
    }

    [AvaloniaFact]
    public async Task Startup_WhenTheSavedAgreementVersionIsStale_ShowsOnlyTheAgreementStep()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        using var theme = ThemeVariantSnapshot.Capture(ThemeVariant.Light);
        var viewModel = await StartWithStaleAgreementAsync(provider, s => { s.Language = LauncherLanguages.Japanese; s.ThemeMode = ThemeModes.Dark; });

        var wizard = viewModel.Dialogs.SetupWizard;
        Assert.True(wizard.IsConsentUpdateMode);
        var terms = File.ReadAllText(TestRepository.FromRepositoryRoot("TERMS.md"));
        var privacy = File.ReadAllText(TestRepository.FromRepositoryRoot("PRIVACY.md"));
        Assert.Contains(terms.Trim(), wizard.AgreementMarkdown, StringComparison.Ordinal);
        Assert.Contains(privacy.Trim(), wizard.AgreementMarkdown, StringComparison.Ordinal);
        Assert.Equal(2, wizard.Step);
        Assert.True(wizard.IsLastStep);
        Assert.False(wizard.CanSkip);
        Assert.False(wizard.CanGoPrevious);
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.Japanese);
        Assert.Equal(localizer.F(LocalizationKeys.SetupWizardStepProgress, 1, 1), wizard.StepProgress);
        Assert.Equal(LauncherLanguages.Japanese, wizard.Language);
        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
    }

    [AvaloniaFact]
    public void SetupWizard_WhenExitingWithoutConsent_RequestsShutdownThroughTheHostWiring()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        var shutdowns = 0;
        viewModel.WindowChrome.ShutdownRequested += () => shutdowns++;
        viewModel.Dialogs.ShowSetupWizard();
        viewModel.Dialogs.SetupWizard.SkipCommand.Execute(null);
        Assert.Equal(1, shutdowns);
    }

    [AvaloniaFact]
    public async Task Startup_WhenConsentIsCompleted_InitializesTheShellOnce()
    {
        using var directory = TestDirectory.Create();
        var core = new CountingCoreService();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory, s => s.AddSingleton<ILauncherStatusSnapshotService>(core));
        var viewModel = await StartWithStaleAgreementAsync(provider, s => s.EnableStartupUpdateCheck = false);

        var wizard = viewModel.Dialogs.SetupWizard;
        wizard.MarkAgreementRead();
        wizard.IsAgreementAccepted = true;
        await wizard.CompleteCommand.ExecuteAsync(null);
        Assert.Equal(1, core.LoadCount);
        var saved = await provider.GetRequiredService<ILauncherSettingsService>().ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(LauncherAgreement.CurrentVersion, saved.AcceptedAgreementVersion);
        Assert.False(saved.EnableStartupUpdateCheck);
    }

    [AvaloniaFact]
    public async Task Startup_WhenAgreementUpdateRequired_StartsDecemberEighthDateWatch()
    {
        var dateWatchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory, services =>
        {
            services.AddSingleton<ILauncherStatusSnapshotService>(new CountingCoreService());
            services.AddSingleton(new PresentationEnvironment
            {
                GetLocalNow = static () => new DateTime(2026, 12, 7, 23, 59, 0),
                DelayUntilDateCheckAsync = (_, token) =>
                {
                    dateWatchStarted.TrySetResult();
                    var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    token.Register(() => tcs.TrySetCanceled(token));
                    return tcs.Task;
                }
            });
        });
        await StartWithStaleAgreementAsync(provider, s => s.EnableStartupUpdateCheck = false);
        await dateWatchStarted.Task;
    }

    [AvaloniaFact]
    public async Task LaunchGameAsync_WithACancelledShutdownToken_DoesNotStartTheGame()
    {
        using var directory = TestDirectory.Create();
        using var provider = HeadlessTestHost.CreateServiceProvider(directory);
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        session.CreateMainWindow();
        using var shutdown = new CancellationTokenSource();
        await shutdown.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => session.LaunchGameAsync(shutdown.Token));
    }

    [AvaloniaFact]
    public async Task Shutdown_DuringStartupInitialization_WaitsForTheStartupContinuationWithoutFaulting()
    {
        using var directory = TestDirectory.Create();
        using var shutdown = new CancellationTokenSource();
        var settings = new BlockingStartupRead(honorCancel: true, shutdown.Token);
        using var provider = HeadlessTestHost.CreateServiceProvider(directory, s => s.AddSingleton<ILauncherSettingsService>(settings));
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        var window = session.CreateMainWindow();
        session.AttachStartupBehavior(false, false, shutdown.Token);
        window.Show();

        await settings.Entered.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(session.IsStartupFinished);
        await shutdown.CancelAsync();

        var sw = Stopwatch.StartNew();
        await session.PrepareForShutdownAsync().WaitAsync(LauncherPresentationSession.StartupShutdownWaitBudget + TimeSpan.FromSeconds(5));
        sw.Stop();

        Assert.True(sw.Elapsed < LauncherPresentationSession.StartupShutdownWaitBudget, $"关闭屏障等了 {sw.Elapsed}，超过了启动收口预算。");
        Assert.True(session.IsStartupFinished);
        Assert.True(session.StartupTask!.IsCompletedSuccessfully);
        Assert.True(settings.ObservedCancel);
    }

    [AvaloniaFact]
    public async Task PrepareForShutdownAsync_WhenStartupIgnoresTheShutdownToken_ReturnsWithinTheWaitBudget()
    {
        using var directory = TestDirectory.Create();
        using var shutdown = new CancellationTokenSource();
        var settings = new BlockingStartupRead(honorCancel: false, shutdown.Token);
        using var provider = HeadlessTestHost.CreateServiceProvider(directory, s => s.AddSingleton<ILauncherSettingsService>(settings));
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        var window = session.CreateMainWindow();
        session.AttachStartupBehavior(false, false, shutdown.Token);
        window.Show();

        await settings.Entered.WaitAsync(TimeSpan.FromSeconds(5));
        await shutdown.CancelAsync();

        var sw = Stopwatch.StartNew();
        await session.PrepareForShutdownAsync().WaitAsync(LauncherPresentationSession.StartupShutdownWaitBudget + TimeSpan.FromSeconds(10));
        sw.Stop();

        Assert.True(sw.Elapsed < LauncherPresentationSession.StartupShutdownWaitBudget + TimeSpan.FromSeconds(5));
        Assert.False(session.IsStartupFinished);
        settings.Release();
        await session.StartupTask!.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PrepareForShutdownAsync_WithRealDownload_WaitsForCancellationCleanupAndPreservesStopIntent(bool paused, bool userStopped)
    {
        using var directory = TestDirectory.Create();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloader = new StubFileDownloadService(async (_, control, token) =>
        {
            await control.ReportProgressAsync(0, token);
            started.TrySetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally { canceled.TrySetResult(); await releaseCleanup.Task; }
        });
        var transport = new StubRemoteHttpTransport(uri =>
            uri.AbsolutePath.Contains("/api/launcher/game/config/json", StringComparison.Ordinal)
                ? "{\"code\":200,\"data\":{\"url\":\"https://manifest.example.invalid/manifest.json\"}}"
                : JsonSerializer.Serialize(new RemoteManifest { Source = "source", File = [new ManifestFile { Path = "data/file.bin", Size = "1", Hash = "0" }] }));
        using var provider = HeadlessTestHost.CreateServiceProvider(directory, s =>
        {
            s.AddSingleton<IRemoteHttpTransport>(transport);
            s.AddSingleton<IFileDownloadService>(downloader);
            s.AddSingleton<IGameProcessTracker>(TestGameProcessTracker.None());
        });
        var session = provider.GetRequiredService<LauncherPresentationSession>();
        session.CreateMainWindow();
        var vm = provider.GetRequiredService<MainWindowViewModel>();
        var gamePath = Path.Combine(directory.Path, "YostarGames", "BlueArchive_JP");
        var settings = new LauncherSettings { GamePath = gamePath, ProxyMode = ProxyModes.Direct };
        await provider.GetRequiredService<ISavedSettingsWriter>().ReplaceAsync(settings);
        vm.Operations.ApplySnapshot(new LauncherStatusSnapshot
        {
            Settings = settings,
            LocalGame = new LocalInstallationState { GamePath = gamePath },
            RuntimeState = LauncherRuntimeState.NotInstalled,
            Remote = new LauncherRemoteState
            {
                GameConfig = new GameConfigResponse { GameLatestVersion = "1.0.0", GameLatestFilePath = "manifest.json", GameStartExeName = "CafeTestGame" },
                CdnConfig = new CdnConfigResponse { PrimaryCdn = "https://cdn.example.invalid", BackUpCdn = "https://backup.example.invalid" }
            }
        });
        vm.Shell.IsBusy = false;
        var operation = vm.Operations.InstallOrUpdateCommand.ExecuteAsync(null);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var downloads = provider.GetRequiredService<IGameDownloadService>();
            if (paused) { downloads.Pause(); Assert.True(downloads.IsPaused); }
            if (userStopped) { vm.Operations.StopOperation(GameOperationStopIntent.UserStop); Assert.False(downloads.IsRunning); }

            var shutdown = session.PrepareForShutdownAsync();
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(shutdown.IsCompleted);
            Assert.False(operation.IsCompleted);
            releaseCleanup.TrySetResult();
            await shutdown.WaitAsync(TimeSpan.FromSeconds(5));
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(!userStopped, File.Exists(directory.DataRoot.DownloadStatePath));
            Assert.False(downloads.IsRunning);
            Assert.Empty(vm.Snackbars.ActiveSnackbars);
        }
        finally
        {
            releaseCleanup.TrySetResult();
            vm.Operations.StopOperation(GameOperationStopIntent.ProcessExit);
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<MainWindowViewModel> StartWithStaleAgreementAsync(ServiceProvider provider, Action<LauncherSettings> configure)
    {
        var saved = LauncherSettings.CreateDefaults();
        saved.AcceptedAgreementVersion = "2026-12-30";
        configure(saved);
        await provider.GetRequiredService<ISavedSettingsWriter>().ReplaceAsync(saved);

        var session = provider.GetRequiredService<LauncherPresentationSession>();
        var window = session.CreateMainWindow();
        session.AttachStartupBehavior(false, false, TestContext.Current.CancellationToken);
        window.Show();

        var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        await HeadlessTestHost.WaitUntilAsync(() => viewModel.Dialogs.IsSetupWizardVisible,
            TimeSpan.FromSeconds(5), "协议版本过期时未在预算内显示重新征询。");
        return viewModel;
    }

    private sealed class BlockingStartupRead(bool honorCancel, CancellationToken shutdownToken) : ILauncherSettingsService
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Entered => entered.Task;
        public bool ObservedCancel { get; private set; }
        public void Release() => release.TrySetResult();

        public async Task<(LauncherSettings Settings, bool CanEdit)> ReadForEditingAsync(CancellationToken cancellationToken = default) =>
            (await ReadAsync(cancellationToken), true);

        public async Task<LauncherSettings> ReadAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken != shutdownToken) return LauncherSettings.CreateDefaults();
            entered.TrySetResult();
            if (honorCancel)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
                catch (OperationCanceledException) { ObservedCancel = true; throw; }
                return LauncherSettings.CreateDefaults();
            }
            await release.Task;
            throw new OperationCanceledException(cancellationToken);
        }
    }
}
