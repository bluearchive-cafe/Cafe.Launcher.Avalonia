using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 跨功能接线的唯一归属：呈现族之间的订阅、启动模块接线与模态注册收进一张表，
/// 由一对 <see cref="Wire"/>/<see cref="Unwire"/> 按登记逆序装卸。
/// 需要壳状态或写入方的动作经 <see cref="ShellWiringActions"/> 传入，避免接线模块
/// 反向依赖 <see cref="ShellLifecycle"/>；生命周期动词仍留在壳协调者。
/// </summary>
internal sealed class ShellPresentationWiring : IDisposable
{
    private readonly ShellPresentationFamily family;
    private readonly ISavedSettingsFollowThrough followThrough;
    private readonly ShellStartup startup;
    private readonly LocalizationService localizer;
    private readonly ShellWiringActions actions;
    private readonly ModalRegistrar modalRegistrar;
    private readonly IReadOnlyList<ModalRegistration> modalRegistrations;

    /// <summary>
    /// 退订记录表：每条接线经 <see cref="Attach"/> 配对登记，<see cref="Unwire"/> 逆序执行后清空，
    /// 订阅与退订只维护这一份清单。
    /// </summary>
    private readonly List<Action> detachers = [];
    private bool isWired;

    public ShellPresentationWiring(
        ShellPresentationFamily family,
        ISavedSettingsFollowThrough followThrough,
        ShellStartup startup,
        LocalizationService localizer,
        ShellWiringActions actions)
    {
        this.family = family;
        this.followThrough = followThrough;
        this.startup = startup;
        this.localizer = localizer;
        this.actions = actions;
        modalRegistrar = new ModalRegistrar(family.ModalHost);
        modalRegistrations = ShellModalCatalog.Create(family);

        // 语言变化时的刷新名单：呈现族中实现 ILanguageAwarePresentation 的成员按固定顺序扇出刷新，
        // 向导经由其宿主 DialogsViewModel 一并刷新。
        family.Shell.LanguageAwarePresentations =
        [
            family.Settings,
            family.ResourcePanel,
            family.RemoteContent,
            family.Dialogs,
            family.Operations,
            family.LogViewer,
            family.LogExport,
            family.Tools
        ];
    }

    /// <summary>
    /// 为当前壳层生命周期一次性订阅跨功能事件；登记顺序即 <see cref="Unwire"/> 的逆序拆卸顺序。
    /// </summary>
    public void Wire()
    {
        if (isWired) return;
        isWired = true;

        var settings = family.Settings;
        var dialogs = family.Dialogs;
        var operations = family.Operations;

        Attach(
            () => settings.Appearance.GetBackgroundBitmapAsync = family.Background.GetBackgroundBitmapAsync,
            () => settings.Appearance.GetBackgroundBitmapAsync = null);
        Attach(
            () => settings.PreviewAppearanceAsync = actions.PreviewAppearanceAsync,
            () => settings.PreviewAppearanceAsync = null);
        Attach(
            () => settings.SavedSettingsFollowThrough = followThrough,
            () => settings.SavedSettingsFollowThrough = null);

        Attach(
            () => family.ResourcePanel.ResourcePanelSourceConfirmRequested += ShowResourcePanelSourceConfirmDialog,
            () => family.ResourcePanel.ResourcePanelSourceConfirmRequested -= ShowResourcePanelSourceConfirmDialog);
        Attach(
            () => dialogs.ResourcePanelSourceConfirm.Confirmed += actions.SwitchResourcePanelSourceAsync,
            () => dialogs.ResourcePanelSourceConfirm.Confirmed -= actions.SwitchResourcePanelSourceAsync);

        Attach(
            () => operations.PickInstallPathAsync = settings.PickInstallationDraftAsync,
            () => operations.PickInstallPathAsync = null);
        Attach(
            () => operations.CommitInstallPathAsync = settings.CommitInstallationPathAsync,
            () => operations.CommitInstallPathAsync = null);
        Attach(
            () => operations.RefreshRequested += actions.RefreshForOperationsAsync,
            () => operations.RefreshRequested -= actions.RefreshForOperationsAsync);
        Attach(
            () => operations.OpenLogViewerRequested += OpenLogViewerAsync,
            () => operations.OpenLogViewerRequested -= OpenLogViewerAsync);
        Attach(
            () => operations.TaskSurfaceRequested += RevealTaskSurface,
            () => operations.TaskSurfaceRequested -= RevealTaskSurface);

        Attach(
            () => dialogs.DownloadRunningCloseConfirm.Confirmed += family.WindowChrome.CloseAfterStoppingDownload,
            () => dialogs.DownloadRunningCloseConfirm.Confirmed -= family.WindowChrome.CloseAfterStoppingDownload);
        Attach(
            () => dialogs.CloseBehaviorPrompt.Confirmed += actions.ConfirmCloseBehaviorAsync,
            () => dialogs.CloseBehaviorPrompt.Confirmed -= actions.ConfirmCloseBehaviorAsync);
        Attach(
            () => dialogs.CloseRequested += family.WindowChrome.RequestShutdown,
            () => dialogs.CloseRequested -= family.WindowChrome.RequestShutdown);
        Attach(
            () => dialogs.SetupWizard.AgreementExitRequested += family.WindowChrome.RequestShutdown,
            () => dialogs.SetupWizard.AgreementExitRequested -= family.WindowChrome.RequestShutdown);
        Attach(
            () => dialogs.SetupWizardOpening += ApplySetupWizardDefaultScheme,
            () => dialogs.SetupWizardOpening -= ApplySetupWizardDefaultScheme);
        Attach(
            () => dialogs.LauncherUpdate.OpenReleasePageRequested += OnUpdateAvailableConfirmed,
            () => dialogs.LauncherUpdate.OpenReleasePageRequested -= OnUpdateAvailableConfirmed);
        Attach(
            () => dialogs.Sponsor.OpenSponsorPageRequested += OnSponsorPageRequested,
            () => dialogs.Sponsor.OpenSponsorPageRequested -= OnSponsorPageRequested);
        Attach(
            () => family.Tools.SessionRecorded += OnGameSessionRecorded,
            () => family.Tools.SessionRecorded -= OnGameSessionRecorded);
        Attach(
            () => dialogs.LauncherUpdate.SelfUpdateStartRequested += actions.BeginSelfUpdate,
            () => dialogs.LauncherUpdate.SelfUpdateStartRequested -= actions.BeginSelfUpdate);
        Attach(
            () => dialogs.LauncherUpdate.ApplyRequested += actions.ApplyPendingUpdate,
            () => dialogs.LauncherUpdate.ApplyRequested -= actions.ApplyPendingUpdate);
        Attach(
            () => dialogs.LauncherUpdate.CancelRequested += actions.CancelUpdatePreparation,
            () => dialogs.LauncherUpdate.CancelRequested -= actions.CancelUpdatePreparation);
        Attach(
            () => dialogs.SettingsResetConfirm.Confirmed += actions.ResetSettingsFromSettingsPageAsync,
            () => dialogs.SettingsResetConfirm.Confirmed -= actions.ResetSettingsFromSettingsPageAsync);

        Attach(
            () => family.RemoteContent.OpenExternalUrlRequested = family.WindowChrome.OpenExternalUrl,
            () => family.RemoteContent.OpenExternalUrlRequested = null);

        startup.Wire();

        Attach(
            () => settings.Editor.PropertyChanged += OnEditorPropertyChanged,
            () => settings.Editor.PropertyChanged -= OnEditorPropertyChanged);
        Attach(
            () => settings.Editor.CurrentPropertyChanged += OnSettingPropertyChanged,
            () => settings.Editor.CurrentPropertyChanged -= OnSettingPropertyChanged);
        Attach(
            () => family.Shell.PropertyChanged += OnShellPropertyChanged,
            () => family.Shell.PropertyChanged -= OnShellPropertyChanged);

        foreach (var registration in modalRegistrations)
        {
            modalRegistrar.Register(registration);
        }
    }

