using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public partial class MainWindowViewModelTests
{
    [Fact]
    public async Task Dispose_UnsubscribesSettingsEditorNotifications()
    {
        var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());
        var notificationCount = 0;
        vm.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingsViewModel.IsSettingsDirty)) notificationCount++; };

        vm.Dispose();
        contexts[^1].Dispose();
        vm.Settings.Editor.Current.Language = LauncherLanguages.Japanese;

        Assert.Equal(0, notificationCount);
    }

    [Fact]
    public async Task Dispose_UnhooksLifecycleCoordinationDelegates()
    {
        var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        Assert.NotNull(vm.Settings.Appearance.GetBackgroundBitmapAsync);
        Assert.NotNull(vm.Settings.PreviewAppearanceAsync);
        Assert.NotNull(vm.Settings.SavedSettingsFollowThrough);
        Assert.NotNull(vm.RemoteContent.OpenExternalUrlRequested);

        vm.Dispose();

        Assert.Null(vm.Settings.Appearance.GetBackgroundBitmapAsync);
        Assert.Null(vm.Settings.PreviewAppearanceAsync);
        Assert.Null(vm.Settings.SavedSettingsFollowThrough);
        Assert.Null(vm.RemoteContent.OpenExternalUrlRequested);
    }

    [Fact]
    public async Task Constructor_DoesNotLoadLauncherState()
    {
        var core = new CountingCoreService(CreateSnapshot());
        using var vm = await CreateViewModelAsync(core);

        Assert.Equal(0, core.LoadCount);
    }

    [Fact]
    public async Task InitializeAsync_WhenCalledTwice_LoadsLauncherStateOnce()
    {
        var core = new CountingCoreService(CreateSnapshot());
        using var vm = await CreateViewModelAsync(core);

        await vm.InitializeAsync();
        await vm.InitializeAsync();

        Assert.Equal(1, core.LoadCount);
    }

    [Fact]
    public async Task HandleOperationsRefreshRequestedAsync_ConsumesSkipPersistedResumeOnce()
    {
        var (core, backend) = (new CountingCoreService(CreateSnapshot()), new StubGameOperationExecutor());
        using var vm = await CreateViewModelAsync(core, gameOperationsBackend: backend);

        await vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.Normal);
        Assert.Equal(1, backend.ResumeCallCount);

        await vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.SkipPersistedResume);
        Assert.Equal(1, backend.ResumeCallCount);

        await vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.Normal);
        Assert.Equal(2, backend.ResumeCallCount);
        Assert.Equal(3, core.LoadCount);
    }

    [Fact]
    public async Task ShellSetLoading_UsesPureLoadingValuesForStatusDetails()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Shell.SetLoading();

        Assert.Equal(vm.Shell.ExecutableNameText, vm.Shell.LaunchCheckValueText);
        Assert.DoesNotContain(':', vm.Shell.ExecutableNameText);
        Assert.DoesNotContain('：', vm.Shell.ExecutableNameText);
    }

    [Fact]
    public async Task ShellSetLaunchCheckResult_UpdatesPureStatusDetailValue()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Shell.SetLaunchCheckResult("manifest verified");

        Assert.Equal("manifest verified", vm.Shell.LaunchCheckValueText);
        Assert.DoesNotContain("Launch check:", vm.Shell.LaunchCheckValueText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("启动校验：", vm.Shell.LaunchCheckValueText, StringComparison.Ordinal);
        Assert.DoesNotContain("起動チェック：", vm.Shell.LaunchCheckValueText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InitializeAsync_WhenSnapshotLoads_PopulatesPureStatusDetailValues()
    {
        var snapshot = CreateSnapshot();
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot));
        await vm.InitializeAsync();

        Assert.Equal("BlueArchive.exe", vm.Shell.ExecutableNameText);
        Assert.Equal(vm.Shell.I18n[LocalizationKeys.StatusLaunchCheckLocal], vm.Shell.LaunchCheckValueText);
        Assert.DoesNotContain("Executable", vm.Shell.ExecutableNameText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("启动程序", vm.Shell.ExecutableNameText, StringComparison.Ordinal);
        Assert.DoesNotContain("実行ファイル", vm.Shell.ExecutableNameText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshAsync_WhileCoreLoadIsPending_ShowsRemoteContentLoadingState()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.ShowRemoteContentCard = true;
        snapshot.Remote.OperationsResource = CreateOperationsResource();
        var core = new BlockingSecondLoadCoreService(snapshot);
        using var vm = await CreateViewModelAsync(core);
        await vm.InitializeAsync();

        var refreshTask = vm.RefreshCommand.ExecuteAsync(null);
        await core.SecondLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try
        {
            Assert.True(vm.IsBusy);
            Assert.True(vm.RemoteContent.IsLoading);
            Assert.True(vm.RemoteContent.IsPanelVisible);
        }
        finally
        {
            core.ReleaseSecondLoad.TrySetResult();
            await refreshTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.False(vm.IsBusy);
        Assert.False(vm.RemoteContent.IsLoading);
        Assert.True(vm.RemoteContent.IsPanelVisible);
    }

    [Fact]
    public async Task PrepareForShutdownAsync_WhileRefreshIsPending_CancelsAndDrainsRefresh()
    {
        var core = new BlockingSecondLoadCoreService(CreateSnapshot());
        using var vm = await CreateViewModelAsync(core);
        await vm.InitializeAsync();

        var refreshTask = vm.RefreshCommand.ExecuteAsync(null);
        await core.SecondLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await vm.PrepareForShutdownAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await refreshTask.WaitAsync(TimeSpan.FromSeconds(2));
        await vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.SkipPersistedResume);

        Assert.Equal(2, core.LoadCount);
        Assert.False(vm.IsBusy);
        Assert.False(vm.RemoteContent.IsLoading);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("repair")]
    [InlineData("resume")]
    public async Task PrepareForShutdownAsync_WhileGameOperationIsPending_WaitsForItsCleanup(string kind)
    {
        var snapshot = CreateSnapshot();
        snapshot.RuntimeState = kind == "install" ? LauncherRuntimeState.NotInstalled : LauncherRuntimeState.Ready;
        var backend = new StubGameOperationExecutor();
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), gameOperationsBackend: backend);
        await vm.InitializeAsync();
        var stopped = new GameDownloadResult.Stopped(kind == "repair" ? GameOperation.Repair : GameOperation.InstallOrUpdate);
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumeCompletion = new TaskCompletionSource<GameDownloadResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        (backend.InstallCompletion, backend.RepairCompletion, backend.ResumeCompletion) = (completion, completion, resumeCompletion);
        int TotalCalls() => backend.InstallCallCount + backend.RepairCallCount + backend.ResumeCallCount;
        var initialCalls = TotalCalls();
        var operation = kind switch
        {
            "install" => vm.Operations.InstallOrUpdateCommand.ExecuteAsync(null),
            "repair" => vm.Operations.RepairAsync(),
            _ => vm.Operations.ResumePersistedDownloadAsync(CancellationToken.None)
        };
        try
        {
            Assert.Equal(initialCalls + 1, TotalCalls());
            Assert.False(operation.IsCompleted);
            var shutdown = vm.PrepareForShutdownAsync();
            Assert.False(shutdown.IsCompleted);
            Assert.Equal(DownloadStopReason.ApplicationExit, backend.LastStopReason);
            completion.TrySetResult(stopped);
            resumeCompletion.TrySetResult(null);
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            await shutdown.WaitAsync(TimeSpan.FromSeconds(5));

            var calls = TotalCalls();
            vm.Shell.IsBusy = false;
            await vm.Operations.InstallOrUpdateCommand.ExecuteAsync(null);
            await vm.Operations.RepairAsync();
            await vm.Operations.ResumePersistedDownloadAsync(CancellationToken.None);
            Assert.Equal(calls, TotalCalls());
        }
        finally
        {
            completion.TrySetResult(stopped);
            resumeCompletion.TrySetResult(null);
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task RefreshAsync_WhenRequestsOverlap_SerializesLoadsAndKeepsNewestSnapshot()
    {
        var (initial, older, newest) = (CreateSnapshot(), CreateSnapshot(), CreateSnapshot());
        (initial.RuntimeState, older.RuntimeState, newest.RuntimeState) =
            (LauncherRuntimeState.NotInstalled, LauncherRuntimeState.Corrupted, LauncherRuntimeState.Ready);
        var core = new SequencedBlockingCoreService(initial, older, newest);
        using var vm = await CreateViewModelAsync(core);
        await vm.InitializeAsync();

        var olderRefresh = vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.SkipPersistedResume);
        await core.SecondLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var newestRefresh = vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.SkipPersistedResume);

        core.ReleaseSecondLoad.TrySetResult();
        await Task.WhenAll(olderRefresh, newestRefresh).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, core.MaximumConcurrency);
        Assert.Equal(3, core.LoadCount);
        Assert.True(vm.Operations.IsControlPanelVisible);
        Assert.False(vm.Operations.IsInstallPanelVisible);
    }

    [Fact]
    public async Task InitializeAsync_WhenCoreLoadFails_DoesNotShowNetworkLoadedSnackbar()
    {
        var (successSnackbars, snackbarService) = (new List<string>(), new SnackbarService());
        using var vm = await CreateViewModelAsync(CountingCoreService.Throwing(new InvalidOperationException("load failed")), snackbarService: snackbarService);
        snackbarService.MessageEnqueued += n => { if (n.Severity == MessageSeverity.Success) successSnackbars.Add(n.Message); };

        await vm.InitializeAsync();

        Assert.DoesNotContain(vm.Shell.I18n["statusNetworkLoaded"], successSnackbars);
        Assert.False(vm.RemoteContent.IsLoading);
    }

    [Fact]
    public async Task InitializeAsync_WhenStartupUpdateCheckEnabledAndUpdateAvailable_ShowsSnackbarThatOpensDialogWithoutRechecking()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.EnableStartupUpdateCheck = true;
        snapshot.Settings.UpdateChannel = UpdateChannels.Stable;
        snapshot.Settings.Language = LauncherLanguages.English;
        var (snackbars, snackbarService, transportCalls) = (new List<SnackbarMessage>(), new SnackbarService(), 0);
        snackbarService.MessageEnqueued += snackbars.Add;
        var notesUri = new Uri(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.GetLauncherReleaseNotesPath("99.0.0"));
        const string releaseJson = """[{"version":"99.0.0","files":[{"name":"installer.exe","url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v99.0.0/installer.exe","size":123456}],"releaseDate":"2026-01-01"}]""";
        var transport = new StubRemoteHttpTransport(uri => { transportCalls++; return uri == notesUri ? """{"releaseNotes":"## 99.0.0 notes"}""" : releaseJson; });
        var updateSvc = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), snackbarService: snackbarService, launcherUpdateService: updateSvc);

        await vm.InitializeAsync();
        await vm.PendingStartupUpdateCheck.WaitAsync(TimeSpan.FromSeconds(2));

        var updateSnackbar = Assert.Single(snackbars, t => t.Message.Contains("99.0.0"));
        var action = Assert.IsType<SnackbarAction>(updateSnackbar.Action);
        Assert.Equal("View Update", action.Label);
        var callsAfterStartup = transportCalls;

        action.Invoke();
        await Task.Delay(50);

        Assert.Equal("99.0.0", vm.Dialogs.LauncherUpdate.Version);
        Assert.True(vm.Dialogs.LauncherUpdate.IsVisible);
        Assert.Equal(callsAfterStartup + 1, transportCalls);
        Assert.Equal(notesUri, transport.RequestedUris[^1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_WhenStartupUpdateDisabledOrNoUpdate_DoesNotShowSnackbar(bool enabled)
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.EnableStartupUpdateCheck = enabled;
        snapshot.Settings.UpdateChannel = UpdateChannels.Stable;
        snapshot.Settings.Language = LauncherLanguages.English;
        var (snackbars, snackbarService) = (new List<string>(), new SnackbarService());
        snackbarService.MessageEnqueued += n => snackbars.Add(n.Message);
        var transport = new StubRemoteHttpTransport(_ => """
            [{"version":"1.0.0","files":[{"name":"installer.exe","url":"https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.0.0/installer.exe","size":123456}]}]
            """);
        var updateService = new LauncherUpdateService(LauncherProfiles.Cafe, transport, currentVersionOverride: "1.0.0");
        using var vm = await CreateViewModelAsync(
            new CountingCoreService(snapshot), snackbarService: snackbarService, launcherUpdateService: updateService);

        await vm.InitializeAsync();
        await vm.PendingStartupUpdateCheck.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(enabled ? 1 : 0, transport.RequestedUris.Count);
        Assert.DoesNotContain(snackbars, t => t.Contains("available"));
    }

    private sealed class SequencedBlockingCoreService(
        LauncherStatusSnapshot initial, LauncherStatusSnapshot older, LauncherStatusSnapshot newest) : ILauncherStatusSnapshotService
    {
        private int loadCount, currentConcurrency, maximumConcurrency;
        public int LoadCount => Volatile.Read(ref loadCount);
        public int MaximumConcurrency => Volatile.Read(ref maximumConcurrency);
        public TaskCompletionSource SecondLoadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecondLoad { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
        {
            var invocation = Interlocked.Increment(ref loadCount);
            UpdateMaximum(Interlocked.Increment(ref currentConcurrency));
            try
            {
                if (invocation == 2)
                {
                    SecondLoadStarted.TrySetResult();
                    await ReleaseSecondLoad.Task.WaitAsync(cancellationToken);
                }

                return invocation switch { 1 => initial, 2 => older, _ => newest };
            }
            finally { Interlocked.Decrement(ref currentConcurrency); }
        }

        private void UpdateMaximum(int value)
        {
            for (var current = Volatile.Read(ref maximumConcurrency);
                 current < value && Interlocked.CompareExchange(ref maximumConcurrency, value, current) != current;
                 current = Volatile.Read(ref maximumConcurrency))
            {
            }
        }
    }
}
