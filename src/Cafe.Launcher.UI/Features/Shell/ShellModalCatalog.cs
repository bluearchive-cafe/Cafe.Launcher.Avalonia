using System.Collections.Generic;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 主窗口全部模态的注册目录，按栈序排列。顺序即注册序：多处可见性旗标
/// 同时翻转时，模态栈的叠放层级依赖此注册顺序，调整顺序时需核对各模态的叠放语义。
/// 每条记录只描述「种类、旗标来源、栈内容、Escape 命令」，不持有生命周期行为。
/// </summary>
internal static class ShellModalCatalog
{
    public static IReadOnlyList<ModalRegistration> Create(ShellPresentationFamily family)
    {
        var dialogs = family.Dialogs;
        var operations = family.Operations;

        return
        [
            new ModalRegistration(
                ModalKind.Settings,
                family.WindowChrome,
                nameof(WindowChromeViewModel.IsSettingsVisible),
                () => family.WindowChrome.IsSettingsVisible,
                family.Settings,
                family.WindowChrome.ToggleSettingsCommand),
            new ModalRegistration(
                ModalKind.UnsavedSettingsConfirmation,
                family.Settings,
                nameof(SettingsViewModel.IsUnsavedChangesVisible),
                () => family.Settings.IsUnsavedChangesVisible,
                family.Settings,
                family.WindowChrome.KeepEditingSettingsCommand),
            new ModalRegistration(
                ModalKind.ResourcePanel,
                family.ResourcePanel,
                nameof(ResourcePanelViewModel.IsResourcePanelVisible),
                () => family.ResourcePanel.IsResourcePanelVisible,
                family.ResourcePanel,
                family.ResourcePanel.EscapeResourcePanelCommand),
            new ModalRegistration(
                ModalKind.ErrorDetails,
                dialogs.ErrorDetails,
                nameof(ErrorDetailsDialogViewModel.IsVisible),
                () => dialogs.ErrorDetails.IsVisible,
                dialogs.ErrorDetails,
                dialogs.ErrorDetails.CloseCommand),
            new ModalRegistration(
                ModalKind.LogViewer,
                family.LogViewer,
                nameof(LogViewerDialogViewModel.IsVisible),
                () => family.LogViewer.IsVisible,
                family.LogViewer,
                family.LogViewer.CloseCommand),
            new ModalRegistration(
                ModalKind.PlayTimeReport,
                family.Tools,
                nameof(LauncherToolsViewModel.IsReportPanelVisible),
                () => family.Tools.IsReportPanelVisible,
                family.Tools,
                family.Tools.CloseReportPanelCommand),
            new ModalRegistration(
                ModalKind.LogExport,
                family.LogExport,
                nameof(LogExportDialogViewModel.IsVisible),
                () => family.LogExport.IsVisible,
                family.LogExport,
                family.LogExport.CloseCommand),
            new ModalRegistration(
                ModalKind.Notice,
                dialogs,
                nameof(DialogsViewModel.IsNoticeDialogVisible),
                () => dialogs.IsNoticeDialogVisible,
                dialogs,
                dialogs.DismissNoticeCommand),
            new ModalRegistration(
                ModalKind.Sponsor,
                dialogs.Sponsor,
                nameof(SponsorDialogViewModel.IsVisible),
                () => dialogs.Sponsor.IsVisible,
                dialogs,
                dialogs.Sponsor.CloseCommand),
            new ModalRegistration(
                ModalKind.Update,
                dialogs.LauncherUpdate,
                nameof(LauncherUpdateDialogViewModel.IsVisible),
                () => dialogs.LauncherUpdate.IsVisible,
                dialogs.LauncherUpdate,
                dialogs.LauncherUpdate.CancelCommand),
            new ModalRegistration(
                ModalKind.SetupWizard,
                dialogs,
                nameof(DialogsViewModel.IsSetupWizardVisible),
                () => dialogs.IsSetupWizardVisible,
                dialogs.SetupWizard,
                dialogs.ShowSetupWizardExitConfirmCommand),
            new ModalRegistration(
                ModalKind.ResourcePanelDiscardConfirmation,
                family.ResourcePanel.DiscardChangesConfirm,
                nameof(ConfirmationDialogViewModel.IsVisible),
                () => family.ResourcePanel.DiscardChangesConfirm.IsVisible,
                family.ResourcePanel,
                family.ResourcePanel.CancelDiscardChangesCommand),
            new ModalRegistration(
                ModalKind.GameTask,
                operations,
                nameof(GameOperationsViewModel.IsTaskDialogVisible),
                () => operations.IsTaskDialogVisible,
                operations,
                operations.CloseTaskCommand),
            Confirmation(ModalKind.StopConfirmation, dialogs.StopConfirm, dialogs),
            new ModalRegistration(
                ModalKind.CloseBehaviorPrompt,
                dialogs.CloseBehaviorPrompt,
                nameof(CloseBehaviorPromptViewModel.IsVisible),
                () => dialogs.CloseBehaviorPrompt.IsVisible,
                dialogs,
                dialogs.CloseBehaviorPrompt.CancelCommand),
            Confirmation(ModalKind.DownloadRunningCloseConfirmation, dialogs.DownloadRunningCloseConfirm, dialogs),
            new ModalRegistration(
                ModalKind.UninstallConfirmation,
                operations.Uninstall,
                nameof(UninstallDialogViewModel.IsVisible),
                () => operations.Uninstall.IsVisible,
                operations.Uninstall,
                operations.Uninstall.CloseCommand),
            Confirmation(ModalKind.RepairConfirmation, dialogs.RepairConfirm, dialogs),
            Confirmation(ModalKind.TerminateGameConfirmation, dialogs.TerminateGameConfirm, dialogs),
            Confirmation(ModalKind.ResourcePanelSourceConfirmation, dialogs.ResourcePanelSourceConfirm, dialogs),
            Confirmation(ModalKind.SettingsResetConfirmation, dialogs.SettingsResetConfirm, dialogs),
            new ModalRegistration(
                ModalKind.ClearActivityConfirmation,
                family.Tools,
                nameof(LauncherToolsViewModel.ConfirmingClear),
                () => family.Tools.ConfirmingClear,
                family.Tools,
                family.Tools.CancelClearCommand),
            Confirmation(ModalKind.SetupWizardExitConfirmation, dialogs.SetupWizardExitConfirm, dialogs)
        ];
    }

    private static ModalRegistration Confirmation(
        ModalKind kind,
        ConfirmationDialogViewModel confirmation,
        DialogsViewModel owner) =>
        new(
            kind,
            confirmation,
            nameof(ConfirmationDialogViewModel.IsVisible),
            () => confirmation.IsVisible,
            owner,
            confirmation.CancelCommand);
}
