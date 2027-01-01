using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void UpdateDialog_WhenThisHostHasNoInAppPath_ExplainsTheReleasePageHandOff()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.HelperMissing);
        context.Flush();

        var expectedNotice = context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateInAppUnavailableHelper];
        var notice = context.Single<Border>(b => b.Classes.Contains("inline-message") && b.IsEffectivelyVisible
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => string.Equals(t.Text, expectedNotice, StringComparison.Ordinal)));
        var primary = context.Single<Button>(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, context.ViewModel.Dialogs.LauncherUpdate.ConfirmCommand));

        Assert.True(notice.IsEffectivelyVisible);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateOpenReleasePage], AutomationProperties.GetName(primary));
    }

    [AvaloniaFact]
    public void LogExport_WhenOpened_HasTwoAlwaysIncludedContentRows()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.LogExport.OpenCommand.Execute(null);
        context.Flush();
        Assert.Equal(2, context.All<CheckBox>().Count(b => b.IsChecked == true && !b.IsEnabled));
    }

    [AvaloniaFact]
    public void ModalIsolation_WhenConfirmationIsVisible_DisablesBackgroundAndRestoresItAfterClose()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        context.ViewModel.Shell.IsBusy = false;
        context.Window.Show();
        context.ViewModel.Dialogs.ResourcePanelSourceConfirm.Show("switch source");
        context.Flush();

        var settingsButton = context.Single<Button>(b => b.Classes.Contains("settings") && ReferenceEquals(b.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand));
        var startButton = context.All<SplitButton>().First(b => b.Classes.Contains("primary-operation") && ReferenceEquals(b.Command, context.ViewModel.Operations.PrimaryActionCommand));
        var cancelButton = context.All<Button>().First(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, context.ViewModel.Dialogs.ResourcePanelSourceConfirm.CancelCommand));

        Assert.False(settingsButton.IsEffectivelyEnabled);
        Assert.False(startButton.IsEffectivelyEnabled);
        Assert.True(cancelButton.IsEffectivelyEnabled);

        cancelButton.Command!.Execute(cancelButton.CommandParameter);
        context.Flush();
        Assert.True(settingsButton.IsEffectivelyEnabled);
        Assert.True(startButton.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void ModalIsolation_WhenConfirmationCoversSettings_DisablesSettingsLayer()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.ViewModel.Dialogs.RepairConfirm.Show("repair confirmation");
        context.Flush();

        var settingsCancel = context.Single<Button>(b => b.Classes.Contains("dialog-action") && ReferenceEquals(b.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand));
        var confirmDialog = context.Single<ConfirmDialog>(c => c.IsOpen);
        Assert.False(settingsCancel.IsEffectivelyEnabled);
        Assert.True(confirmDialog.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void DialogOverlay_WhenRepairIsRequested_BecomesVisible()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.RepairConfirm.Show("repair confirmation");
        context.Flush();

        Assert.Contains(context.All<Grid>(), g => g.Classes.Contains("dialog-overlay") && g.IsEffectivelyVisible);
        Assert.Contains(context.All<TextBlock>(), t => t.Text == "repair confirmation");
    }

    [AvaloniaFact]
    public async Task NoticeDialog_ExitConfirmation_UsesDisplayedLocalizedConfirmTextForAutomationName()
    {
        using var context = CreateContext();
        context.Window.Show();
        await context.ViewModel.Dialogs.ShowNoticeDialogIfNeededAsync(
            new BaseConfigResponse
            {
                NoticePopOpen = true,
                NoticeContent = "Exit notice " + Guid.NewGuid().ToString("N"),
                ExitLauncherOpen = true
            },
            CancellationToken.None);
        context.Flush();

        var button = context.ByCommand(context.ViewModel.Dialogs.DismissNoticeCommand);
        var expected = context.ViewModel.Shell.I18n[LocalizationKeys.NoticeExit];
        Assert.Equal(expected, context.ViewModel.Dialogs.NoticeDialogConfirmText);
        Assert.Equal(expected, AutomationProperties.GetName(button));
    }

    [AvaloniaFact]
    public void SponsorDialog_ManualOpenFromAbout_ShowsOpenAndCloseButtonsWithoutDontRemind()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.ViewModel.Dialogs.ShowSponsorDialogCommand.Execute(null);
        context.Flush();

        var openButton = context.Single<Button>(b => b.Name == "PrimaryActionButton" && b.IsEffectivelyVisible
            && ReferenceEquals(b.Command, context.ViewModel.Dialogs.Sponsor.OpenSponsorPageCommand));
        var closeButton = context.Single<Button>(b => b.Name == "CloseActionButton" && b.IsEffectivelyVisible);
        var dontRemindButton = context.Single<Button>(b => b.Name == "DontRemindButton");
        var laterButton = context.Single<Button>(b => b.Name == "LaterActionButton");

        Assert.True(openButton.IsEffectivelyVisible);
        Assert.True(closeButton.IsEffectivelyVisible);
        Assert.False(dontRemindButton.IsEffectivelyVisible);
        Assert.False(laterButton.IsEffectivelyVisible);
        Assert.Equal(ModalKind.Sponsor, context.ViewModel.ModalHost.Top?.Kind);

        Assert.True(context.ViewModel.TryHandleEscape());
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.Sponsor.IsVisible);
        Assert.True(context.ViewModel.WindowChrome.IsSettingsVisible);
    }

    [AvaloniaFact]
    public async Task SponsorReminder_LeavesHomeInteractiveAndKeepsDismissOptions()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.Flush();

        var shown = await context.ViewModel.Dialogs.Sponsor.TryAutoPromptAsync(
            new ActivityData { Sessions = SponsorPromptPolicy.MinSessions },
            () => true);
        context.Flush();

        Assert.True(shown);
        Assert.Null(context.ViewModel.ModalHost.Top);
        Assert.True(context.ByName<Grid>("MainContentLayer").IsEffectivelyEnabled);
        // 弹窗未打开时，模板中的页脚按钮可能尚未创建。直接验证首页提示和可操作的入口。
        Assert.False(context.ViewModel.Dialogs.Sponsor.IsVisible);
        Assert.DoesNotContain(context.All<Button>(), b => b.Name == "CloseActionButton" && b.IsEffectivelyVisible);
        AssertHit(context, context.ByName<Button>("DontRemindButton"));
        AssertHit(context, context.Single<Button>(b => b.IsEffectivelyVisible && b.Command == context.ViewModel.Dialogs.ShowSponsorDialogCommand));
        var later = context.ByName<Button>("LaterActionButton");
        AssertHit(context, later);
        ClickLaunchPart(context, later);
        Assert.False(context.ViewModel.Dialogs.Sponsor.IsReminderVisible);
    }
}
