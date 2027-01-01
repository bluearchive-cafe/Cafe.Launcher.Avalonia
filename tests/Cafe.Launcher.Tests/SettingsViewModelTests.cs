using System.Text.Json;
using Cafe.Launcher.Constants;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

/// <summary>真实更新服务与关于页状态、版本标记及更新对话框的协作。</summary>
[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class SettingsViewModelTests : IDisposable
{
    /// <summary>真实更新服务与关于页状态、版本标记及更新对话框的协作。</summary>
    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose() => tempDir.Dispose();

    // 降级语义按 URI 区分两端点，常量与 LauncherUpdateServiceTests 一致。
    private static readonly Uri ProxyReleasesUri =
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.LauncherReleasesPath);

    private static readonly Uri GitHubReleasesUri = new(LauncherProfiles.Cafe.GitHubReleasesApiUrl);

    private readonly SnackbarService snackbarService = new();
    private readonly List<SnackbarMessage> raisedSnackbars = [];

    public SettingsViewModelTests()
    {
        snackbarService.MessageEnqueued += raisedSnackbars.Add;
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenBothEndpointsFail_ShowsFriendlyNetworkAttribution()
    {
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(
            _ => new HttpRequestException("simulated update endpoint outage"));
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var snackbar = Assert.Single(raisedSnackbars);
        Assert.Equal(MessageSeverity.Error, snackbar.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            snackbar.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            localizer.T(LocalizationKeys.ErrorNetworkUnavailable),
            snackbar.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("simulated update endpoint outage", snackbar.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNonNetworkFailure_ShowsErrorSnackbarWithoutExceptionDetail()
    {
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(
            _ => new JsonException("simulated update payload corruption"));
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var snackbar = Assert.Single(raisedSnackbars);
        Assert.Equal(MessageSeverity.Error, snackbar.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            snackbar.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("simulated update payload corruption", snackbar.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNoReleaseMetadata_ShowsErrorSnackbarWithFailureMessage()
    {
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(_ => "[]");
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var snackbar = Assert.Single(raisedSnackbars);
        Assert.Equal(MessageSeverity.Error, snackbar.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            snackbar.Message,
            StringComparison.Ordinal);
        Assert.Contains("No release metadata was returned.", snackbar.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenLatestMatchesCurrentVersion_ShowsUpToDateSnackbar()
    {
        var localizer = new LocalizationService();
        var transport = CreateReleasesTransport(BuildInfo.LauncherVersion);
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var snackbar = Assert.Single(raisedSnackbars);
        Assert.Equal(MessageSeverity.Success, snackbar.Severity);
        Assert.Equal(
            localizer.F(LocalizationKeys.LauncherUpdateUpToDate, BuildInfo.LauncherVersion),
            snackbar.Message);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNewerReleaseAvailable_OpensUpdateDialog()
    {
        var localizer = new LocalizationService();
        var dialogs = CreateDialogsViewModel();
        var transport = CreateReleasesTransport("9.9.9");
        using var settings = CreateSettingsViewModel(localizer, transport, dialogs);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Empty(raisedSnackbars);
        Assert.True(dialogs.LauncherUpdate.IsVisible);
        Assert.Equal("9.9.9", dialogs.LauncherUpdate.Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckForUpdatesCommand_WhenNotesNeedLoading_ShowsDialogAndPreservesUpdateOnFailure(bool fail)
    {
        var dialogs = CreateDialogsViewModel();
        var transport = CreateReleasesTransport("9.9.9");
        var respond = transport.Responder;
        transport.Responder = uri =>
        {
            if (uri == ProxyReleasesUri) return respond(uri);
            // 在发起补充请求之前，更新对话框和可用的更新操作必须已经就绪。
            Assert.True(dialogs.LauncherUpdate.IsVisible);
            Assert.True(dialogs.LauncherUpdate.IsReleaseNotesLoading);
            Assert.True(dialogs.LauncherUpdate.CanConfirm);
            return fail ? new HttpRequestException("notes unavailable") : "{\"releaseNotes\":\"## Loaded notes\"}";
        };
        using var settings = CreateSettingsViewModel(new LocalizationService(), transport, dialogs);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Empty(raisedSnackbars);
        Assert.Equal(fail, dialogs.LauncherUpdate.HasReleaseNotesFailed);
        Assert.False(dialogs.LauncherUpdate.IsReleaseNotesLoading);
        Assert.Equal(!fail, dialogs.LauncherUpdate.HasReleaseNotes);
        Assert.True(dialogs.LauncherUpdate.IsVisible);
        Assert.True(dialogs.LauncherUpdate.CanConfirm);
    }

    [Fact]
    public void GamePathDisplay_LongDraftPath_IsMiddleEllipsized()
    {
        // 设置页游戏路径行与向导复核行共用同一展示规则：长路径保首段与末两段。
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor);
        editor.Current.GamePath =
            @"E:\Repos\Cafe.Launcher\src\Cafe.Launcher\bin\Debug\YostarGames\BlueArchive_JP";

        Assert.Equal(
            PathMiddleEllipsis.MiddleEllipsize(editor.Current.GamePath),
            settings.GamePathDisplay);
        Assert.Contains(PathMiddleEllipsis.Ellipsis, settings.GamePathDisplay);
        Assert.EndsWith(@"YostarGames\BlueArchive_JP", settings.GamePathDisplay, StringComparison.Ordinal);
    }

    [Fact]
    public void GamePathDisplay_WhenDraftPathChanges_RaisesPropertyChanged()
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor);
        var changes = 0;
        settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.GamePathDisplay))
            {
                changes++;
            }
        };

        editor.Current.GamePath = @"D:\Games\YostarGames\BlueArchive_JP";

        // 编辑器对单次草稿改动同时抛 CurrentPropertyChanged 与 PropertyChanged(Current)，
        // 展示值会被重播（幂等）；此处只断言「已重算并通告」，不锁定重播次数。
        Assert.True(changes >= 1, "草稿路径变化未通告 GamePathDisplay。");
        Assert.Equal(@"D:\Games\YostarGames\BlueArchive_JP", settings.GamePathDisplay);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nonexistent-category")]
    public void SelectedCategory_WhenUnknownOrBlank_FallsBackToGeneral(string? input)
    {
        var localizer = new LocalizationService();
        using var settings = CreateSettingsViewModel(localizer, new StubRemoteHttpTransport());
        settings.SelectedCategory = SettingsCategoryCodes.Appearance;
        Assert.True(settings.IsAppearanceCategorySelected);

        settings.SelectedCategory = input!;

        Assert.Equal(SettingsCategoryCodes.General, settings.SelectedCategory);
        Assert.True(settings.IsGeneralCategorySelected);
        Assert.False(settings.IsAppearanceCategorySelected);
    }

    [Fact]
    public void HasGamePathChanges_WhenDraftEditedAndReverted_TogglesAndClears()
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        editor.ApplySnapshot(new LauncherSettings { GamePath = @"C:\Games\YostarGames\BlueArchive_JP" });
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor);

        Assert.False(settings.HasGamePathChanges);

        editor.Current.GamePath = @"D:\Games\YostarGames\BlueArchive_JP";
        Assert.True(settings.HasGamePathChanges);

        editor.Current.GamePath = @"C:\Games\YostarGames\BlueArchive_JP";
        Assert.False(settings.HasGamePathChanges);
    }

    [Fact]
    public void SaveSettingsCommand_WhenCleanOrSaving_CannotExecute()
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        editor.ApplySnapshot(new LauncherSettings { Language = LauncherLanguages.Auto });
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor);

        Assert.False(settings.SaveSettingsCommand.CanExecute(null));
        Assert.Equal(string.Empty, settings.SaveStatusText);

        editor.Current.Language = LauncherLanguages.Japanese;
        Assert.True(settings.SaveSettingsCommand.CanExecute(null));
        Assert.Equal(localizer.T(LocalizationKeys.UnsavedChanges), settings.SaveStatusText);

        settings.IsSaving = true;
        Assert.False(settings.SaveSettingsCommand.CanExecute(null));
        Assert.Equal(localizer.T(LocalizationKeys.SettingsSaving), settings.SaveStatusText);
        Assert.Equal(localizer.T(LocalizationKeys.SettingsSaving), settings.SaveButtonText);

        settings.IsSaving = false;
        Assert.True(settings.SaveSettingsCommand.CanExecute(null));

        editor.Current.Language = LauncherLanguages.Auto;
        Assert.False(settings.SaveSettingsCommand.CanExecute(null));
        Assert.Equal(string.Empty, settings.SaveStatusText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ChooseGamePathCommand_WhenFolderPickerReturnsBlankOrNull_PreservesDraft(string? picked)
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        var originalPath = @"C:\Games\YostarGames\BlueArchive_JP";
        editor.ApplySnapshot(new LauncherSettings { GamePath = originalPath });
        var filePicker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult(picked) };
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor,
            filePicker: filePicker);

        await settings.ChooseGamePathCommand.ExecuteAsync(null);

        Assert.Equal(originalPath, editor.Current.GamePath);
        Assert.False(settings.IsSettingsDirty);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ChooseBackgroundFolderCommand_WhenFolderPickerReturnsBlankOrNull_PreservesDraft(string? picked)
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        editor.ApplySnapshot(new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Bundled,
            CustomBackgroundPath = ""
        });
        var filePicker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult(picked) };
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor,
            filePicker: filePicker);

        await settings.ChooseBackgroundFolderCommand.ExecuteAsync(null);

        Assert.Equal(BackgroundSources.Bundled, editor.Current.BackgroundSource);
        Assert.Equal("", editor.Current.CustomBackgroundPath);
        Assert.False(settings.IsSettingsDirty);
    }

    [Fact]
    public void ClearBackgroundCommand_WhenCustomBackgroundSet_ResetsToBundledAndMarksDirty()
    {
        var localizer = new LocalizationService();
        var editor = new SettingsEditor();
        editor.ApplySnapshot(new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Custom,
            CustomBackgroundPath = @"C:\Wallpapers\bg.png"
        });
        using var settings = CreateSettingsViewModel(
            localizer,
            new StubRemoteHttpTransport(),
            editor: editor);

        settings.ClearBackgroundCommand.Execute(null);

        Assert.Equal(BackgroundSources.Bundled, editor.Current.BackgroundSource);
        Assert.Equal("", editor.Current.CustomBackgroundPath);
        Assert.True(settings.IsSettingsDirty);
    }

    [Fact]
    public async Task ChooseGamePath_RejectsAFileWithoutReplacingTheDraft_AndClearsAfterReselection()
    {
        var file = tempDir.Sub("file.txt");
        await File.WriteAllTextAsync(file, "test");
        var picker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult<string?>(file) };
        var localizer = new LocalizationService();
        using var vm = CreateSettingsViewModel(localizer, new StubRemoteHttpTransport(), filePicker: picker);
        vm.Editor.ApplySnapshot(new LauncherSettings { GamePath = tempDir.Path });

        await vm.ChooseGamePathCommand.ExecuteAsync(null);
        Assert.Equal(localizer.T(LocalizationKeys.GamePathUpdateFailed), vm.GamePathError);
        Assert.Equal(tempDir.Path, vm.Editor.Current.GamePath);
        Assert.False(vm.IsSettingsDirty);

        picker.FolderPicker = (_, _) => Task.FromResult<string?>(tempDir.Path);
        await vm.ChooseGamePathCommand.ExecuteAsync(null);
        Assert.Null(vm.GamePathError);
    }

    [Fact]
    public async Task PickerFailures_StayWithTheirFieldsAndClearIndependentlyOnRecovery()
    {
        var picker = new StubFilePickerService
        {
            FolderPicker = (_, _) => throw new IOException("folder error"),
            BackgroundFilePicker = (_, _) => throw new IOException("image error")
        };
        var localizer = new LocalizationService();
        using var vm = CreateSettingsViewModel(localizer, new StubRemoteHttpTransport(), filePicker: picker);
        vm.Editor.ApplySnapshot(new LauncherSettings());
        var runtime = vm.GameRuntime;
        await vm.ChooseBackgroundFileCommand.ExecuteAsync(null);
        await vm.ChooseGamePathCommand.ExecuteAsync(null);
        await runtime.ChoosePrefixPathCommand.ExecuteAsync(null);
        await runtime.ChooseProtonPathCommand.ExecuteAsync(null);
        Assert.True(vm.BackgroundPickerFailed);
        Assert.Equal(localizer.T(LocalizationKeys.GamePathUpdateFailed), vm.GamePathError);
        Assert.True(runtime.PrefixPickerFailed);
        Assert.True(runtime.ProtonPickerFailed);
        Assert.False(vm.IsSettingsDirty);

        picker.FolderPicker = (_, _) => Task.FromResult<string?>(tempDir.Path);
        await vm.ChooseBackgroundFolderCommand.ExecuteAsync(null);
        Assert.False(vm.BackgroundPickerFailed);
        Assert.NotNull(vm.GamePathError);
        await vm.ChooseGamePathCommand.ExecuteAsync(null);
        Assert.Null(vm.GamePathError);
        await runtime.ChooseProtonPathCommand.ExecuteAsync(null);
        Assert.False(runtime.ProtonPickerFailed);
        Assert.True(runtime.PrefixPickerFailed);
        vm.Editor.Current.GameRuntime.PrefixPath = tempDir.Path;
        Assert.False(runtime.PrefixPickerFailed);
    }

    private SettingsViewModel CreateSettingsViewModel(
        LocalizationService localizer,
        StubRemoteHttpTransport transport,
        DialogsViewModel? dialogs = null,
        SettingsEditor? editor = null,
        StubFilePickerService? filePicker = null)
    {
        var dialogsViewModel = dialogs ?? CreateDialogsViewModel();
        var selfUpdateService = new LauncherSelfUpdateService(
            new LauncherUpdateDownloader(new StubRemoteHttpTransport()),
            new LauncherUpdateHostInfoProvider(),
            new StubLauncherUpdateApplier(),
            TestDataRoot.ForDirectory(NextDataRoot()),
            new LocalDiagnostics());
        var updateService = new LauncherUpdateService(
            LauncherProfiles.Cafe, transport, buildIdentity: BuildInfo.Identity);
        var settingsEditor = editor ?? new SettingsEditor();
        var options = new SettingsOptionsViewModel(localizer);
        var resolvedFilePicker = filePicker ?? new StubFilePickerService();
        return new(
            new SettingsCoreServices(
                null!,
                updateService,
                new LauncherUpdatePresenter(
                    localizer, snackbarService, dialogsViewModel, selfUpdateService, updateService, BuildInfo.Identity),
                null!,
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan)),
            new SettingsFeatureChildren(
                options,
                new SettingsAppearanceViewModel(settingsEditor, new ThemeApplier()),
                new SettingsGameRuntimeViewModel(
                    settingsEditor, options, localizer, new StubGameRuntime(), resolvedFilePicker, new ProtonBuildDiscovery([]))),
            new SettingsPresentationServices(
                localizer,
                snackbarService,
                dialogsViewModel,
                new RecordingErrorDiagnostics(),
                resolvedFilePicker));
    }

    private string NextDataRoot() => tempDir.Sub(Guid.NewGuid().ToString("N"));

    private DialogsViewModel CreateDialogsViewModel()
    {
        return new DialogsViewModel(LauncherProfiles.Cafe, 
            new LocalizationService(),
            new NoticeStateService(TestDataRoot.ForDirectory(NextDataRoot())),
            new SetupWizardViewModel(
                new LocalizationService(),
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
                new LocalDiagnostics(),
                new StubFilePickerService()),
            new LocalDiagnostics(),
            action =>
            {
                action();
                return Task.CompletedTask;
            });
    }

    private static StubRemoteHttpTransport CreateReleasesTransport(string version) =>
        new(uri =>
        {
            if (uri == ProxyReleasesUri)
            {
                return $$"""
                [
                  {
                    "version": "{{version}}",
                    "files": [
                      {
                        "name": "Cafe.Launcher_v{{version}}.zip",
                        "url": "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v{{version}}/Cafe.Launcher_v{{version}}.zip",
                        "sha512": "abc",
                        "size": 100
                      }
                    ],
                    "releaseDate": "2026-06-15T00:00:00Z"
                  }
                ]
                """;
            }

            throw new InvalidOperationException($"Unexpected request URI: {uri}");
        });
}
