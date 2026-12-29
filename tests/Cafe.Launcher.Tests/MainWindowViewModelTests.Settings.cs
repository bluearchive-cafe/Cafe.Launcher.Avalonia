using Avalonia.Media;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Tests;

public partial class MainWindowViewModelTests
{
    private async Task<SavedSettingsTestRig> SeedSettingsAsync(LauncherSettings? settings = null)
    {
        var rig = new SavedSettingsTestRig(tempDir.Sub(LauncherPaths.LauncherSettingsFileName));
        await rig.SeedAsync(settings ?? new LauncherSettings());
        return rig;
    }

    private LauncherStatusSnapshot CreateInstalledSnapshot(LauncherRuntimeState state, string patchUrlGroup)
    {
        var snapshot = CreateSnapshot();
        snapshot.RuntimeState = state;
        snapshot.Settings.PatchUrlGroup = patchUrlGroup;
        snapshot.LocalGame = new LocalInstallationState
        {
            Kind = LocalInstallationStateKind.Valid,
            GamePath = snapshot.LocalGame.GamePath,
            GameConfig = new GameLauncherConfig { Name = "BlueArchive", Version = "1.0.0" }
        };
        return snapshot;
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenHttp2IsEnabled_ConfiguresFutureClients()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { EnableHttp2 = false });
        vm.Settings.Editor.Current.EnableHttp2 = true;
        await SaveSettingsAsync(vm);

        using var lease = await httpClientFactory.CreateLeaseAsync(ProxyModes.Direct);
        Assert.Equal(HttpVersion.Version20, lease.Client.DefaultRequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, lease.Client.DefaultVersionPolicy);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenRemoteContentVisibilityChanges_AppliesBeforeRefreshCompletes()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.ShowRemoteContentCard = true;
        snapshot.Remote.OperationsResource = CreateOperationsResource();
        var coreService = new BlockingSecondLoadCoreService(snapshot);
        using var vm = await CreateViewModelAsync(coreService);
        await vm.InitializeAsync();
        Assert.True(vm.RemoteContent.HasRemoteContent);
        vm.Settings.Editor.Current.ShowRemoteContentCard = false;

