using System;
using System.Threading.Tasks;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Services;

internal enum LauncherUpdateTrigger { Manual, Startup }

/// <summary>标题栏和关于页共享最后一次有效结果。检查按发起顺序编号，防止晚到的旧通道结果覆盖新状态。</summary>
internal sealed partial class LauncherUpdatePresenter(
    LocalizationService localizer, DialogsViewModel dialogs, ILauncherSelfUpdateService selfUpdateService,
    ILauncherUpdateService updateService, LauncherBuildIdentity? buildIdentity = null) : ObservableObject
{
    private LauncherUpdateCheckResult? available;
    private string? savedChannel;
    private long generation;
    private bool upToDate;
    [ObservableProperty] private string? checkError;

    public bool HasUpdate => available is not null;
    public string BadgeText => available is null ? "" : localizer.F(LocalizationKeys.UpdateBadge,
        available.LatestVersion.TrimStart('v', 'V'));
    public string? StatusText => upToDate ? localizer.F(LocalizationKeys.LauncherUpdateUpToDate,
        buildIdentity?.LauncherVersion ?? "") : null;

    public void SetSavedChannel(string channel)
    {
        if (channel == savedChannel) return;
        savedChannel = channel;
        generation++;
        available = null;
        upToDate = false;
        CheckError = null;
        RefreshText();
    }

    public void RefreshText()
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(StatusText));
    }

    public long BeginCheck(string channel, LauncherUpdateTrigger trigger = LauncherUpdateTrigger.Manual)
    {
        SetSavedChannel(channel);
        if (trigger == LauncherUpdateTrigger.Manual)
        {
            // 按钮显示检查中；上一次发现的版本仍可通过标记访问。
            CheckError = null;
            upToDate = false;
            OnPropertyChanged(nameof(StatusText));
        }
        return ++generation;
    }

    public void ReportFailure(Exception? exception, long request)
    {
        if (request != generation) return;
        upToDate = false;
        OnPropertyChanged(nameof(StatusText));
        CheckError = ErrorDiagnostics.UserMessage(localizer, LocalizationKeys.LauncherUpdateCheckFailed, exception);
    }

    public async Task PresentAsync(LauncherUpdateCheckResult result, LauncherUpdateTrigger trigger, long? request = null)
    {
        if (request.HasValue && request != generation) return;
        if (!result.IsSuccessful)
        {
            if (trigger == LauncherUpdateTrigger.Manual) ReportFailure(result.FailureException, generation);
            return;
        }

        CheckError = null;
        available = result.IsUpdateAvailable ? result : null;
        upToDate = !HasUpdate && trigger == LauncherUpdateTrigger.Manual;
        RefreshText();
        if (HasUpdate && trigger == LauncherUpdateTrigger.Manual) await ViewUpdateAsync();
    }

    [RelayCommand]
    private async Task ViewUpdateAsync()
    {
        if (available is not { } result || dialogs.LauncherUpdate.IsVisible) return;
        dialogs.LauncherUpdate.Show(result.LatestVersion, result.Files,
            selfUpdateService.ResolveInAppAvailability(result.Files), result.ReleaseNotes);
        await dialogs.LauncherUpdate.LoadReleaseNotesAsync(updateService);
    }
}
