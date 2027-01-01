using System;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Services;

/// <summary>触发更新检查的入口，决定检查结果是否向用户呈现。</summary>
internal enum LauncherUpdateTrigger
{
    /// <summary>用户手动检查：失败、已是最新与有可用更新均会向用户报告。</summary>
    Manual,

    /// <summary>启动时自动检查：仅在有可用更新时提示；失败和已是最新保持静默。</summary>
    Startup
}

/// <summary>
/// 统一负责将更新检查结果转化为用户可见的提示或对话框。
/// </summary>
/// <remarks>
/// 启动检查的静默分支是产品契约（失败只进诊断日志，已最新不打扰），不是遗漏：
/// trigger 决定「是否呈现」，不只是措辞。启动 Snackbar 的动作复用本次结果开对话框，
/// 不重新检查——再次请求会让「有更新」的提示与随后的失败或「已最新」互相矛盾。
/// </remarks>
internal sealed class LauncherUpdatePresenter
{
    private readonly LocalizationService localizer;
    private readonly SnackbarService snackbarService;
    private readonly DialogsViewModel dialogs;
    private readonly ILauncherSelfUpdateService selfUpdateService;
    private readonly ILauncherUpdateService updateService;
    private readonly LauncherBuildIdentity? buildIdentity;

    public LauncherUpdatePresenter(
        LocalizationService localizer,
        SnackbarService snackbarService,
        DialogsViewModel dialogs,
        ILauncherSelfUpdateService selfUpdateService,
        ILauncherUpdateService updateService,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.localizer = localizer;
        this.snackbarService = snackbarService;
        this.dialogs = dialogs;
        this.selfUpdateService = selfUpdateService;
        this.updateService = updateService;
        this.buildIdentity = buildIdentity;
    }

    /// <summary>根据触发来源与检查结果决定显示 Snackbar、打开更新弹窗或静默忽略。</summary>
    public async Task PresentAsync(LauncherUpdateCheckResult result, LauncherUpdateTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!result.IsSuccessful)
        {
            if (trigger == LauncherUpdateTrigger.Manual)
            {
                snackbarService.Show(BuildFailureMessage(result), MessageSeverity.Error);
            }

            return;
        }

        if (!result.IsUpdateAvailable)
        {
            if (trigger == LauncherUpdateTrigger.Manual)
            {
                snackbarService.Show(
                    localizer.F(
                        LocalizationKeys.LauncherUpdateUpToDate,
                        buildIdentity?.LauncherVersion ?? ""),
                    MessageSeverity.Success);
            }

            return;
        }

        if (trigger == LauncherUpdateTrigger.Manual)
        {
            await ShowUpdateDialogAsync(result);
            return;
        }

        snackbarService.Show(
            localizer.F(LocalizationKeys.StartupUpdateAvailable, result.LatestVersion),
            MessageSeverity.Info,
            new SnackbarAction(
                localizer.T(LocalizationKeys.LauncherUpdateView),
                () =>
                {
                    // 弹窗先出现，说明正文随后加载；Snackbar 不等待网络请求。
                    _ = ShowUpdateDialogAsync(result);
                }));
    }

    private async Task ShowUpdateDialogAsync(LauncherUpdateCheckResult result)
    {
        dialogs.LauncherUpdate.Show(
            result.LatestVersion,
            result.Files,
            selfUpdateService.ResolveInAppAvailability(result.Files),
            result.ReleaseNotes);
        await dialogs.LauncherUpdate.LoadReleaseNotesAsync(updateService);
    }

    private string BuildFailureMessage(LauncherUpdateCheckResult result)
    {
        var operationMessage = localizer.T(LocalizationKeys.LauncherUpdateCheckFailed);
        if (result.FailureException is not null)
        {
            return ErrorDiagnostics.UserMessage(
                localizer,
                LocalizationKeys.LauncherUpdateCheckFailed,
                result.FailureException);
        }

        return string.IsNullOrWhiteSpace(result.FailureMessage)
            ? operationMessage
            : $"{operationMessage}：{result.FailureMessage}";
    }
}
