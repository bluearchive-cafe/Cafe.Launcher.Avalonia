using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public partial class MainWindowViewModelTests
{
    [Fact]
    public async Task SetupWizardLanguage_WhenChanged_AppliesLanguageImmediately()
    {
        var coreService = new CountingCoreService(CreateSnapshot());
        using var viewModel = await CreateViewModelAsync(coreService);
        viewModel.Dialogs.ShowSetupWizard();

        viewModel.Dialogs.SetupWizard.Language = LauncherLanguages.Japanese;

        Assert.Equal("言語", viewModel.Shell.I18n["setupWizardLanguage"]);
    }

    [Fact]
    public async Task SetupWizardLanguage_WhenWizardIsHidden_DoesNotPreviewLanguage()
    {
        var coreService = new CountingCoreService(CreateSnapshot());
        using var viewModel = await CreateViewModelAsync(coreService);
        var originalTitle = viewModel.Shell.I18n["setupWizardLanguage"];

        viewModel.Dialogs.SetupWizard.Language = LauncherLanguages.Japanese;

        Assert.Equal(originalTitle, viewModel.Shell.I18n["setupWizardLanguage"]);
    }

    public static TheoryData<ModalKind, ModalKind?> EscapeExpectations()
    {
        var data = new TheoryData<ModalKind, ModalKind?>();
        foreach (var kind in Enum.GetValues<ModalKind>())
        {
            // 首次设置向导会先弹出退出确认，而不是直接关闭。
            data.Add(
                kind,
                kind == ModalKind.SetupWizard ? ModalKind.SetupWizardExitConfirmation : null);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EscapeExpectations))]
    public async Task TryHandleEscape_ForEveryModalKind_IsRoutedToThatModal(
        ModalKind kind,
        ModalKind? expectedTopAfterEscape)
    {
        using var viewModel = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));

        OpenModal(viewModel, kind);

        Assert.Equal(kind, viewModel.ModalHost.Top?.Kind);
        Assert.True(viewModel.TryHandleEscape());
        Assert.Equal(expectedTopAfterEscape, viewModel.ModalHost.Top?.Kind);
    }

    [Fact]
    public async Task TryHandleEscape_WhenSettingsOpenUnderConfirmation_ClosesConfirmationFirst()
    {
        using var viewModel = await CreateViewModelAsync(new CountingCoreService(CreateSnapshot()));

        viewModel.WindowChrome.IsSettingsVisible = true;
        viewModel.Dialogs.RepairConfirm.Show("repair");
        Assert.Equal(ModalKind.RepairConfirmation, viewModel.ModalHost.Top?.Kind);

        Assert.True(viewModel.TryHandleEscape());
        Assert.False(viewModel.Dialogs.RepairConfirm.IsVisible);
        Assert.True(viewModel.WindowChrome.IsSettingsVisible);

        Assert.True(viewModel.TryHandleEscape());
        Assert.False(viewModel.WindowChrome.IsSettingsVisible);
    }

    /// <summary>
    /// 打开 <paramref name="kind"/> 对应的模态层。新增 <see cref="ModalKind"/> 时会命中 default 分支并失败，
    /// 从而强制将该 switch 与其守护的 Escape 路由同步扩展。
    /// </summary>
    private static void OpenModal(MainWindowViewModel viewModel, ModalKind kind)
    {
        switch (kind)
        {
            case ModalKind.GameTask:
                viewModel.Operations.IsTaskDialogVisible = true;
                break;
            case ModalKind.Settings:
                viewModel.WindowChrome.IsSettingsVisible = true;
                break;
            case ModalKind.ResourcePanel:
                viewModel.ResourcePanel.IsResourcePanelVisible = true;
                break;
            case ModalKind.ErrorDetails:
                viewModel.Dialogs.ErrorDetails.ShowCommand.Execute(new Cafe.Launcher.UI.Features.Diagnostics.ErrorDetails(
                    "Operation failed", "Reason", "Suggestion", "Diagnostic"));
                break;
            case ModalKind.LogViewer:
                viewModel.LogViewer.OpenCommand.Execute(null);
                break;
            case ModalKind.LogExport:
                viewModel.LogExport.OpenCommand.Execute(null);
                break;
            case ModalKind.PlayTimeReport:
                viewModel.Tools.OpenReportPanelCommand.Execute(null);
                break;
            case ModalKind.Notice:
                viewModel.Dialogs.IsNoticeDialogVisible = true;
                break;
            case ModalKind.Update:
                viewModel.Dialogs.LauncherUpdate.Show("1.0.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported);
                break;
            case ModalKind.SetupWizard:
                viewModel.Dialogs.ShowSetupWizard();
                break;
            case ModalKind.SetupWizardExitConfirmation:
                viewModel.Dialogs.SetupWizardExitConfirm.ShowCommand.Execute(null);
                break;
            case ModalKind.UnsavedSettingsConfirmation:
                viewModel.Settings.IsUnsavedChangesVisible = true;
                break;
            case ModalKind.SettingsResetConfirmation:
                viewModel.Dialogs.SettingsResetConfirm.Show();
                break;
            case ModalKind.ClearActivityConfirmation:
                viewModel.Tools.RequestClearCommand.Execute(null);
                break;
            case ModalKind.RepairConfirmation:
                viewModel.Dialogs.RepairConfirm.Show("repair");
                break;
            case ModalKind.TerminateGameConfirmation:
                viewModel.Dialogs.TerminateGameConfirm.Show("terminate");
                break;
            case ModalKind.ResourcePanelSourceConfirmation:
                viewModel.Dialogs.ResourcePanelSourceConfirm.Show("source");
                break;
            case ModalKind.UninstallConfirmation:
                viewModel.Operations.Uninstall.Open(new LauncherStatusSnapshot());
                break;
            case ModalKind.StopConfirmation:
                viewModel.Dialogs.ShowStopConfirm();
                break;
            case ModalKind.CloseBehaviorPrompt:
                viewModel.Dialogs.ShowCloseBehaviorPrompt(CloseBehaviors.Minimize);
                break;
            case ModalKind.Sponsor:
                viewModel.Dialogs.Sponsor.ShowManual();
                break;
            case ModalKind.DownloadRunningCloseConfirmation:
                viewModel.Dialogs.ShowDownloadRunningCloseConfirm();
                break;
            case ModalKind.ResourcePanelDiscardConfirmation:
                viewModel.ResourcePanel.DiscardChangesConfirm.Show("discard");
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(kind),
                    kind,
                    "Unhandled ModalKind: add its open call and Escape routing.");
        }
    }
}
