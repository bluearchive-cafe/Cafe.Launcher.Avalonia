using System;
using System.IO;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class WindowChromeViewModel : ObservableObject
{
    private readonly LauncherProductProfile productProfile;
    private readonly YostarGameProfile gameProfile;
    private readonly LauncherDataRoot dataRoot;
    private readonly SettingsViewModel settings;
    private readonly DialogsViewModel dialogs;
    private readonly IGameOperationActivity operations;
    private readonly Action<string?> openExternalUrl;
    private readonly Action<string> openDirectory;

    [ObservableProperty]
    private bool isSettingsVisible;

    /// <summary>主窗口当前是否可见且未最小化，由窗口宿主同步。</summary>
    public bool IsWindowVisible { get; private set; }

    public void SetWindowVisible(bool isVisible) => IsWindowVisible = isVisible;

    public event Action? MinimizeRequested;
    public event Action? MinimizeToTrayRequested;
    public event Action? CloseRequested;
    public event Action? ShutdownRequested;
    public event Action? RestoreRequested;

    public WindowChromeViewModel(
        LauncherProductProfile productProfile,
        YostarGameProfile gameProfile,
        LauncherDataRoot dataRoot,
        SettingsViewModel settings,
        DialogsViewModel dialogs,
        IGameOperationActivity operations)
        : this(
            productProfile,
            gameProfile,
            dataRoot,
            settings,
            dialogs,
            operations,
            ExternalLinkService.Open,
            static path => ShellFolderOpener.OpenInFileManager(path))
    {
    }

    internal WindowChromeViewModel(
        LauncherProductProfile productProfile,
        YostarGameProfile gameProfile,
        LauncherDataRoot dataRoot,
        SettingsViewModel settings,
        DialogsViewModel dialogs,
        IGameOperationActivity operations,
        Action<string?> openExternalUrl,
        Action<string> openDirectory)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.productProfile = productProfile;
        this.gameProfile = gameProfile;
        this.dataRoot = dataRoot;
        this.settings = settings;
        this.dialogs = dialogs;
        this.operations = operations;
        this.openExternalUrl = openExternalUrl;
        this.openDirectory = openDirectory;
    }

    private bool CanToggleSettings => IsSettingsVisible || settings.Editor.HasSnapshot;

    [RelayCommand]
    private void OpenGameSettings()
    {
        if (!IsSettingsVisible) ToggleSettings();
        if (IsSettingsVisible) settings.SelectedCategory = SettingsCategoryCodes.Game;
    }

    [RelayCommand(CanExecute = nameof(CanToggleSettings))]
    private void ToggleSettings()
    {
        if (!CanToggleSettings || settings.IsSaving)
        {
            return;
        }

        if (IsSettingsVisible && settings.IsSettingsDirty)
        {
            settings.IsUnsavedChangesVisible = true;
            return;
        }

        IsSettingsVisible = !IsSettingsVisible;
        if (IsSettingsVisible)
        {
            settings.LoadFromSnapshot(settings.Editor.GetSavedSnapshot());
        }
    }

    [RelayCommand]
    private async Task DiscardSettingsChangesAsync()
    {
        await settings.DiscardChangesAsync();
        IsSettingsVisible = false;
    }

    [RelayCommand]
    private void KeepEditingSettings()
    {
        settings.KeepEditing();
    }

    [RelayCommand]
    private void Minimize()
    {
        MinimizeRequested?.Invoke();
    }

    [RelayCommand]
    private void ExecuteRestoreWindow()
    {
        RestoreRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenOfficialSite()
    {
        openExternalUrl(ResolveOfficialSiteUrl(
            settings.Editor.GetSavedSnapshot().PatchUrlGroup,
            productProfile.CafeWebsiteUrl,
            gameProfile.OfficialWebsiteUrl));
    }

    internal static string ResolveOfficialSiteUrl(
        string patchUrlGroup,
        string cafeWebsiteUrl,
        string officialGameWebsiteUrl) =>
        patchUrlGroup == PatchUrlGroups.Cafe
            ? cafeWebsiteUrl
            : officialGameWebsiteUrl;

    [RelayCommand]
    private void OpenAboutOfficialSite()
    {
        openExternalUrl(productProfile.CafeWebsiteUrl);
    }

    [RelayCommand]
    private void OpenGitHubRepository()
    {
        openExternalUrl(productProfile.GitHubReleaseRepositoryUrl);
    }

    [RelayCommand]
    private void OpenIssueTracker()
    {
        openExternalUrl(productProfile.IssueTrackerUrl);
    }

    [RelayCommand]
    private void OpenHelpDocs()
    {
        openExternalUrl(productProfile.HelpDocsUrl);
    }

    [RelayCommand]
    private void OpenTermsOfService()
    {
        openExternalUrl(productProfile.TermsOfServiceUrl);
    }

    [RelayCommand]
    private void OpenPrivacyPolicy()
    {
        openExternalUrl(productProfile.PrivacyPolicyUrl);
    }

    [RelayCommand]
    private void OpenDefaultBackgroundArtwork()
    {
        openExternalUrl(productProfile.DefaultBackgroundArtworkUrl);
    }

    [RelayCommand]
    private void OpenDecemberEighthBackgroundArtwork()
    {
        openExternalUrl(productProfile.DecemberEighthBackgroundArtworkUrl);
    }

    [RelayCommand]
    private void OpenDataDirectory()
    {
        openDirectory(dataRoot.Root);
    }

    [RelayCommand]
    public void OpenExternalUrl(string? url)
    {
        openExternalUrl(url);
    }

    [RelayCommand]
    private void Close()
    {
        if (operations.IsUninstallExecuting)
        {
            return;
        }

        var saved = settings.Editor.GetSavedSnapshot();
        if (settings.Editor.HasSnapshot && !saved.CloseBehaviorConfirmed)
        {
            dialogs.ShowCloseBehaviorPrompt(saved.CloseBehavior);
            return;
        }

        if (operations.IsDownloadRunning
            && !string.Equals(saved.CloseBehavior, CloseBehaviors.Minimize, StringComparison.Ordinal))
        {
            dialogs.ShowDownloadRunningCloseConfirm();
            return;
        }

        CloseRequested?.Invoke();
    }

    /// <summary>执行首次关闭窗口对话框中用户选定的动作。</summary>
    public void ApplyCloseBehaviorChoice(string closeBehavior)
    {
        if (operations.IsUninstallExecuting)
        {
            return;
        }

        if (string.Equals(closeBehavior, CloseBehaviors.Minimize, StringComparison.Ordinal))
        {
            MinimizeToTrayRequested?.Invoke();
            return;
        }

        if (operations.IsDownloadRunning)
        {
            dialogs.ShowDownloadRunningCloseConfirm();
            return;
        }

        ShutdownRequested?.Invoke();
    }

    public Task CloseAfterStoppingDownload()
    {
        operations.StopOperation(GameOperationStopIntent.UserStop);
        ShutdownRequested?.Invoke();
        return Task.CompletedTask;
    }

    public void RequestShutdown()
    {
        if (!operations.IsUninstallExecuting)
        {
            ShutdownRequested?.Invoke();
        }
    }
}
