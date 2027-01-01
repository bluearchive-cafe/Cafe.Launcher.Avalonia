using Cafe.Launcher.UI.Models;
using System;
using System.Threading.Tasks;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 壳层设置写入协调器：负责资源面板切换下载源、设置页恢复默认配置及向导落盘写入，
/// 让 <see cref="ShellLifecycle"/> 不再直接持有设置写入、提示与构建标识依赖。
/// </summary>
internal sealed class ShellSettingsCoordinator
{
    private readonly ISavedSettingsWriter savedSettingsWriter;
    private readonly ShellViewModel shell;
    private readonly ResourcePanelViewModel resourcePanel;
    private readonly SnackbarService snackbarService;
    private readonly LocalizationService localizer;
    private readonly IErrorDiagnostics errorHandling;
    private readonly LauncherBuildIdentity? buildIdentity;

    public ShellSettingsCoordinator(
        ISavedSettingsWriter savedSettingsWriter,
        ResourcePanelViewModel resourcePanel,
        ShellViewModel shell,
        SnackbarService snackbarService,
        LocalizationService localizer,
        IErrorDiagnostics errorHandling,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.savedSettingsWriter = savedSettingsWriter;
        this.resourcePanel = resourcePanel;
        this.shell = shell;
        this.snackbarService = snackbarService;
        this.localizer = localizer;
        this.errorHandling = errorHandling;
        this.buildIdentity = buildIdentity;
    }

    /// <summary>使用新的完整配置快照替换已持久化的设置。</summary>
    public Task<LauncherSettings> ReplaceAsync(LauncherSettings newSettings) =>
        savedSettingsWriter.ReplaceAsync(newSettings);

    /// <summary>在用户确认后切换资源面板下载源并打开资源面板。</summary>
    public async Task SwitchSourceThenOpenPanelAsync(Func<LauncherSettings, Task> onSettingsSavedAsync)
    {
        try
        {
            var savedSettings = await savedSettingsWriter.UpdateAsync(
                settings => settings.PatchUrlGroup = PatchUrlGroups.Cafe);

            await onSettingsSavedAsync(savedSettings);
            shell.PreferenceError = null;
            await resourcePanel.OpenPanelDirectlyAsync();
        }
        catch (Exception exception)
        {
            shell.PreferenceError = localizer.T(LocalizationKeys.SettingsSaveFailed);
            await errorHandling.RecordAsync("Resource panel source switch failed.", exception);
        }
    }

    /// <summary>恢复默认设置，同时保留用户已同意的协议版本号。</summary>
    public async Task ResetSettingsFromSettingsPageAsync(Func<LauncherSettings, Task> onSettingsSavedAsync)
    {
        var savedSettings = await savedSettingsWriter.ReplaceAsync(settings =>
        {
            var defaults = LauncherSettings.CreateDefaults(buildIdentity);
            // 恢复偏好不等于撤销同意：保留已落盘的协议版本，避免下次启动无端重新征询。
            defaults.AcceptedAgreementVersion = settings.AcceptedAgreementVersion;
            return defaults;
        });
        await onSettingsSavedAsync(savedSettings);
        snackbarService.Show(localizer.T(LocalizationKeys.SettingsReset), MessageSeverity.Success, key: "settings");
    }

    /// <summary>保存首次关闭弹窗中选择的关闭行为并标记为已确认。</summary>
    public async Task SaveCloseBehaviorAsync(string closeBehavior)
    {
        try
        {
            await savedSettingsWriter.UpdateAsync(settings =>
            {
                settings.CloseBehavior = closeBehavior;
                settings.CloseBehaviorConfirmed = true;
            });
            shell.PreferenceError = null;
        }
        catch (Exception exception)
        {
            shell.PreferenceError = localizer.T(LocalizationKeys.SettingsSaveFailed);
            await errorHandling.RecordAsync("Close behavior save failed.", exception);
        }
    }
}