        var saveTask = SaveSettingsAsync(vm);
        await coreService.SecondLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try { Assert.False(vm.RemoteContent.HasRemoteContent); }
        finally { coreService.ReleaseSecondLoad.TrySetResult(); await saveTask.WaitAsync(TimeSpan.FromSeconds(5)); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackgroundRefresh_WhenSettingsAreEdited_PreservesDraftAndAppearancePreview(bool editDuringRefresh)
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.EnableHttp2 = false;
        var saved = await SeedSettingsAsync(snapshot.Settings);
        var videoPath = Path.Combine(tempDir, "draft-background.mp4");
        await File.WriteAllBytesAsync(videoPath, []);
        var picker = new StubFilePickerService { BackgroundFilePicker = (_, _) => Task.FromResult<string?>(videoPath) };
        var coreService = new BlockingSecondLoadCoreService(snapshot);
        using var vm = await CreateViewModelAsync(coreService, saved, filePickerService: picker);
        await vm.InitializeAsync();
        vm.WindowChrome.ToggleSettingsCommand.Execute(null);

        async Task EditDraftAsync()
        {
            vm.Settings.Editor.Current.EnableHttp2 = true;
            await vm.Settings.ChooseBackgroundFileCommand.ExecuteAsync(null);
            vm.Settings.Editor.Current.BackgroundVideoVolume = 35;
            await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(videoPath, vm.Background.BackgroundVideoPath);
            Assert.Equal(35, vm.Background.BackgroundVideoVolume);
        }

        if (!editDuringRefresh)
            await EditDraftAsync();

        var refresh = vm.HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode.SkipPersistedResume);
        try
        {
            await coreService.SecondLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (editDuringRefresh)
                await EditDraftAsync();
            Assert.True(vm.Settings.CanSaveSettings);
        }
        finally
        {
            coreService.ReleaseSecondLoad.TrySetResult();
            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(2, coreService.LoadCount);
        Assert.True(vm.WindowChrome.IsSettingsVisible);
        Assert.True(vm.Settings.CanSaveSettings);
        Assert.True(vm.Settings.Editor.Current.EnableHttp2);
        Assert.Equal(videoPath, vm.Settings.Editor.Current.CustomBackgroundPath);
        Assert.Equal(videoPath, vm.Background.BackgroundVideoPath);
        Assert.Equal(35, vm.Background.BackgroundVideoVolume);
        Assert.False(vm.Settings.Editor.GetSavedSnapshot().EnableHttp2);
        Assert.False((await saved.SettingsService.ReadAsync()).EnableHttp2);

        await vm.WindowChrome.DiscardSettingsChangesCommand.ExecuteAsync(null);
        Assert.False(vm.Settings.IsSettingsDirty);
        Assert.False(vm.Settings.Editor.Current.EnableHttp2);
        Assert.Null(vm.Background.BackgroundVideoPath);
        Assert.Equal(0, vm.Background.BackgroundVideoVolume);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.Ready)]
    [InlineData(LauncherRuntimeState.UpdateAvailable)]
    public async Task SaveSettingsAsync_WhenPatchUrlGroupChangesForInstalledGame_ShowsRepairPrompt(LauncherRuntimeState state)
    {
        var snapshot = CreateInstalledSnapshot(state, PatchUrlGroups.Official);
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = snapshot.Settings.GamePath, PatchUrlGroup = PatchUrlGroups.Official });
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), saved);
        await vm.InitializeAsync();

        vm.Settings.Editor.Current.PatchUrlGroup = PatchUrlGroups.Cafe;
        await SaveSettingsAsync(vm);

        Assert.True(vm.Dialogs.RepairConfirm.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(vm.Dialogs.RepairConfirm.Message));
    }

    [Fact]
    public async Task ResetSettingsFromSettingsPage_WhenPatchUrlGroupChangesForInstalledGame_ShowsRepairPrompt()
    {
        var defaultsGroup = LauncherSettings.CreateDefaults().PatchUrlGroup;
        var seededGroup = defaultsGroup == PatchUrlGroups.Cafe ? PatchUrlGroups.Official : PatchUrlGroups.Cafe;
        var snapshot = CreateInstalledSnapshot(LauncherRuntimeState.Ready, seededGroup);
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = snapshot.Settings.GamePath, PatchUrlGroup = seededGroup });
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), saved);
        await vm.InitializeAsync();

        vm.Dialogs.SettingsResetConfirm.Show();
        await vm.Dialogs.SettingsResetConfirm.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(defaultsGroup, (await saved.SettingsService.ReadAsync()).PatchUrlGroup);
        Assert.True(vm.Dialogs.RepairConfirm.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(vm.Dialogs.RepairConfirm.Message));
    }

    [Fact]
    public async Task ResetSettingsFromSettingsPage_PreservesAcceptedAgreementVersion()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.AcceptedAgreementVersion = LauncherAgreement.CurrentVersion;
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = snapshot.Settings.GamePath, AcceptedAgreementVersion = LauncherAgreement.CurrentVersion });
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), saved);
        await vm.InitializeAsync();

        vm.Dialogs.SettingsResetConfirm.Show();
        await vm.Dialogs.SettingsResetConfirm.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(LauncherAgreement.CurrentVersion, (await saved.SettingsService.ReadAsync()).AcceptedAgreementVersion);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenDownloadIsRunning_UpdatesCurrentSnapshotWithoutRefreshing()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.PatchUrlGroup = PatchUrlGroups.Official;
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = snapshot.Settings.GamePath, PatchUrlGroup = PatchUrlGroups.Official });
        var coreService = new CountingCoreService(snapshot);
        using var vm = await CreateViewModelAsync(coreService, saved, gameOperationsBackend: new StubGameOperationExecutor { IsDownloadRunning = true });
        await vm.InitializeAsync();

        vm.Settings.Editor.Current.PatchUrlGroup = PatchUrlGroups.Cafe;
        await SaveSettingsAsync(vm);

        Assert.Equal(1, coreService.LoadCount);
        Assert.Equal(PatchUrlGroups.Cafe, snapshot.Settings.PatchUrlGroup);
        Assert.False(vm.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task ChooseGamePathAsync_UpdatesEditorWithoutPersistingUntilSave()
    {
        var pickedPath = Directory.CreateDirectory(Path.Combine(tempDir, "installed-game")).FullName;
        var expectedPath = Path.Combine(pickedPath, "YostarGames", "BlueArchive_JP");
        var saved = await SeedSettingsAsync();
        var snapshot = CreateSnapshot();
        snapshot.Settings.GamePath = "";
        snapshot.LocalGame = new LocalInstallationState();
        var picker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult<string?>(pickedPath) };
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot), saved, filePickerService: picker);
        await vm.InitializeAsync();
        vm.WindowChrome.IsSettingsVisible = true;

        await vm.Settings.ChooseGamePathCommand.ExecuteAsync(null);
        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.Equal(expectedPath, vm.Settings.Editor.Current.GamePath);
        Assert.Equal("", (await saved.SettingsService.ReadAsync()).GamePath);

        await SaveSettingsAsync(vm);
        Assert.False(vm.Settings.IsSettingsDirty);
        Assert.True(vm.WindowChrome.IsSettingsVisible);
        Assert.Equal(expectedPath, (await saved.SettingsService.ReadAsync()).GamePath);
    }

    [Fact]
    public async Task CommitInstallationPathAsync_PersistsOnlyGamePathAndRefreshesShell()
    {
        var originalPath = Path.Combine(tempDir, "original", "YostarGames", "BlueArchive_JP");
        var selectedRoot = Directory.CreateDirectory(Path.Combine(tempDir, "selected")).FullName;
        var expectedPath = Path.Combine(selectedRoot, "YostarGames", "BlueArchive_JP");
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = originalPath, ThemeMode = ThemeModes.Light });
        var snapshot = CreateSnapshot();
        snapshot.Settings.GamePath = originalPath;
        snapshot.Settings.ThemeMode = ThemeModes.Light;
        snapshot.LocalGame = CopyLocalGameWithPath(snapshot.LocalGame, originalPath);
        var picker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult<string?>(selectedRoot) };
        using var vm = await CreateViewModelAsync(new SettingsBackedCoreService(saved.SettingsService, snapshot), saved, filePickerService: picker);
        await vm.InitializeAsync();
        vm.Settings.Editor.Current.ThemeMode = ThemeModes.Dark;

        var draft = await vm.Settings.PickInstallationDraftAsync(originalPath);
        Assert.NotNull(draft);
        Assert.Equal(expectedPath, draft);
        Assert.True(await vm.Settings.CommitInstallationPathAsync(draft));
        var persisted = await saved.SettingsService.ReadAsync();
        Assert.Equal((expectedPath, ThemeModes.Light, expectedPath, expectedPath),
            (persisted.GamePath, persisted.ThemeMode, vm.Shell.PathText, vm.Settings.Editor.Current.GamePath));
    }

    [Fact]
    public async Task InstallationPreparation_OnlyExplicitIdentificationPersistsPathAndDoesNotResumeDuringCommit()
    {
        var originalPath = Path.Combine(tempDir, "original", "YostarGames", "BlueArchive_JP");
        var selectedRoot = Directory.CreateDirectory(Path.Combine(tempDir, "selected")).FullName;
        var expectedPath = Path.Combine(selectedRoot, "YostarGames", "BlueArchive_JP");
        var saved = await SeedSettingsAsync(new LauncherSettings { GamePath = originalPath });
        var snapshot = CreateSnapshot();
        snapshot.RuntimeState = LauncherRuntimeState.NotInstalled;
        snapshot.Settings.GamePath = originalPath;
        snapshot.LocalGame = CopyLocalGameWithPath(snapshot.LocalGame, originalPath);
        var backend = new StubGameOperationExecutor();
        var pickerCalls = 0;
        var picker = new StubFilePickerService { FolderPicker = (_, _) => { pickerCalls++; return Task.FromResult<string?>(selectedRoot); } };
        using var vm = await CreateViewModelAsync(new SettingsBackedCoreService(saved.SettingsService, snapshot), saved, filePickerService: picker, gameOperationsBackend: backend);
        await vm.InitializeAsync();
        var resumeCalls = backend.ResumeCallCount;

        await vm.Operations.PrimaryActionCommand.ExecuteAsync(null);
        await vm.Operations.ChooseInstallPathCommand.ExecuteAsync(null);
        Assert.Equal(expectedPath, vm.Operations.InstallPathDraft);
        Assert.Equal(originalPath, (await saved.SettingsService.ReadAsync()).GamePath);

        vm.Operations.CloseTaskCommand.Execute(null);
        await vm.Operations.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(originalPath, vm.Operations.InstallPathDraft);

        await vm.Operations.IdentifyInstalledGameCommand.ExecuteAsync(null);
        Assert.Equal((2, expectedPath, expectedPath, resumeCalls, 0, false),
            (pickerCalls, (await saved.SettingsService.ReadAsync()).GamePath, vm.Shell.PathText, backend.ResumeCallCount, backend.InstallCallCount, vm.Operations.IsTaskDialogVisible));
    }

    [Fact]
    public async Task ChooseBackgroundFileAsync_WhenVideoSelected_PreviewsDraftAndPersistsOnlyOnSave()
    {
        var pickedPath = Path.Combine(tempDir, "background.MP4");
        await File.WriteAllBytesAsync(pickedPath, []);
        var saved = await SeedSettingsAsync();
        var picker = new StubFilePickerService { BackgroundFilePicker = (_, _) => Task.FromResult<string?>(pickedPath) };
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved, filePickerService: picker);
        await vm.InitializeAsync();
        bool? videoVisibleAtNotification = null;
        vm.Background.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(BackgroundViewModel.IsVideoBackgroundSelected)) videoVisibleAtNotification = vm.Background.IsVideoBackgroundSelected; };

        await vm.Settings.ChooseBackgroundFileCommand.ExecuteAsync(null);
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(videoVisibleAtNotification);
        Assert.Equal(pickedPath, vm.Background.BackgroundVideoPath);

        vm.Settings.Editor.Current.BackgroundVideoVolume = 35;
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(35, vm.Background.BackgroundVideoVolume);

        vm.Settings.Editor.Current.BackgroundVideoMuted = true;
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, vm.Background.BackgroundVideoVolume);
        Assert.Equal(35, vm.Settings.Editor.Current.BackgroundVideoVolume);

        var beforeSave = await saved.SettingsService.ReadAsync();
        Assert.Equal((false, 0, "", true), (beforeSave.BackgroundVideoMuted, beforeSave.BackgroundVideoVolume, beforeSave.CustomBackgroundPath, vm.Settings.IsSettingsDirty));

        vm.WindowChrome.IsSettingsVisible = true;
        await vm.WindowChrome.DiscardSettingsChangesCommand.ExecuteAsync(null);
        Assert.Equal(("", 0, false, false), (vm.Settings.Editor.Current.CustomBackgroundPath, vm.Settings.Editor.Current.BackgroundVideoVolume, vm.Settings.Editor.Current.BackgroundVideoMuted, vm.Background.IsVideoBackgroundSelected));
        Assert.Null(vm.Background.BackgroundVideoPath);

        await vm.Settings.ChooseBackgroundFileCommand.ExecuteAsync(null);
        vm.Settings.Editor.Current.BackgroundVideoVolume = 35;
        vm.Settings.Editor.Current.BackgroundVideoMuted = true;
        await SaveSettingsAsync(vm);
        var persisted = await saved.SettingsService.ReadAsync();
        Assert.Equal((pickedPath, 35, true, false), (persisted.CustomBackgroundPath, persisted.BackgroundVideoVolume, persisted.BackgroundVideoMuted, vm.Settings.IsSettingsDirty));
    }

    [Theory]
    [InlineData("png", false)]
    [InlineData("jpg", false)]
    [InlineData("jpeg", false)]
    [InlineData("bmp", false)]
    [InlineData("webp", false)]
    [InlineData("MP4", true)]
    [InlineData("mkv", true)]
    [InlineData("webm", true)]
    public async Task ChooseBackgroundFileAsync_WhenImageOrVideoSelected_UpdatesDraftUntilSave(string extension, bool isVideo)
    {
        var pickedPath = Path.Combine(tempDir, $"background.{extension}");
        await File.WriteAllBytesAsync(pickedPath, []);
        var saved = await SeedSettingsAsync();
        string? pickerTitle = null, pickerFileTypeName = null;
        var picker = new StubFilePickerService { BackgroundFilePicker = (t, f) => { pickerTitle = t; pickerFileTypeName = f; return Task.FromResult<string?>(pickedPath); } };
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved, filePickerService: picker);
        await vm.InitializeAsync();

        await vm.Settings.ChooseBackgroundFileCommand.ExecuteAsync(null);
        await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(vm.Shell.I18n[LocalizationKeys.ChooseBackgroundFileTitle], pickerTitle);
        Assert.Equal(vm.Shell.I18n[LocalizationKeys.BackgroundFileTypes], pickerFileTypeName);
        var before = await saved.SettingsService.ReadAsync();
        Assert.Equal((true, pickedPath, BackgroundSources.Custom, isVideo, "", BackgroundSources.Bundled),
            (vm.Settings.IsSettingsDirty, vm.Settings.Editor.Current.CustomBackgroundPath, vm.Settings.Editor.Current.BackgroundSource,
             vm.Background.IsVideoBackgroundSelected, before.CustomBackgroundPath, before.BackgroundSource));

        await SaveSettingsAsync(vm);
        var after = await saved.SettingsService.ReadAsync();
        Assert.Equal((false, pickedPath, BackgroundSources.Custom), (vm.Settings.IsSettingsDirty, after.CustomBackgroundPath, after.BackgroundSource));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task ChooseBackgroundFileAsync_WhenCancelled_PreservesDraft(string? pickedPath)
    {
        var savedPath = Path.Combine(tempDir, "saved-background.mp4");
        var saved = await SeedSettingsAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Custom, CustomBackgroundPath = savedPath });
        var picker = new StubFilePickerService { BackgroundFilePicker = (_, _) => Task.FromResult(pickedPath) };
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved, filePickerService: picker);
        await vm.InitializeAsync();
        vm.Settings.Editor.Current.BackgroundVideoVolume = 35;
        var draftBefore = vm.Settings.Editor.GetSnapshot();

        await vm.Settings.ChooseBackgroundFileCommand.ExecuteAsync(null);

        Assert.True(draftBefore.HasSameSettingsState(vm.Settings.Editor.Current));
        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.Equal(savedPath, (await saved.SettingsService.ReadAsync()).CustomBackgroundPath);
    }

    [Fact]
    public async Task BackgroundFolderAndClearCommands_DoNotPersistUntilSave()
    {
        var savedPath = Path.Combine(tempDir, "saved-background.png");
        var pickedFolder = Directory.CreateDirectory(Path.Combine(tempDir, "backgrounds")).FullName;
        var persistedSettings = new LauncherSettings { BackgroundSource = BackgroundSources.Custom, CustomBackgroundPath = savedPath };
        var saved = await SeedSettingsAsync(persistedSettings);
        var picker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult<string?>(pickedFolder) };
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved, filePickerService: picker);
        await vm.InitializeAsync();
        vm.Settings.Editor.ApplySnapshot(persistedSettings);
        vm.Settings.Appearance.Load(persistedSettings);

        await vm.Settings.ChooseBackgroundFolderCommand.ExecuteAsync(null);
        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.Equal(pickedFolder, vm.Settings.Editor.Current.CustomBackgroundPath);
        Assert.Equal(savedPath, (await saved.SettingsService.ReadAsync()).CustomBackgroundPath);

        vm.Settings.ClearBackgroundCommand.Execute(null);
        Assert.Equal(("", BackgroundSources.Bundled, savedPath),
            (vm.Settings.Editor.Current.CustomBackgroundPath, vm.Settings.Editor.Current.BackgroundSource, (await saved.SettingsService.ReadAsync()).CustomBackgroundPath));

        await SaveSettingsAsync(vm);
        var after = await saved.SettingsService.ReadAsync();
        Assert.Equal(("", BackgroundSources.Bundled), (after.CustomBackgroundPath, after.BackgroundSource));
    }

    [Fact]
    public async Task DiscardSettingsChangesAsync_RestoresSnapshotAndClosesSettings()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.ThemeMode = ThemeModes.Light;
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot));
        await vm.InitializeAsync();
        vm.Settings.Editor.ApplySnapshot(snapshot.Settings);
        vm.Settings.Appearance.Load(snapshot.Settings);
        vm.WindowChrome.IsSettingsVisible = true;
        LauncherSettings? lastPreview = null;
        vm.Settings.PreviewAppearanceAsync = (s, _, _) => { lastPreview = s; return Task.CompletedTask; };
        vm.Settings.Editor.Current.ThemeMode = ThemeModes.Dark;

        vm.WindowChrome.ToggleSettingsCommand.Execute(null);
        Assert.True(vm.Settings.IsUnsavedChangesVisible);

        await vm.WindowChrome.DiscardSettingsChangesCommand.ExecuteAsync(null);
        Assert.Equal((false, false, false, ThemeModes.Light, ThemeModes.Light),
            (vm.WindowChrome.IsSettingsVisible, vm.Settings.IsUnsavedChangesVisible, vm.Settings.IsSettingsDirty,
             vm.Settings.Editor.Current.ThemeMode, Assert.IsType<LauncherSettings>(lastPreview).ThemeMode));
    }

    [Fact]
    public async Task ToggleAndSaveSettings_RespectDirtyState()
    {
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());
        vm.WindowChrome.IsSettingsVisible = true;
        Assert.False(vm.Settings.CanSaveSettings);
        Assert.False(vm.Settings.SaveSettingsCommand.CanExecute(null));

        vm.WindowChrome.ToggleSettingsCommand.Execute(null);
        Assert.False(vm.WindowChrome.IsSettingsVisible);
        Assert.False(vm.Settings.IsUnsavedChangesVisible);

        vm.WindowChrome.IsSettingsVisible = true;
        vm.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.System;
        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.True(vm.Settings.CanSaveSettings);
        Assert.True(vm.Settings.SaveSettingsCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenPersistenceFails_KeepsDirtyState()
    {
        var blockedRoot = Path.Combine(tempDir, "blocked-persistence-root");
        File.WriteAllText(blockedRoot, "not a directory");
        var saved = new SavedSettingsTestRig(TestDataRoot.ForDirectory(blockedRoot));
        var localizer = new LocalizationService();
        var toastService = new ToastService();
        var dialogs = new DialogsViewModel(LauncherProfiles.Cafe, localizer,
            new NoticeStateService(TestDataRoot.ForDirectory(Path.Combine(tempDir, "save-failure-notices.json"))),
            new SetupWizardViewModel(localizer, new GameInstallationPath(LauncherProfiles.BlueArchiveJapan), new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan), new LocalDiagnostics(), new StubFilePickerService()),
            new LocalDiagnostics());
        using var testLogger = new UnifiedLogger(tempDir);
        var updateService = new LauncherUpdateService(LauncherProfiles.Cafe, new StubRemoteHttpTransport());
        var options = new SettingsOptionsViewModel(localizer);
        var filePicker = new StubFilePickerService();
        using var gameRuntime = new SettingsGameRuntimeViewModel(
            saved.Editor, options, localizer,
            new GameRuntime([], new DefaultProcessLauncher(), TestGameProcessTracker.None(), new GameCompatibilityPaths(tempDir.DataRoot)),
            filePicker, new ProtonBuildDiscovery([]));
        using var settings = new SettingsViewModel(
            new SettingsCoreServices(
                saved.Writer,
                updateService,
                new LauncherUpdatePresenter(localizer, toastService, dialogs,
                    new LauncherSelfUpdateService(new LauncherUpdateDownloader(new StubRemoteHttpTransport()), new LauncherUpdateHostInfoProvider(),
                        new StubLauncherUpdateApplier(), TestDataRoot.ForDirectory(Path.Combine(tempDir, "update-root")), new LocalDiagnostics()), updateService),
                testLogger,
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan)),
            new SettingsFeatureChildren(
                options,
                new SettingsAppearanceViewModel(saved.Editor, new ThemeApplier()),
                gameRuntime),
            new SettingsPresentationServices(
                localizer,
                toastService,
                dialogs,
                new ErrorHandlingService(localizer, new LocalDiagnostics(testLogger), toastService),
                filePicker));
        ToastNotification? errorToast = null;
        toastService.ToastRaised += n => { if (n.Severity == ToastSeverity.Error) errorToast = n; };
        saved.Editor.ApplySnapshot(new LauncherSettings());
        saved.Editor.Current.Language = LauncherLanguages.Japanese;

        await settings.SaveSettingsCommand.ExecuteAsync(null);
        Assert.True(settings.IsSettingsDirty);
        Assert.True(settings.CanSaveSettings);
        Assert.NotNull(errorToast);
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenCustomThemeColorSelected_PersistsColor()
    {
        var saved = await SeedSettingsAsync();
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved);
        vm.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.Custom;
        vm.Settings.Appearance.SelectedCustomThemeColor = Color.FromArgb(0xFF, 0x33, 0x66, 0x99);
        await SaveSettingsAsync(vm);

        var settings = await saved.SettingsService.ReadAsync();
        Assert.Equal((ThemeColorModes.Custom, "#FF336699"), (settings.ThemeColorMode, settings.CustomThemeColor));
    }

    [Fact]
    public async Task SaveSettingsAsync_WhenWallpaperPaletteSelected_PersistsPaletteAndIndex()
    {
        var saved = await SeedSettingsAsync();
        using var vm = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()), saved);
        vm.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.Wallpaper;
        vm.Settings.Appearance.ThemeColorPaletteItems.Add(new ThemeColorPaletteItem { Index = 0, ColorHex = "#FFD82038", Brush = new SolidColorBrush(Color.FromRgb(0xD8, 0x20, 0x38)) });
        vm.Settings.Appearance.ThemeColorPaletteItems.Add(new ThemeColorPaletteItem { Index = 1, ColorHex = "#FF2050D8", Brush = new SolidColorBrush(Color.FromRgb(0x20, 0x50, 0xD8)) });
        vm.Settings.Appearance.SelectedThemeColorPaletteIndex = 1;
        await SaveSettingsAsync(vm);

        var settings = await saved.SettingsService.ReadAsync();
        Assert.Equal(ThemeColorModes.Wallpaper, settings.ThemeColorMode);
        Assert.Equal(["#FFD82038", "#FF2050D8"], settings.ThemeColorPalette);
        Assert.Equal(1, settings.SelectedThemeColorPaletteIndex);
    }

    [Fact]
    public async Task ToggleSettingsCommand_WhenWallpaperPaletteWasRefreshed_KeepsCurrentPalette()
    {
        var snapshot = CreateSnapshot();
        snapshot.Settings.ThemeColorMode = ThemeColorModes.Wallpaper;
        snapshot.Settings.ThemeColorPalette = ["#FF2050D8"];
        using var vm = await CreateViewModelAsync(new CountingCoreService(snapshot));
        await vm.InitializeAsync();
        vm.Settings.Appearance.ThemeColorPaletteItems.Clear();
        vm.Settings.Appearance.ThemeColorPaletteItems.Add(new ThemeColorPaletteItem { Index = 0, ColorHex = "#FFD82038", Brush = new SolidColorBrush(Color.FromRgb(0xD8, 0x20, 0x38)), IsSelected = true });
        vm.Settings.Appearance.SelectedThemeColorPaletteIndex = 0;
        vm.Settings.Editor.ApplySnapshot(vm.Settings.Editor.Current);
        Assert.Equal("#FFD82038", Assert.Single(vm.Settings.Appearance.ThemeColorPaletteItems).ColorHex);

        vm.WindowChrome.ToggleSettingsCommand.Execute(null);
        Assert.True(vm.WindowChrome.IsSettingsVisible);
        Assert.Equal("#FFD82038", Assert.Single(vm.Settings.Appearance.ThemeColorPaletteItems).ColorHex);
        Assert.Equal("#FF2050D8", Assert.Single(vm.Settings.Editor.Current.ThemeColorPalette));
        Assert.False(vm.Settings.IsSettingsDirty);
    }

    private static LocalInstallationState CopyLocalGameWithPath(LocalInstallationState source, string gamePath) => new()
    {
        Kind = source.Kind, GamePath = gamePath, ConfigPath = source.ConfigPath,
        ManifestPath = source.ManifestPath, GameConfig = source.GameConfig, Manifest = source.Manifest, Error = source.Error
    };

    private sealed class SettingsBackedCoreService(LauncherSettingsService settingsService, LauncherStatusSnapshot snapshot) : ILauncherStatusSnapshotService
    {
        public async Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
        {
            var settings = await settingsService.ReadAsync(cancellationToken);
            snapshot.Settings = settings;
            snapshot.LocalGame = CopyLocalGameWithPath(snapshot.LocalGame, settings.GamePath);
            return snapshot;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializeAsync_WhenEditingDuringRemoteLoad_ShowsSavedVideoUnlessAlreadyPreviewing(bool previewVideo)
    {
        var snapshot = CreateSnapshot();
        var path = tempDir.Sub("saved.mp4");
        await File.WriteAllBytesAsync(path, []);
        var draftPath = tempDir.Sub("draft.mp4");
        await File.WriteAllBytesAsync(draftPath, []);
        snapshot.Settings.BackgroundSource = BackgroundSources.Custom;
        snapshot.Settings.CustomBackgroundPath = path;
        snapshot.Settings.EnableHttp2 = false;
        using var saved = await SeedSettingsAsync(snapshot.Settings);
        var core = new BlockingSecondLoadCoreService(snapshot);
        // 让首次初始化恰好停在测试替身的阻塞调用。
        await core.LoadAsync();
        using var vm = await CreateViewModelAsync(core, saved);

        var pending = vm.InitializeAsync();
        await core.SecondLoadStarted.Task;
        try
        {
            Assert.True(vm.WindowChrome.ToggleSettingsCommand.CanExecute(null));
            vm.WindowChrome.ToggleSettingsCommand.Execute(null);
            vm.Settings.Editor.Current.EnableHttp2 = true;
            if (previewVideo)
            {
                vm.Settings.Editor.Current.CustomBackgroundPath = draftPath;
                await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(draftPath, vm.Background.BackgroundVideoPath);
            }
        }
        finally
        {
            core.ReleaseSecondLoad.TrySetResult();
            await pending;
        }

        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.Equal(previewVideo ? draftPath : path, vm.Background.BackgroundVideoPath);
        if (previewVideo)
        {
            await vm.WindowChrome.DiscardSettingsChangesCommand.ExecuteAsync(null);
        }
        else
        {
            vm.Settings.Editor.Current.EnableHttp2 = false;
            vm.WindowChrome.ToggleSettingsCommand.Execute(null);
        }

        Assert.False(vm.WindowChrome.IsSettingsVisible);
        Assert.Equal(path, vm.Background.BackgroundVideoPath);
    }

    [Fact]
    public async Task InitializeAsync_WhenFirstReadIsLocked_WaitsForReliableSettingsBeforeEnablingEdits()
    {
        var snapshot = CreateSnapshot();
        using var saved = new SavedSettingsTestRig(tempDir.DataRoot);
        await File.WriteAllTextAsync(saved.SettingsService.SettingsPath, """{"enableHttp2":false}""");
        using var vm = await CreateViewModelAsync(new SettingsBackedCoreService(saved.SettingsService, snapshot), saved);

        using (File.Open(saved.SettingsService.SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await vm.InitializeAsync();
        }

        Assert.False(vm.WindowChrome.ToggleSettingsCommand.CanExecute(null));
        vm.Settings.Editor.Current.ResourcePanelUid = "ABCDEFGH";
        await vm.Settings.SaveSettingsCommand.ExecuteAsync(null);
        Assert.False((await saved.SettingsService.ReadAsync()).EnableHttp2);

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.WindowChrome.ToggleSettingsCommand.CanExecute(null));
        Assert.False(vm.Settings.Editor.Current.EnableHttp2);
        Assert.False(vm.Settings.IsSettingsDirty);
    }

    [Fact]
    public async Task InitializeAsync_BeforeFirstLocalSnapshot_CannotOpenOrSavePlaceholderSettings()
    {
        var snapshot = CreateSnapshot();
        using var saved = new SavedSettingsTestRig(tempDir.DataRoot);
        // 模拟已有设置文件，但编辑器还未收到首次快照。
        await saved.SettingsService.SaveAsync(snapshot.Settings);
        using var vm = await CreateViewModelAsync(new SettingsBackedCoreService(saved.SettingsService, snapshot), saved);

        var toggle = vm.WindowChrome.ToggleSettingsCommand;
        Assert.False(toggle.CanExecute(null));
        toggle.Execute(null);
        Assert.False(vm.WindowChrome.IsSettingsVisible);

        vm.Settings.Editor.Current.EnableHttp2 = false;
        Assert.False(vm.Settings.SaveSettingsCommand.CanExecute(null));
        await vm.Settings.SaveSettingsCommand.ExecuteAsync(null);
        var before = await saved.SettingsService.ReadAsync();
        Assert.Equal(snapshot.Settings.GamePath, before.GamePath);
        Assert.True(before.EnableHttp2);

        await vm.InitializeAsync();
        Assert.True(toggle.CanExecute(null));
        toggle.Execute(null);
        Assert.True(vm.WindowChrome.IsSettingsVisible);
        Assert.False(vm.Settings.IsSettingsDirty);
        Assert.Equal(before.GamePath, vm.Settings.Editor.Current.GamePath);
        Assert.True(vm.Settings.Editor.Current.EnableHttp2);

        vm.Settings.Editor.Current.EnableHttp2 = false;
        Assert.True(vm.Settings.SaveSettingsCommand.CanExecute(null));
        await SaveSettingsAsync(vm);
        var persisted = await saved.SettingsService.ReadAsync();
        Assert.False(persisted.EnableHttp2);
        Assert.Equal(before.GamePath, persisted.GamePath);
    }
}
