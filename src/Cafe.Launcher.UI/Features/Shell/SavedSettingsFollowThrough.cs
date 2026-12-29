using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 已保存设置派生效果的唯一归属（ADR-052）：语言、主题、日志级别、动效、远端可见性
/// 与资源面板先就地生效；随后要么刷新宿主状态，要么在下载进行中只校正待用快照，
/// 并在下载源变化且游戏可运行时提示修复。
/// 调用方只决定「保存成功后显示什么」——toast、隐藏向导、打开面板。
/// </summary>
internal sealed class SavedSettingsFollowThrough : ISavedSettingsFollowThrough
{
    private readonly SettingsViewModel settings;
    private readonly ResourcePanelViewModel resourcePanel;
    private readonly RemoteContentViewModel remoteContent;
    private readonly DialogsViewModel dialogs;
    private readonly GameOperationsViewModel operations;
    private readonly LocalizationService localizer;
    private readonly ShellSessionState sessionState;
    private readonly ShellMotionController motionController;
    private readonly Func<CancellationToken, Task> refreshAsync;

    public SavedSettingsFollowThrough(
        ShellPresentationFamily family,
        LocalizationService localizer,
        ShellSessionState sessionState,
        ShellMotionController motionController,
        Func<CancellationToken, Task> refreshAsync)
    {
        settings = family.Settings;
        resourcePanel = family.ResourcePanel;
        remoteContent = family.RemoteContent;
        dialogs = family.Dialogs;
        operations = family.Operations;
        this.localizer = localizer;
        this.sessionState = sessionState;
        this.motionController = motionController;
        this.refreshAsync = refreshAsync;
    }

    public SavedSettingsHandoff Apply(LauncherSettings savedSettings)
    {
        ArgumentNullException.ThrowIfNull(savedSettings);

        // 下载源的旧值必须在刷新替换快照之前取到，否则修复提示永远不成立。
        var previousPatchUrlGroup = sessionState.CurrentSnapshot?.Settings.PatchUrlGroup;

        settings.ApplyLogLevel(savedSettings.LogLevel);
        sessionState.ApplyLanguage(savedSettings.Language);
        settings.Appearance.ApplyFrom(savedSettings);
        resourcePanel.ApplySettings(savedSettings);
        remoteContent.UpdateRemoteContentVisibility(savedSettings.ShowRemoteContentCard);
        motionController.Apply(savedSettings);

        return new SavedSettingsHandoff(savedSettings, previousPatchUrlGroup);
    }

    public async Task CompleteAsync(SavedSettingsHandoff handoff)
    {
        var savedSettings = handoff.SavedSettings;
        if (operations.IsTaskExecuting || operations.IsDownloadRunning || operations.IsUninstallExecuting)
        {
            // 整份刷新会打断下载；这条路径只把待用快照换成刚落盘的值。
            sessionState.UpdateSnapshotSettings(savedSettings.DeepClone());
            return;
        }

        await refreshAsync(CancellationToken.None);

        var runtimeState = sessionState.CurrentSnapshot?.RuntimeState;
        if (handoff.PreviousPatchUrlGroup is { } previousPatchUrlGroup
            && runtimeState is LauncherRuntimeState.Ready or LauncherRuntimeState.UpdateAvailable
            && !string.Equals(previousPatchUrlGroup, savedSettings.PatchUrlGroup, StringComparison.Ordinal))
        {
            dialogs.RepairConfirm.Show(localizer.T(LocalizationKeys.DownloadSourceChangedRepairPrompt));
        }
    }
}
