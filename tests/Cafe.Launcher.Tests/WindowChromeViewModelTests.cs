using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Composition;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class WindowChromeViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public void LegacyWindowDelegateProperties_AreRemoved()
    {
        var propertyNames = typeof(WindowChromeViewModel)
            .GetProperties(System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic)
            .Select(property => property.Name);

        Assert.DoesNotContain("GetSnapshot", propertyNames);
        Assert.DoesNotContain("MinimizeWindow", propertyNames);
        Assert.DoesNotContain("CloseWindow", propertyNames);
        Assert.DoesNotContain("RestoreWindow", propertyNames);
    }

    [Theory]
    [InlineData(PatchUrlGroups.Official, "https://bluearchive.jp/")]
    [InlineData(PatchUrlGroups.Cafe, "https://bluearchive.cafe/")]
    public void ResolveOfficialSiteUrl_UsesCurrentDownloadSource(
        string patchUrlGroup,
        string expectedUrl)
    {
        // 字面量对着档案核对：两条链接各自的归属（游戏官网 / 产品站点）是这次拆分的判据。
        Assert.Equal("https://bluearchive.jp/", LauncherProfiles.BlueArchiveJapan.OfficialWebsiteUrl);
        Assert.Equal("https://bluearchive.cafe/", LauncherProfiles.Cafe.CafeWebsiteUrl);
        Assert.Equal(
            expectedUrl,
            WindowChromeViewModel.ResolveOfficialSiteUrl(
                patchUrlGroup,
                LauncherProfiles.Cafe.CafeWebsiteUrl,
                LauncherProfiles.BlueArchiveJapan.OfficialWebsiteUrl));
    }

    [Fact]
    public void ToggleSettingsCommand_OpensSettingsAndLoadsSnapshot()
    {
        using var context = CreateContext();
        context.Settings.ApplyLauncherSettings(
            new LauncherSettings { Language = LauncherLanguages.Japanese });

        context.ViewModel.ToggleSettingsCommand.Execute(null);

        Assert.True(context.ViewModel.IsSettingsVisible);
        Assert.Equal(
            LauncherLanguages.Japanese,
            context.Settings.Editor.Current.Language);
    }

    [Fact]
    public void ToggleSettingsCommand_WhenDirty_ShowsUnsavedChangesInsteadOfClosing()
    {
        using var context = CreateContext();
        context.Settings.ApplyLauncherSettings(new LauncherSettings());
        context.ViewModel.ToggleSettingsCommand.Execute(null);
        context.Settings.Editor.Current.Language = LauncherLanguages.Japanese;

        context.ViewModel.ToggleSettingsCommand.Execute(null);

        Assert.True(context.ViewModel.IsSettingsVisible);
        Assert.True(context.Settings.IsUnsavedChangesVisible);
    }

    [Fact]
    public async Task DiscardSettingsChangesCommand_DiscardsAndClosesSettings()
    {
        using var context = CreateContext();
        context.Settings.ApplyLauncherSettings(new LauncherSettings());
        context.ViewModel.ToggleSettingsCommand.Execute(null);
        context.Settings.Editor.Current.Language = LauncherLanguages.Japanese;

        await context.ViewModel.DiscardSettingsChangesCommand.ExecuteAsync(null);

        Assert.False(context.ViewModel.IsSettingsVisible);
        Assert.False(context.Settings.IsSettingsDirty);
    }

    [Fact]
    public void MinimizeAndRestoreCommands_OnlyRaiseWindowDelegates()
    {
        using var context = CreateContext();
        var minimized = false;
        var restored = false;
        context.RemoteContent.Apply(
            new LauncherRemoteState
            {
                OperationsResource = new OperationsResourceResponse
                {
                    OperationsResourceOpen = true,
                    BannerLoop = true,
                    OperationsBannerList =
                    [
                        new OperationsBannerItem(),
                        new OperationsBannerItem()
                    ]
                }
            },
            new LauncherSettings(),
            CancellationToken.None);
        context.ViewModel.MinimizeRequested += () => minimized = true;
        context.ViewModel.RestoreRequested += () => restored = true;

        context.ViewModel.MinimizeCommand.Execute(null);

        Assert.True(minimized);
        Assert.True(context.RemoteContent.IsCarouselTimerRunning);

        context.ViewModel.ExecuteRestoreWindowCommand.Execute(null);

        Assert.True(restored);
        Assert.True(context.RemoteContent.IsCarouselTimerRunning);
    }

    [Fact]
    public void CloseCommand_WhenDownloadIsRunning_ShowsConfirmation()
    {
        using var context = CreateContext();
        context.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Exit,
            CloseBehaviorConfirmed = true
        });
        context.Backend.IsDownloadRunning = true;
        var closed = false;
        context.ViewModel.CloseRequested += () => closed = true;

        context.ViewModel.CloseCommand.Execute(null);

        Assert.True(context.Dialogs.DownloadRunningCloseConfirm.IsVisible);
        Assert.False(closed);
    }

    [Fact]
    public void CloseCommand_WhenNoDownloadIsRunning_ClosesWindow()
    {
        using var context = CreateContext();
        var closed = false;
        context.ViewModel.CloseRequested += () => closed = true;

        context.ViewModel.CloseCommand.Execute(null);

        Assert.True(closed);
    }

    [Fact]
    public void CloseCommand_WhenDownloadIsRunningAndCloseBehaviorIsMinimize_ClosesWithoutConfirm()
    {
        using var context = CreateContext();
        context.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = true
        });
        context.Backend.IsDownloadRunning = true;
        var closed = false;
        context.ViewModel.CloseRequested += () => closed = true;

        context.ViewModel.CloseCommand.Execute(null);

        Assert.False(context.Dialogs.DownloadRunningCloseConfirm.IsVisible);
        Assert.True(closed);
    }

    [Fact]
    public void CloseCommand_WhenCloseBehaviorNotConfirmed_ShowsPromptWithoutClosing()
    {
        using var context = CreateContext();
        context.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Exit,
            CloseBehaviorConfirmed = false
        });
        var closed = false;
        context.ViewModel.CloseRequested += () => closed = true;

        context.ViewModel.CloseCommand.Execute(null);

        Assert.True(context.Dialogs.CloseBehaviorPrompt.IsVisible);
        Assert.Equal(CloseBehaviors.Exit, context.Dialogs.CloseBehaviorPrompt.SelectedBehavior);
        Assert.True(context.Dialogs.CloseBehaviorPrompt.RememberChoice);
        Assert.False(closed);
    }

    [Fact]
    public void ApplyCloseBehaviorChoice_Minimize_RaisesMinimizeToTray()
    {
        using var context = CreateContext();
        var minimizedToTray = false;
        var shutdown = false;
        context.ViewModel.MinimizeToTrayRequested += () => minimizedToTray = true;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.ApplyCloseBehaviorChoice(CloseBehaviors.Minimize);

        Assert.True(minimizedToTray);
        Assert.False(shutdown);
    }

    [Fact]
    public void ApplyCloseBehaviorChoice_ExitWhenIdle_RaisesShutdown()
    {
        using var context = CreateContext();
        var minimizedToTray = false;
        var shutdown = false;
        context.ViewModel.MinimizeToTrayRequested += () => minimizedToTray = true;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.ApplyCloseBehaviorChoice(CloseBehaviors.Exit);

        Assert.False(minimizedToTray);
        Assert.True(shutdown);
    }

    [Fact]
    public void ApplyCloseBehaviorChoice_ExitWhenDownloadRunning_ShowsDownloadConfirm()
    {
        using var context = CreateContext();
        context.Backend.IsDownloadRunning = true;
        var shutdown = false;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.ApplyCloseBehaviorChoice(CloseBehaviors.Exit);

        Assert.True(context.Dialogs.DownloadRunningCloseConfirm.IsVisible);
        Assert.False(shutdown);
    }

    [Fact]
    public void ApplyCloseBehaviorChoice_WhenUninstallExecuting_DoesNothing()
    {
        using var context = CreateContext();
        context.Operations.Uninstall.Open(new LauncherStatusSnapshot());
        context.Operations.Uninstall.BeginExecution();
        var minimizedToTray = false;
        var shutdown = false;
        context.ViewModel.MinimizeToTrayRequested += () => minimizedToTray = true;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.ApplyCloseBehaviorChoice(CloseBehaviors.Minimize);
        context.ViewModel.ApplyCloseBehaviorChoice(CloseBehaviors.Exit);

        Assert.False(minimizedToTray);
        Assert.False(shutdown);
    }

    [Fact]
    public void CloseAfterStoppingDownload_ClearsPersistedStateAndRequestsShutdown()
    {
        using var context = CreateContext();
        var closed = false;
        var shutdown = false;
        context.ViewModel.CloseRequested += () => closed = true;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.CloseAfterStoppingDownload();

        Assert.Equal(DownloadStopReason.UserRequested, context.Backend.LastStopReason);
        Assert.False(closed);
        Assert.True(shutdown);
    }

    [Fact]
    public void ToggleSettingsCommand_WhenSettingsAreSaving_DoesNothing()
    {
        using var context = CreateContext();
        context.Settings.IsSaving = true;

        context.ViewModel.ToggleSettingsCommand.Execute(null);

        Assert.False(context.ViewModel.IsSettingsVisible);
    }

    [Fact]
    public void KeepEditingSettingsCommand_HidesUnsavedChangesPrompt()
    {
        using var context = CreateContext();
        context.Settings.IsUnsavedChangesVisible = true;

        context.ViewModel.KeepEditingSettingsCommand.Execute(null);

        Assert.False(context.Settings.IsUnsavedChangesVisible);
    }

    [Fact]
    public void ExternalActionCommands_ForwardExactTargets()
    {
        using var context = CreateContext();
        var openedUrls = new List<string?>();
        string? openedDirectory = null;
        var viewModel = new WindowChromeViewModel(LauncherProfiles.Cafe, LauncherProfiles.BlueArchiveJapan,  tempDir.DataRoot ,
            context.Settings,
            context.Dialogs,
            context.Operations,
            openedUrls.Add,
            path => openedDirectory = path);
        context.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            PatchUrlGroup = PatchUrlGroups.Cafe
        });

        viewModel.OpenOfficialSiteCommand.Execute(null);
        viewModel.OpenAboutOfficialSiteCommand.Execute(null);
        viewModel.OpenHelpDocsCommand.Execute(null);
        viewModel.OpenGitHubRepositoryCommand.Execute(null);
        viewModel.OpenTermsOfServiceCommand.Execute(null);
        viewModel.OpenPrivacyPolicyCommand.Execute(null);
        viewModel.OpenDefaultBackgroundArtworkCommand.Execute(null);
        viewModel.OpenDecemberEighthBackgroundArtworkCommand.Execute(null);
        viewModel.OpenExternalUrl("mailto:support@example.invalid");
        viewModel.OpenDataDirectoryCommand.Execute(null);

        Assert.Equal(LauncherProfiles.Cafe.CafeWebsiteUrl, openedUrls[0]);
        Assert.Equal(LauncherProfiles.Cafe.CafeWebsiteUrl, openedUrls[1]);
        Assert.Equal(LauncherProfiles.Cafe.HelpDocsUrl, openedUrls[2]);
        Assert.Equal(LauncherProfiles.Cafe.GitHubReleaseRepositoryUrl, openedUrls[3]);
        Assert.Equal(LauncherProfiles.Cafe.TermsOfServiceUrl, openedUrls[4]);
        Assert.Equal(LauncherProfiles.Cafe.PrivacyPolicyUrl, openedUrls[5]);
        Assert.Equal(LauncherProfiles.Cafe.DefaultBackgroundArtworkUrl, openedUrls[6]);
        Assert.Equal(LauncherProfiles.Cafe.DecemberEighthBackgroundArtworkUrl, openedUrls[7]);
        Assert.Equal("mailto:support@example.invalid", openedUrls[8]);
        Assert.Equal(tempDir.DataRoot.Root, openedDirectory);
    }

    [Fact]
    public void OpenDataDirectory_WhenShellOpenerIsMissing_DoesNotEscapeCommand()
    {
        using var context = CreateContext();
        var attempted = false;
        var viewModel = new WindowChromeViewModel(LauncherProfiles.Cafe, LauncherProfiles.BlueArchiveJapan,
            tempDir.DataRoot, context.Settings, context.Dialogs, context.Operations,
            _ => { }, path => ShellFolderOpener.OpenInFileManager(path, _ =>
            {
                attempted = true;
                throw new System.ComponentModel.Win32Exception(2);
            }));

        viewModel.OpenDataDirectoryCommand.Execute(null);

        Assert.True(attempted);
    }

    [Fact]
    public void ToggleSettingsCommand_WhenSettingsOpenAndSaving_DoesNotCloseOrPrompt()
    {
        using var context = CreateContext();
        context.Settings.ApplyLauncherSettings(new LauncherSettings());
        context.ViewModel.ToggleSettingsCommand.Execute(null);
        context.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        context.Settings.IsSaving = true;

        context.ViewModel.ToggleSettingsCommand.Execute(null);

        Assert.True(context.ViewModel.IsSettingsVisible);
        Assert.False(context.Settings.IsUnsavedChangesVisible);
    }

    [Fact]
    public void CloseAndShutdownRequests_WhenUninstallIsExecuting_RefuseWithoutRaisingEvents()
    {
        using var context = CreateContext();
        context.Settings.Editor.ApplySnapshot(new LauncherSettings { CloseBehavior = CloseBehaviors.Exit });
        context.Backend.IsDownloadRunning = true;
        context.Operations.Uninstall.Open(new LauncherStatusSnapshot());
        context.Operations.Uninstall.BeginExecution();
        var closed = false;
        var shutdown = false;
        context.ViewModel.CloseRequested += () => closed = true;
        context.ViewModel.ShutdownRequested += () => shutdown = true;

        context.ViewModel.CloseCommand.Execute(null);
        context.ViewModel.RequestShutdown();

        Assert.False(closed);
        Assert.False(shutdown);
        Assert.False(context.Dialogs.DownloadRunningCloseConfirm.IsVisible);
    }

    [Fact]
    public void ExecuteRestoreWindow_WhenNoBannerItems_RestoresWithoutStartingCarousel()
    {
        using var context = CreateContext();
        var restored = false;
        context.ViewModel.RestoreRequested += () => restored = true;

        context.ViewModel.ExecuteRestoreWindowCommand.Execute(null);

        Assert.True(restored);
        Assert.False(context.RemoteContent.IsCarouselTimerRunning);
    }

    [Fact]
    public void ExecuteRestoreWindow_WhenMotionReduced_DoesNotStartCarousel()
    {
        using var context = CreateContext();
        context.RemoteContent.Apply(
            new LauncherRemoteState
            {
                OperationsResource = new OperationsResourceResponse
                {
                    OperationsResourceOpen = true,
                    BannerLoop = true,
                    OperationsBannerList = [new(), new()]
                }
            },
            new LauncherSettings(),
            CancellationToken.None);
        context.RemoteContent.ApplyMotionPreference(true);

        context.ViewModel.ExecuteRestoreWindowCommand.Execute(null);

        Assert.False(context.RemoteContent.IsCarouselTimerRunning);
    }

    private TestContext CreateContext()
    {
        var services = new ServiceCollection();
        var logger = new UnifiedLogger(Path.Combine(tempDir, "logs"));
        services.AddLauncherServices(logger);
        services.AddSingleton(new PresentationEnvironment
        {
            CreateCarouselTimer = static () => new ManualCarouselTimer()
        });
        var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<SettingsViewModel>();
        var remoteContent = provider.GetRequiredService<RemoteContentViewModel>();
        var dialogs = provider.GetRequiredService<DialogsViewModel>();
        var backend = new StubGameOperationExecutor();
        var operations = new GameOperationsViewModel(
            new GameOperationBackends(backend, new TestGameShortcutService(), new FakeGameSessionMonitor()),
            new GameOperationPresentationServices(
                provider.GetRequiredService<LocalizationService>(),
                provider.GetRequiredService<ToastService>(),
                provider.GetRequiredService<LocalDiagnostics>(),
                provider.GetRequiredService<ShellViewModel>(),
                dialogs,
                provider.GetRequiredService<IErrorHandlingService>(),
                DelayAsync: _ => Task.CompletedTask));
        var viewModel = new WindowChromeViewModel(LauncherProfiles.Cafe, LauncherProfiles.BlueArchiveJapan,  tempDir.DataRoot ,
            settings,
            dialogs,
            operations);
        return new TestContext(
            viewModel,
            settings,
            remoteContent,
            dialogs,
            operations,
            backend,
            provider,
            logger);
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }

    private sealed record TestContext(
        WindowChromeViewModel ViewModel,
        SettingsViewModel Settings,
        RemoteContentViewModel RemoteContent,
        DialogsViewModel Dialogs,
        GameOperationsViewModel Operations,
        StubGameOperationExecutor Backend,
        ServiceProvider Provider,
        UnifiedLogger Logger) : IDisposable
    {
        public void Dispose()
        {
            Provider.Dispose();
            Logger.Dispose();
        }
    }
}
