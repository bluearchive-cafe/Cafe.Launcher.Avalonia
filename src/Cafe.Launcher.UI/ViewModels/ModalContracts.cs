namespace Cafe.Launcher.UI.ViewModels;

/// <summary>标识主窗口承载的所有模态界面类型。</summary>
public enum ModalKind
{
    Settings,
    ResourcePanel,
    LogViewer,
    LogExport,
    PlayTimeReport,
    Notice,
    Sponsor,
    Update,
    SetupWizard,
    SetupWizardExitConfirmation,
    UnsavedSettingsConfirmation,
    SettingsResetConfirmation,
    ClearActivityConfirmation,
    RepairConfirmation,
    TerminateGameConfirmation,
    ResourcePanelSourceConfirmation,
    UninstallConfirmation,
    StopConfirmation,
    CloseBehaviorPrompt,
    DownloadRunningCloseConfirmation,
    ResourcePanelDiscardConfirmation,
    GameTask,
    ErrorDetails,
}

/// <summary>标记可由模态宿主展示的呈现状态接口。</summary>
internal interface IModalContentViewModel
{
}

/// <summary>将模态类型与其对应的呈现状态关联的栈条目。</summary>
internal sealed record ModalEntry(ModalKind Kind, IModalContentViewModel Content);

/// <summary>
/// 语言切换后的呈现刷新契约：实现者按当前语言重新刷新全部本地化显示名与文案。
/// Shell 在语言变化时统一遍历呈现族中实现本接口的成员，收敛多处分散的刷新回调与自订阅。
/// </summary>
internal interface ILanguageAwarePresentation
{
    /// <summary>按当前语言重新刷新本呈现模型持有的本地化文本。</summary>
    void RefreshLocalizedText();
}
