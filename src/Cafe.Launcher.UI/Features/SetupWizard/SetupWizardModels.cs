using CommunityToolkit.Mvvm.Input;
using Material.Icons;

namespace Cafe.Launcher.UI.Features.SetupWizard;

/// <summary>表示安装向导中展示的下载源选项。</summary>
internal sealed record SetupWizardDownloadSourceItem(
    string Code,
    string DisplayName,
    bool IsRecommended,
    string RecommendationReason);

/// <summary>表示游戏路径状态展示的标题与描述。</summary>
internal sealed record SetupWizardGamePathPresentation(string Title, string Description);

/// <summary>标识安装向导中游戏安装路径的当前可用状态。</summary>
internal enum SetupWizardGamePathStatus
{
    NotSelected,
    Checking,
    AvailableForInstallation,
    ValidInstallation,
    CorruptedInstallation,
    Inaccessible,
    NotWritable,
}

/// <summary>复核页的一条图标摘要行：语义图标、标签/值、回跳步骤与「修改」动作。</summary>
internal sealed record SetupWizardSummaryItem(
    MaterialIconKind Icon,
    string Label,
    string Value,
    int EditStep,
    IRelayCommand<int> EditCommand,
    string EditLabel,
    bool HasDivider);
