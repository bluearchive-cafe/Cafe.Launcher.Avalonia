using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 启动后一次性更新检查协调器：按已保存设置决定是否检查更新，并将结果交由更新呈现器处理。
/// </summary>
internal sealed class ShellStartupUpdateChecker
{
    private readonly SettingsEditor settingsEditor;
    private readonly ILauncherUpdateService launcherUpdateService;
    private readonly LauncherUpdatePresenter updatePresenter;
    private readonly ILauncherDiagnostics diagnostics;
    private int startupUpdateCheckTriggered;

    public ShellStartupUpdateChecker(
        SettingsEditor settingsEditor,
        ILauncherUpdateService launcherUpdateService,
        LauncherUpdatePresenter updatePresenter,
        ILauncherDiagnostics diagnostics)
    {
        this.settingsEditor = settingsEditor;
        this.launcherUpdateService = launcherUpdateService;
        this.updatePresenter = updatePresenter;
        this.diagnostics = diagnostics;
    }

    /// <summary>Starts the one-shot startup update check when enabled in saved settings.</summary>
    public Task TryCheckAsync(CancellationToken cancellationToken)
    {
        if (!settingsEditor.GetSavedSnapshot().EnableStartupUpdateCheck
            || Interlocked.Exchange(ref startupUpdateCheckTriggered, 1) != 0)
        {
            return Task.CompletedTask;
        }

        return CheckAsync(cancellationToken);
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var savedSettings = settingsEditor.GetSavedSnapshot();
            var result = await launcherUpdateService.CheckForUpdateAsync(
                savedSettings.UpdateChannel,
                cancellationToken);

            await updatePresenter.PresentAsync(result, LauncherUpdateTrigger.Startup);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            await diagnostics.DebugAsync(
                "StartupUpdateCheck",
                $"Startup update check failed (non-critical): {exception.Message}",
                CancellationToken.None);
        }
    }
}
