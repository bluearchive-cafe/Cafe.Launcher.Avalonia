namespace Cafe.Launcher.UI.ViewModels;

/// <summary>Identifies every modal surface hosted by the main window.</summary>
public enum ModalKind
{
    Settings,
    ResourcePanel,
    LogViewer,
    LogExport,
    PlayTimeReport,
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

/// <summary>Marks presentation state that can be displayed by the modal host.</summary>
internal interface IModalContentViewModel
{
}

/// <summary>Associates a modal kind with its presentation state.</summary>
internal sealed record ModalEntry(ModalKind Kind, IModalContentViewModel Content);

/// <summary>
/// 语言切换后的呈现刷新（D10）：实现者把全部本地化显示名与文案按当前语言重写一遍。
/// Shell 在语言变化时遍历呈现族里实现本接口的成员，此前 4 种方法名、6 个扇出目标
/// 与向导的事件自订阅收敛为这一个契约。
/// </summary>
internal interface ILanguageAwarePresentation
{
    void RefreshLocalizedText();
}