    /// <summary>执行一条接线并登记其对应的退订动作，确保 <see cref="Unwire"/> 不会遗漏。</summary>
    private void Attach(Action attach, Action detach)
    {
        attach();
        detachers.Add(detach);
    }

    /// <summary>
    /// 移除由 <see cref="Wire"/> 建立的订阅，按登记逆序执行退订；
    /// 模态注册与 startup 接线不在记录表内，按同一逆序原则手工排在首尾。
    /// </summary>
    public void Unwire()
    {
        if (!isWired) return;
        isWired = false;

        modalRegistrar.Dispose();
        for (var i = detachers.Count - 1; i >= 0; i--)
        {
            detachers[i]();
        }

        detachers.Clear();
        startup.Unwire();
    }

    /// <summary>将 Escape 键分发给当前栈顶模态框，并返回是否有模态框消费了该操作。</summary>
    public bool TryDispatchEscape()
    {
        var top = family.ModalHost.Top;
        return top is not null && modalRegistrar.TryDispatchEscape(top.Kind);
    }

    public void Dispose() => Unwire();

    private void ShowResourcePanelSourceConfirmDialog() =>
        family.Dialogs.ResourcePanelSourceConfirm.Show(localizer.T(LocalizationKeys.ResourcePanelCafeOnlyMessage));

    private void ApplySetupWizardDefaultScheme() =>
        family.Settings.Appearance.ApplyDefaultScheme();

    private void RevealTaskSurface()
    {
        // 导航通过普通浮层各自的关闭命令将其收起；草稿确认、执行中的卸载或其他待决策弹窗保持原位，等待用户处理。
        while (family.ModalHost.Top is { } top && top.Kind is ModalKind.Settings or ModalKind.ResourcePanel
            or ModalKind.LogViewer or ModalKind.LogExport or ModalKind.PlayTimeReport or ModalKind.EventCalendar)
        {
            // 资源面板的 Escape 可能只返回资源列表；切换到任务时需要请求关闭整个面板。
            if (top.Kind == ModalKind.ResourcePanel)
                family.ResourcePanel.CloseResourcePanelCommand.Execute(null);
            else if (!modalRegistrar.TryDispatchEscape(top.Kind))
                break;
            if (ReferenceEquals(top, family.ModalHost.Top)) break;
        }
    }

    private Task OpenLogViewerAsync() => family.LogViewer.OpenCommand.ExecuteAsync(null);

    private void OnUpdateAvailableConfirmed(string url) => family.WindowChrome.OpenExternalUrl(url);

    private void OnSponsorPageRequested(string url) => family.WindowChrome.OpenExternalUrl(url);

    private void OnGameSessionRecorded(ActivityData activity) =>
        _ = family.Dialogs.Sponsor.TryAutoPromptAsync(activity, CanShowSponsorAutoPrompt);

    private bool CanShowSponsorAutoPrompt() =>
        family.WindowChrome.IsWindowVisible
        && family.ModalHost.Top is null
        && !family.Operations.IsDownloadRunning
        && !family.Operations.IsUninstallExecuting
        && !family.Shell.IsBusy;

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsEditor.HasSnapshot))
        {
            family.WindowChrome.ToggleSettingsCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnSettingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherSettings.StatusDetailMode))
        {
            actions.StatusDetailModeChanged();
        }
    }

    private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsDecemberEighthEasterEggActive))
        {
            actions.DecemberEighthEasterEggChanged();
        }
    }
}
