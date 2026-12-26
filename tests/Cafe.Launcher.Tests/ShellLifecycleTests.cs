using System.Security.Cryptography;
using System.Text;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class ShellLifecycleTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly ToastService toastService = new();
    private readonly List<ToastNotification> raisedToasts = [];
    private readonly List<string?> openedUrls = [];
    private readonly List<LauncherTestGraph> graphs = [];

    public ShellLifecycleTests() => toastService.ToastRaised += raisedToasts.Add;

    public void Dispose()
    {
        foreach (var graph in graphs) graph.Dispose();
        tempDir.Dispose();
    }

    [Fact]
    public async Task RefreshAsync_WhenCoreLoadThrows_ShowsRefreshErrorStateAndErrorToast()
    {
        var settingsService = new LauncherSettingsService(tempDir.DataRoot);
        await settingsService.SaveAsync(new LauncherSettings { ShowRemoteContentCard = true });
        var fixture = CreateLifecycle(new ScriptedCoreService(new InvalidOperationException("load failed")), settingsService: settingsService);

        await fixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(fixture.Shell.I18n["gameRemoteStateUnavailable"], fixture.Shell.NetworkText);
        Assert.Equal(fixture.Shell.I18n["versionUnavailable"], fixture.Shell.VersionText);
        Assert.False(fixture.Lifecycle.IsBusy);
        Assert.False(fixture.Shell.IsBusy);
        Assert.False(fixture.RemoteContent.IsLoading);
        Assert.Contains("load failed", Assert.Single(raisedToasts, t => t.Severity == ToastSeverity.Error).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshAsync_ShowsSavedOrSnapshotDownloadSource()
    {
        var settingsService = new LauncherSettingsService(tempDir.DataRoot);
        await settingsService.SaveAsync(new LauncherSettings { PatchUrlGroup = PatchUrlGroups.Cafe });
        var failedFixture = CreateLifecycle(new ScriptedCoreService(new InvalidOperationException("load failed")), settingsService: settingsService);
        Assert.Equal(failedFixture.Shell.I18n["downloadSourceLoading"], failedFixture.Shell.DownloadSourceText);

        await failedFixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));
        var expectedCafe = string.Format(CultureInfo.InvariantCulture, failedFixture.Shell.I18n["downloadSourceValue"], failedFixture.Shell.I18n["downloadSourceCafe"]);
        Assert.Equal(expectedCafe, failedFixture.Shell.DownloadSourceText);

        var snapshot = CreateSnapshot();
        snapshot.Settings.PatchUrlGroup = PatchUrlGroups.Cafe;
        var okFixture = CreateLifecycle(new ScriptedCoreService(snapshot));
        await okFixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(expectedCafe, okFixture.Shell.DownloadSourceText);
    }

    [Fact]
    public async Task RefreshAsync_AfterRecoverableFailure_RestoresSnapshotAndResumesPersistedDownload()
    {
        var core = new ScriptedCoreService(new InvalidOperationException("load failed"), CreateSnapshot());
        var fixture = CreateLifecycle(core);

        await fixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(0, fixture.OperationsBackend.ResumeCallCount);

        await fixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, core.LoadCount);
        Assert.Equal(1, fixture.OperationsBackend.ResumeCallCount);
        Assert.Equal("BlueArchive.exe", fixture.Shell.ExecutableNameText);
        Assert.Equal(fixture.Shell.I18n["statusNetworkLoaded"], fixture.Shell.NetworkText);
        Assert.Equal(
            string.Format(CultureInfo.InvariantCulture, fixture.Shell.I18n["downloadSourceValue"], fixture.Shell.I18n["downloadSourceOfficial"]),
            fixture.Shell.DownloadSourceText);
        Assert.False(fixture.Lifecycle.IsBusy);
    }

    [Fact]
    public async Task HandleSettingsSavedAsync_WhenFollowUpRefreshFails_ReportsErrorWithoutThrowing()
    {
        var core = new ScriptedCoreService(new InvalidOperationException("load failed"));
        var fixture = CreateLifecycle(core);

        await fixture.Lifecycle.HandleSettingsSavedAsync(LauncherSettings.CreateDefaults()).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, core.LoadCount);
        Assert.False(fixture.Lifecycle.IsBusy);
        Assert.Equal(fixture.Shell.I18n["gameRemoteStateUnavailable"], fixture.Shell.NetworkText);
        Assert.Contains(raisedToasts, t => t.Severity == ToastSeverity.Error && t.Message.Contains("load failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HandleSettingsSavedAsync_WhileDownloadRunning_SkipsShellRefresh()
    {
        var backend = new StubGameOperationExecutor();
        var core = new ScriptedCoreService(CreateSnapshot());
        var fixture = CreateLifecycle(core, operationsBackend: backend);
        await fixture.Lifecycle.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, core.LoadCount);

        backend.IsDownloadRunning = true;
        await fixture.Lifecycle.HandleSettingsSavedAsync(LauncherSettings.CreateDefaults()).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, core.LoadCount);
        Assert.Equal(1, backend.ResumeCallCount);
        Assert.True(backend.IsDownloadRunning);
        Assert.DoesNotContain(raisedToasts, t => t.Severity == ToastSeverity.Error);
    }

    [Fact]
    public async Task HandleSetupWizardCompletedAsync_OnFirstRun_DoesNotShowRepairPrompt()
    {
        var snapshot = CreateSnapshot();
        snapshot.RuntimeState = LauncherRuntimeState.Ready;
        snapshot.LocalGame = new LocalInstallationState
        {
            Kind = LocalInstallationStateKind.Valid,
            GamePath = snapshot.LocalGame.GamePath,
            GameConfig = new GameLauncherConfig { Name = "BlueArchive", Version = "1.0.0" }
        };
        var fixture = CreateLifecycle(new ScriptedCoreService(snapshot));
        fixture.Dialogs.IsSetupWizardVisible = true;

        await fixture.Lifecycle.HandleSetupWizardCompletedAsync(CreateWizardSettings()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(fixture.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task HandleSetupWizardCompletedAsync_WhenSaveFails_KeepsWizardVisibleAndSucceedsOnRetry()
    {
        var blockedPath = CreateBlockedSettingsPath();
        var core = new ScriptedCoreService(CreateSnapshot());
        var fixture = CreateLifecycle(core, settingsService: new LauncherSettingsService(TestDataRoot.ForFile(blockedPath)));
        fixture.Dialogs.IsSetupWizardVisible = true;

        await Assert.ThrowsAnyAsync<IOException>(() => fixture.Lifecycle.HandleSetupWizardCompletedAsync(CreateWizardSettings()).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(fixture.Dialogs.IsSetupWizardVisible);
        Assert.Equal(0, core.LoadCount);
        Assert.Equal(0, fixture.OperationsBackend.ResumeCallCount);

        File.Delete(Path.GetDirectoryName(blockedPath)!);
        await fixture.Lifecycle.HandleSetupWizardCompletedAsync(CreateWizardSettings()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(fixture.Dialogs.IsSetupWizardVisible);
        Assert.True(File.Exists(blockedPath));
        Assert.Equal(1, core.LoadCount);
        Assert.False(fixture.Lifecycle.IsBusy);
    }

    [Fact]
    public async Task SwitchSourceThenOpenPanelAsync_WhenSaveFails_KeepsStateAndSucceedsOnRetry()
    {
        var blockedPath = CreateBlockedSettingsPath();
        var settingsService = new LauncherSettingsService(TestDataRoot.ForFile(blockedPath));
        var snapshot = CreateSnapshot();
        snapshot.Settings.PatchUrlGroup = PatchUrlGroups.Cafe;
        var core = new ScriptedCoreService(snapshot);
        var fixture = CreateLifecycle(core, settingsService: settingsService);
        fixture.Settings.Editor.Current.PatchUrlGroup = PatchUrlGroups.Official;

        await fixture.Lifecycle.SwitchSourceThenOpenPanelAsync().WaitAsync(TimeSpan.FromSeconds(2));
        var errorToast = Assert.Single(raisedToasts, t => t.Severity == ToastSeverity.Error);
        Assert.True(MentionsIoFailure(errorToast.Message), $"错误提示应点名一个 IO 异常：{errorToast.Message}");
        Assert.False(fixture.ResourcePanel.IsResourcePanelVisible);
        Assert.Equal(PatchUrlGroups.Official, fixture.Settings.Editor.Current.PatchUrlGroup);
        Assert.False(File.Exists(settingsService.SettingsPath));
        Assert.Equal(0, core.LoadCount);

        File.Delete(Path.GetDirectoryName(blockedPath)!);
        await fixture.Lifecycle.SwitchSourceThenOpenPanelAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(fixture.ResourcePanel.IsResourcePanelVisible);
        Assert.Equal(PatchUrlGroups.Cafe, fixture.Settings.Editor.Current.PatchUrlGroup);
        Assert.True(File.Exists(blockedPath));
        Assert.Equal(1, core.LoadCount);
        Assert.False(fixture.Lifecycle.IsBusy);
    }

    [Fact]
    public void ConfirmUpdateAvailableRequested_WhenConfirmed_OpensReleasePageOnceAndStopsAfterDispose()
    {
        var fixture = CreateLifecycle(new ScriptedCoreService(CreateSnapshot()));
        fixture.Dialogs.LauncherUpdate.Show("9.9.9", [], LauncherUpdateInAppAvailability.PlatformUnsupported);
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        Assert.Equal(LauncherProfiles.Cafe.GitHubReleasesPageUrl, Assert.Single(openedUrls));

        fixture.Lifecycle.Dispose();
        fixture.Dialogs.LauncherUpdate.Show("9.9.9", [], LauncherUpdateInAppAvailability.PlatformUnsupported);
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        Assert.Single(openedUrls);
    }

    private (ShellFixture Fixture, ReleaseFile[] Files, RecordingUpdateApplier Applier) CreateSelfUpdateFixture(
        Func<Uri, object> responder, byte[] payload)
    {
        var applier = new RecordingUpdateApplier();
        var selfUpdate = new LauncherSelfUpdateService(
            new LauncherUpdateDownloader(new StubRemoteHttpTransport(responder)),
            new FixedHostInfoProvider(new LauncherUpdateHostInfo(IsWindows: true, IsX64: true, IsInstallerInstall: false)),
            applier, tempDir.DataRoot, new LocalDiagnostics());
        var fixture = CreateLifecycle(new ScriptedCoreService(CreateSnapshot()), launcherSelfUpdateService: selfUpdate, launcherUpdateApplier: applier);
        ReleaseFile[] files =
        [
            new() { Name = "Cafe.Launcher_v9.9.9_win-x64.zip", Url = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v9.9.9/Cafe.Launcher_v9.9.9_win-x64.zip", Size = payload.Length },
            new() { Name = "SHA256SUMS", Url = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v9.9.9/SHA256SUMS", Size = 128 }
        ];
        return (fixture, files, applier);
    }

    [Fact]
    public async Task SelfUpdate_WhenConfirmed_DownloadsVerifiesAndRaisesApply()
    {
        var payload = Encoding.UTF8.GetBytes("launcher package payload");
        var sha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var (fixture, files, applier) = CreateSelfUpdateFixture(
            uri => uri.AbsolutePath.EndsWith("SHA256SUMS", StringComparison.Ordinal) ? $"{sha}  Cafe.Launcher_v9.9.9_win-x64.zip" : payload, payload);

        fixture.Dialogs.LauncherUpdate.Show("9.9.9", files, LauncherUpdateInAppAvailability.Available);
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        await TestWait.UntilAsync(() => fixture.Dialogs.LauncherUpdate.IsReadyToRestart, TimeSpan.FromSeconds(5), "The self-update should reach the ready-to-restart state.");

        Assert.True(fixture.Dialogs.LauncherUpdate.IsApplying);
        Assert.False(fixture.Dialogs.LauncherUpdate.IsDownloading);
        Assert.Equal(100d, fixture.Dialogs.LauncherUpdate.Progress);

        int closeCount = 0, shutdownCount = 0;
        fixture.WindowChrome.CloseRequested += () => closeCount++;
        fixture.WindowChrome.ShutdownRequested += () => shutdownCount++;
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        Assert.Equal((1, 0, 1, LauncherUpdateTarget.WindowsPortable), (applier.StartCount, closeCount, shutdownCount, applier.LastTarget));
    }

    [Fact]
    public async Task SelfUpdate_WhenVerificationFails_OffersReleasePage()
    {
        var payload = Encoding.UTF8.GetBytes("launcher package payload");
        var (fixture, files, _) = CreateSelfUpdateFixture(
            uri => uri.AbsolutePath.EndsWith("SHA256SUMS", StringComparison.Ordinal) ? $"{new string('0', 64)}  Cafe.Launcher_v9.9.9_win-x64.zip" : payload, payload);

        fixture.Dialogs.LauncherUpdate.Show("9.9.9", files, LauncherUpdateInAppAvailability.Available);
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        await TestWait.UntilAsync(() => !fixture.Dialogs.LauncherUpdate.SupportsInAppApply, TimeSpan.FromSeconds(5), "A failed self-update should expose the release-page fallback.");

        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        Assert.Equal(LauncherProfiles.Cafe.GitHubReleasesPageUrl, Assert.Single(openedUrls));
    }

    [Fact]
    public async Task SelfUpdate_WhenTheTargetResolvesToALocalAddress_ShowsTheBlockedAddressHint()
    {
        var payload = Encoding.UTF8.GetBytes("launcher package payload");
        var (fixture, files, _) = CreateSelfUpdateFixture(
            uri => uri.AbsolutePath.EndsWith("SHA256SUMS", StringComparison.Ordinal) ? BlockedAddressRejection() : payload, payload);

        fixture.Dialogs.LauncherUpdate.Show("9.9.9", files, LauncherUpdateInAppAvailability.Available);
        fixture.Dialogs.LauncherUpdate.ConfirmCommand.Execute(null);
        await TestWait.UntilAsync(() => !fixture.Dialogs.LauncherUpdate.IsDownloading, TimeSpan.FromSeconds(5), "A blocked-address failure should end the download state.");

        Assert.Equal(fixture.Shell.I18n[LocalizationKeys.LauncherUpdateDownloadBlocked], Assert.Single(raisedToasts, t => t.Severity == ToastSeverity.Error).Message);
        Assert.False(fixture.Dialogs.LauncherUpdate.SupportsInAppApply);
        Assert.False(fixture.Lifecycle.IsBusy);
    }

    private static InvalidOperationException BlockedAddressRejection()
    {
        var ex = new InvalidOperationException("Remote URL resolves to a blocked network address. Blocked: 127.0.0.1");
        ex.Data[RemoteHttpUrlValidator.BlockedAddressDataKey] = true;
        return ex;
    }

    [Fact]
    public async Task Unwire_AfterWired_StopsCrossFeatureEventFlow()
    {
        var fixture = CreateLifecycle(new ScriptedCoreService(CreateSnapshot()), uiInvoker: InvokeOnCallingThread);
        var windowShutdownCount = 0;
        fixture.WindowChrome.ShutdownRequested += () => windowShutdownCount++;

        ShowExitNotice(fixture.Dialogs, "unwire-guard-before");
        fixture.Dialogs.DismissNoticeCommand.Execute(null);
        await fixture.Operations.ViewTaskLogCommand.ExecuteAsync(null);
        Assert.Equal((1, true), (windowShutdownCount, fixture.LogViewer.IsVisible));

        fixture.Lifecycle.Unwire();
        fixture.LogViewer.CloseCommand.Execute(null);

        ShowExitNotice(fixture.Dialogs, "unwire-guard-after");
        fixture.Dialogs.DismissNoticeCommand.Execute(null);
        await fixture.Operations.ViewTaskLogCommand.ExecuteAsync(null);
        Assert.Equal((1, false), (windowShutdownCount, fixture.LogViewer.IsVisible));
    }

    private static void ShowExitNotice(DialogsViewModel dialogs, string content) =>
        dialogs.ShowNoticeDialogIfNeededAsync(
            new BaseConfigResponse { NoticePopOpen = true, NoticeContent = content, ExitLauncherOpen = true },
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();

    [Fact]
    public async Task InitializeAsync_WhenStartupUpdateCheckThrows_CompletesWithoutErrorToast()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.EnableStartupUpdateCheck = true;
        var fixture = CreateLifecycle(new ScriptedCoreService(snapshot),
            launcherUpdateService: new LauncherUpdateService(LauncherProfiles.Cafe,
                new StubRemoteHttpTransport(_ => throw new HttpRequestException("update probe failed")), currentVersionOverride: "0.0.0"));

        await fixture.Lifecycle.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(2));
        var pending = fixture.Lifecycle.PendingStartupUpdateCheck;
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(TaskStatus.RanToCompletion, pending.Status);
        Assert.DoesNotContain(raisedToasts, t => t.Severity == ToastSeverity.Error);
        Assert.Equal("BlueArchive.exe", fixture.Shell.ExecutableNameText);
        Assert.False(fixture.Lifecycle.IsBusy);
    }

    private static Task InvokeOnCallingThread(Action action) { action(); return Task.CompletedTask; }

    private static bool MentionsIoFailure(string message) =>
        message.Contains("IOException", StringComparison.Ordinal)
        || message.Contains("DirectoryNotFoundException", StringComparison.Ordinal)
        || message.Contains("UnauthorizedAccessException", StringComparison.Ordinal);

    private string CreateBlockedSettingsPath()
    {
        var blocker = Path.Combine(tempDir, "settings-blocked");
        File.WriteAllText(blocker, "a file blocks directory creation");
        return Path.Combine(blocker, "settings.json");
    }

    private LauncherSettings CreateWizardSettings()
    {
        var settings = LauncherSettings.CreateDefaults();
        settings.GamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        return settings;
    }

    private LauncherStatusSnapshot CreateSnapshot()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        return new()
        {
            Settings = new LauncherSettings { GamePath = gamePath },
            LocalGame = new LocalInstallationState { GamePath = gamePath },
            Remote = new LauncherRemoteState { GameConfig = new GameConfigResponse { GameLatestVersion = "1.0.0", GameStartExeName = "BlueArchive" } },
            CheckedAt = DateTimeOffset.Now
        };
    }

    private ShellFixture CreateLifecycle(
        ILauncherStatusSnapshotService coreService,
        LauncherSettingsService? settingsService = null,
        LauncherUpdateService? launcherUpdateService = null,
        StubGameOperationExecutor? operationsBackend = null,
        Func<Action, Task>? uiInvoker = null,
        LauncherSelfUpdateService? launcherSelfUpdateService = null,
        ILauncherUpdateApplier? launcherUpdateApplier = null)
    {
        settingsService ??= new LauncherSettingsService(tempDir.DataRoot);
        launcherUpdateService ??= new LauncherUpdateService(LauncherProfiles.Cafe,
            new StubRemoteHttpTransport(_ => throw new HttpRequestException("stub transport answered NotFound", null, HttpStatusCode.NotFound)),
            currentVersionOverride: "0.0.0");
        operationsBackend ??= new StubGameOperationExecutor();

        var graph = LauncherTestGraph.Create(tempDir.DataRoot, new LauncherTestGraphOptions
        {
            CoreService = coreService,
            SavedSettings = new SavedSettingsTestRig(settingsService),
            LauncherUpdateService = launcherUpdateService,
            OperationExecutor = operationsBackend,
            LauncherSelfUpdateService = launcherSelfUpdateService,
            LauncherUpdateApplier = launcherUpdateApplier,
            ToastService = toastService,
            OpenExternalUrl = openedUrls.Add,
            DispatchToUi = uiInvoker ?? InvokeOnCallingThread
        });
        graphs.Add(graph);
        var f = graph.Family;
        return new ShellFixture(graph.Lifecycle, f.Shell, f.RemoteContent, f.Dialogs, f.Settings, f.ResourcePanel,
            operationsBackend, f.Operations, f.WindowChrome, f.LogViewer);
    }

    [Fact]
    public async Task InitializeAsync_WhileSupplementalLoadIsStalled_CompletesEssentialAndStaysInteractive()
    {
        var snapshot = CreateSnapshot();
        snapshot.RuntimeState = LauncherRuntimeState.Ready;
        snapshot.Settings.ShowRemoteContentCard = true;
        var core = new TwoPhaseCoreService(snapshot, blockSupplemental: true);
        var fixture = CreateLifecycle(core);
        var supplementalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        core.SupplementalStarted = supplementalStarted;

        await fixture.Lifecycle.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await supplementalStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(fixture.Lifecycle.IsBusy);
        Assert.False(fixture.Shell.IsBusy);
        Assert.True(fixture.RemoteContent.IsLoading);
        Assert.Equal("BlueArchive.exe", fixture.Shell.ExecutableNameText);
        Assert.False(fixture.Dialogs.IsNoticeDialogVisible);

        // Shutdown cancels and drains the stalled supplemental phase.
        await fixture.Lifecycle.PrepareForShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(fixture.RemoteContent.IsLoading);
    }

    [Fact]
    public async Task RefreshAsync_WhenPreviousSupplementalIgnoresCancellation_DoesNotApplyStaleRemoteContentOrLoadingState()
    {
        var first = CreateSnapshot();
        first.Remote.BaseConfig = new BaseConfigResponse
        {
            NoticePopOpen = true,
            NoticeContent = "stale first notice"
        };
        var second = CreateSnapshot();
        second.RuntimeState = LauncherRuntimeState.NotInstalled;
        second.Remote.BaseConfig = new BaseConfigResponse
        {
            NoticePopOpen = true,
            NoticeContent = "fresh second notice"
        };

        var core = new UncooperativeSupplementalCoreService(first);
        var fixture = CreateLifecycle(core);

        await fixture.Lifecycle.InitializeAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await core.FirstSupplementalStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(fixture.RemoteContent.IsLoading);

        // The stale supplemental ignores cancellation and releases after the second refresh already finished.
        await fixture.Lifecycle.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("fresh second notice", fixture.Dialogs.NoticeDialogContent);
        Assert.False(fixture.RemoteContent.IsLoading);

        core.ReleaseFirst.TrySetResult();
        await core.FirstFinished.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Task.Delay(100);
        await fixture.Lifecycle.PrepareForShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("fresh second notice", fixture.Dialogs.NoticeDialogContent);
        Assert.False(fixture.RemoteContent.IsLoading);
    }

    private sealed class UncooperativeSupplementalCoreService(LauncherStatusSnapshot first) : ILauncherStatusSnapshotService
    {
        private int essentialCalls;
        private int supplementalCalls;
        public TaskCompletionSource FirstSupplementalStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default) =>
            LoadEssentialAsync(cancellationToken);

        public Task<LauncherStatusSnapshot> LoadEssentialAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Interlocked.Increment(ref essentialCalls) == 1
                ? first
                : new LauncherStatusSnapshot
                {
                    Settings = first.Settings,
                    LocalGame = first.LocalGame,
                    RuntimeState = first.RuntimeState,
                    Remote = new LauncherRemoteState()
                });

        public async Task LoadSupplementalRemoteAsync(LauncherStatusSnapshot target, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref supplementalCalls) == 1)
            {
                FirstSupplementalStarted.TrySetResult();
                await ReleaseFirst.Task;
                target.Remote.BaseConfig = first.Remote.BaseConfig;
                FirstFinished.TrySetResult();
            }

            target.Remote.BaseConfig = new BaseConfigResponse
            {
                NoticePopOpen = true,
                NoticeContent = "fresh second notice"
            };
        }
    }

    private sealed class TwoPhaseCoreService(LauncherStatusSnapshot snapshot, bool blockSupplemental) : ILauncherStatusSnapshotService
    {
        public LauncherStatusSnapshot NextSnapshot { get; set; } = snapshot;
        public bool BlockSupplemental { get; set; } = blockSupplemental;
        public TaskCompletionSource? SupplementalStarted { get; set; }
        public int EssentialCount { get; private set; }
        public int SupplementalCount { get; private set; }
        private readonly TaskCompletionSource releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int supplementalCalls;

        public void ReleaseFirstSupplemental() => releaseFirst.TrySetResult();

        public Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default) =>
            LoadEssentialAsync(cancellationToken);

        public Task<LauncherStatusSnapshot> LoadEssentialAsync(CancellationToken cancellationToken = default)
        {
            EssentialCount++;
            return Task.FromResult(NextSnapshot);
        }

        public async Task LoadSupplementalRemoteAsync(LauncherStatusSnapshot target, CancellationToken cancellationToken = default)
        {
            SupplementalCount++;
            var call = Interlocked.Increment(ref supplementalCalls);
            SupplementalStarted?.TrySetResult();
            if (BlockSupplemental)
            {
                await Task.WhenAny(releaseFirst.Task, Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken));
            }
        }
    }

    private sealed record ShellFixture(
        ShellLifecycle Lifecycle, ShellViewModel Shell, RemoteContentViewModel RemoteContent, DialogsViewModel Dialogs,
        SettingsViewModel Settings, ResourcePanelViewModel ResourcePanel, StubGameOperationExecutor OperationsBackend,
        GameOperationsViewModel Operations, WindowChromeViewModel WindowChrome, LogViewerDialogViewModel LogViewer);

    private sealed class ScriptedCoreService(params object[] script) : ILauncherStatusSnapshotService
    {
        private int next;
        public int LoadCount { get; private set; }
        public Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
        {
            var step = script[Math.Min(next++, script.Length - 1)];
            LoadCount++;
            return Task.FromResult(step switch
            {
                Exception failure => throw failure,
                LauncherStatusSnapshot snapshot => snapshot,
                _ => throw new InvalidOperationException("Unexpected script step.")
            });
        }
    }

    private sealed class RecordingUpdateApplier : ILauncherUpdateApplier
    {
        public bool IsAvailable => true;
        public int StartCount { get; private set; }
        public LauncherUpdateTarget LastTarget { get; private set; }
        public bool TryStartApply(LauncherSelfUpdatePreparation preparation) { StartCount++; LastTarget = preparation.Target; return true; }
        public void CleanupAbandonedHelperDirectories() { }
    }

    private sealed class FixedHostInfoProvider(LauncherUpdateHostInfo info) : ILauncherUpdateHostInfoProvider
    {
        public LauncherUpdateHostInfo GetHostInfo() => info;
    }
}
