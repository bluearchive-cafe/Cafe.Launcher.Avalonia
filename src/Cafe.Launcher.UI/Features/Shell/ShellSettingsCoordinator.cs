using System;
using System.Threading.Tasks;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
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
    private readonly ResourcePanelViewModel resourcePanel;
    private readonly ToastService toastService;
    private readonly LocalizationService localizer;
    private readonly IErrorHandlingService errorHandling;
    private readonly LauncherBuildIdentity? buildIdentity;

    public ShellSettingsCoordinator(
        ISavedSettingsWriter savedSettingsWriter,
        ResourcePanelViewModel resourcePanel,
        ToastService toastService,
        LocalizationService localizer,
        IErrorHandlingService errorHandling,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.savedSettingsWriter = savedSettingsWriter;
        this.resourcePanel = resourcePanel;
        this.toastService = toastService;
        this.localizer = localizer;
        this.errorHandling = errorHandling;
        this.buildIdentity = buildIdentity;
    }

    /// <summary>Replaces persisted settings with a new full configuration snapshot.</summary>
    public Task<LauncherSettings> ReplaceAsync(LauncherSettings newSettings) =>
        savedSettingsWriter.ReplaceAsync(newSettings);

    /// <summary>Switches the confirmed resource-panel source and opens its panel.</summary>
    public async Task SwitchSourceThenOpenPanelAsync(Func<LauncherSettings, Task> onSettingsSavedAsync)
    {
        try
        {
            var savedSettings = await savedSettingsWriter.UpdateAsync(
                settings => settings.PatchUrlGroup = PatchUrlGroups.Cafe);

            await onSettingsSavedAsync(savedSettings);
            await resourcePanel.OpenPanelDirectlyAsync();
        }
        catch (Exception exception)
        {
            await errorHandling.HandleErrorAsync("Resource panel source switch failed.", exception,
                new ErrorHandlingOptions { ToastMessage = localizer.F(LocalizationKeys.ResourcePanelLoadFailed, exception.Message) });
        }
    }

    /// <summary>Restores default settings and keeps the accepted agreement version.</summary>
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
        toastService.ShowSuccess(localizer.T(LocalizationKeys.SettingsReset));
    }
}
