using CommunityToolkit.Mvvm.Input;
using Material.Icons;

namespace Cafe.Launcher.UI.Features.SetupWizard;

/// <summary>Represents a download source option shown by the setup wizard.</summary>
internal sealed record SetupWizardDownloadSourceItem(
    string Code,
    string DisplayName,
    bool IsRecommended,
    string RecommendationReason);

/// <summary>Represents the title and description shown for a game path status.</summary>
internal sealed record SetupWizardGamePathPresentation(string Title, string Description);

/// <summary>Identifies the current availability of the setup wizard game installation path.</summary>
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
