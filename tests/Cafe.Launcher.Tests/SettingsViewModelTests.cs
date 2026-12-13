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

/// <summary>
/// 更新检查的「服务→UI」粘合层回归：CheckForUpdatesCommand 决定错误 toast、
/// 已最新 toast、打开更新对话框三个分支及失败消息格式化。LauncherUpdateService
/// 与 DialogsViewModel 各自正确不等于组合正确——此处以脚本化传输 + 真实
/// ToastService/DialogsViewModel 断言最终用户可见行为。
/// </summary>
[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class SettingsViewModelTests : IDisposable
{
    /// <summary>
    /// 本类各静态装配辅助方法共用的临时父目录：xUnit 为每个测试方法新建实例，故它本身
    /// 就是每测试一个；每次装配再取一个子目录，保持「每个上下文一个独立数据根」的原语义。
    /// </summary>
    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose() => tempDir.Dispose();

    // 降级语义按 URI 区分两端点，常量与 LauncherUpdateServiceTests 一致。
    private static readonly Uri ProxyReleasesUri =
        new(new Uri(LauncherProfiles.Cafe.LauncherApiBaseUrl), LauncherProfiles.Cafe.LauncherReleasesPath);

    private static readonly Uri GitHubReleasesUri = new(LauncherProfiles.Cafe.GitHubReleasesApiUrl);

    private readonly ToastService toastService = new();
    private readonly List<ToastNotification> raisedToasts = [];

    public SettingsViewModelTests()
    {
        toastService.ToastRaised += raisedToasts.Add;
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenBothEndpointsFail_ShowsFriendlyNetworkAttribution()
    {
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(
            _ => new HttpRequestException("simulated update endpoint outage"));
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var toast = Assert.Single(raisedToasts);
        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            toast.Message,
            StringComparison.Ordinal);
        // 网络家族失败给友好归因：原文不进 toast（已在诊断日志中）。
        Assert.Contains(
            localizer.T(LocalizationKeys.ErrorNetworkUnavailable),
            toast.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("simulated update endpoint outage", toast.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNonNetworkFailure_ShowsErrorToastWithExceptionDetail()
    {
        // JsonException 会被更新检查转为失败结果，且不属于网络家族：
        // 原文保留在 toast 的「类型：消息」链里。
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(
            _ => new JsonException("simulated update payload corruption"));
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var toast = Assert.Single(raisedToasts);
        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            toast.Message,
            StringComparison.Ordinal);
        Assert.Contains("simulated update payload corruption", toast.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNoReleaseMetadata_ShowsErrorToastWithFailureMessage()
    {
        var localizer = new LocalizationService();
        var transport = new StubRemoteHttpTransport(_ => "[]");
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        // 无异常的失败走「操作消息：FailureMessage」拼接格式，而不是异常摘要。
        var toast = Assert.Single(raisedToasts);
        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Contains(
            localizer.T(LocalizationKeys.LauncherUpdateCheckFailed),
            toast.Message,
            StringComparison.Ordinal);
        Assert.Contains("No release metadata was returned.", toast.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenLatestMatchesCurrentVersion_ShowsUpToDateToast()
    {
        var localizer = new LocalizationService();
        var transport = CreateReleasesTransport(BuildInfo.LauncherVersion);
        using var settings = CreateSettingsViewModel(localizer, transport);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        var toast = Assert.Single(raisedToasts);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.Equal(
            localizer.F(LocalizationKeys.LauncherUpdateUpToDate, BuildInfo.LauncherVersion),
            toast.Message);
    }

    [Fact]
    public async Task CheckForUpdatesCommand_WhenNewerReleaseAvailable_OpensUpdateDialog()
    {
        var localizer = new LocalizationService();
        var dialogs = CreateDialogsViewModel();
        var transport = CreateReleasesTransport("9.9.9");
        using var settings = CreateSettingsViewModel(localizer, transport, dialogs);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        // 有更新时不弹 toast，唯一感知通道是更新对话框。
        Assert.Empty(raisedToasts);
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
            // The dialog and usable update action must exist before the supplementary request starts.
            Assert.True(dialogs.LauncherUpdate.IsVisible);
            Assert.True(dialogs.LauncherUpdate.IsReleaseNotesLoading);
            Assert.True(dialogs.LauncherUpdate.CanConfirm);
            return fail ? new HttpRequestException("notes unavailable") : "{\"releaseNotes\":\"## Loaded notes\"}";
        };
        using var settings = CreateSettingsViewModel(new LocalizationService(), transport, dialogs);

        await settings.CheckForUpdatesCommand.ExecuteAsync(null);

        Assert.Empty(raisedToasts);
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
        var options = new SettingsOptionsViewModel(localizer, new DiskSpaceService());
        var resolvedFilePicker = filePicker ?? new StubFilePickerService();
        return new(
            null!,
            localizer,
            toastService,
            updateService,
            new LauncherUpdatePresenter(
                localizer, toastService, dialogsViewModel, selfUpdateService, updateService, BuildInfo.Identity),
            dialogsViewModel,
            null!,
            new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
            options,
            new SettingsAppearanceViewModel(settingsEditor, new ThemeApplier()),
            new SettingsGameRuntimeViewModel(
                settingsEditor, options, localizer, new StubGameRuntime(), resolvedFilePicker, new ProtonBuildDiscovery([])),
            new RecordingErrorHandlingService(),
            resolvedFilePicker);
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

    private sealed class StubGameRuntime : IGameRuntime
    {
        public Task<GameRuntimeLaunchResult> LaunchAsync(
            GameLaunchRequest request,
            GameRuntimeConfiguration configuration,
            System.Threading.CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("StubGameRuntime never launches games.");

        public Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(
            GameRuntimeConfiguration configuration,
            System.Threading.CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GameRuntimeStatusEntry>>([]);
    }
}
