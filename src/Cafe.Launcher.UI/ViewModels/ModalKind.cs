namespace Cafe.Launcher.UI.ViewModels;

/// <summary>Identifies every modal surface hosted by the main window.</summary>
public enum ModalKind
{
    Settings,
    ResourcePanel,
    LogViewer,
    LogExport,
    Notice,
    Update,
    Error,
    SetupWizard,
    SetupWizardExitConfirmation,
    UnsavedSettingsConfirmation,
    SettingsResetConfirmation,
    RepairConfirmation,
    TerminateGameConfirmation,
    ResourcePanelSourceConfirmation,
    UninstallConfirmation,
    StopConfirmation,
    DownloadRunningCloseConfirmation,
    ResourcePanelDiscardConfirmation,
    GameTask,
}
