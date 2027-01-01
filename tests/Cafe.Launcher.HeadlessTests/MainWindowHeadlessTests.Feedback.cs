using Avalonia.Controls.Primitives;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.Settings;
using Material.Icons;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void Feedback_TabReachesSnackbarWithoutStealingFocusAndEscapeStaysLocal()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var close = context.ByClass<Button>("content-header-action");
        Assert.True(close.Focus(NavigationMethod.Tab));
        var calls = 0;
        var service = context.Provider.GetRequiredService<SnackbarService>();
        service.Show("Completed", action: new("View", () => calls++));
        context.Flush();
        Assert.True(close.IsFocused);
        var action = context.ByClass<Button>("snackbar-action");
        for (var i = 0; i < 48 && !action.IsFocused; i++) context.PressKey(Key.Tab, PhysicalKey.Tab);
        Assert.True(action.IsFocused);
        context.PressKey(Key.Tab, PhysicalKey.Tab);
        Assert.True(context.ByClass<Button>("snackbar-close").IsFocused);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.Null(context.ViewModel.Snackbars.Current);
        Assert.Equal(0, calls);
        Assert.Equal(ModalKind.Settings, context.ViewModel.ModalHost.Top?.Kind);
        service.Show("Completed", action: new("View", () => calls++));
        context.Flush();
        Assert.True(context.ByClass<Button>("snackbar-action").Focus(NavigationMethod.Tab));
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(1, calls);
        service.Show("Saved");
        context.Flush();
        Assert.True(close.Focus(NavigationMethod.Tab));
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.Null(context.ViewModel.ModalHost.Top);
        Assert.Equal("Saved", context.ViewModel.Snackbars.Current?.Message);
    }

    [AvaloniaFact]
    public void Feedback_ViewResultRespectsDraftAndWithdrawsWhenTaskBecomesVisible()
    {
        using var context = CreateContext();
        ShowLaunchSplitButton(context);
        var vm = context.ViewModel;
        vm.Operations.BeginTask(GameOperationKind.Repair, false);
        OpenSettings(context);
        var draft = vm.Settings.Editor.Current;
        draft.EnableStartupUpdateCheck = !draft.EnableStartupUpdateCheck;
        ((IGameOperationJourneyHost)vm.Operations).Present(new GameOperationPresentation.Completed(
            new GameOperationResult { Success = true, Message = "Done" }));
        context.Flush();
        var reminder = Assert.Single(vm.Snackbars.ActiveSnackbars);
        Assert.Equal(vm.Shell.I18n[LocalizationKeys.TaskViewResult], reminder.Action?.Label);
        vm.Snackbars.ExecuteActionCommand.Execute(reminder);
        context.Flush();
        Assert.Equal(ModalKind.UnsavedSettingsConfirmation, vm.ModalHost.Top?.Kind);
        Assert.Null(vm.Snackbars.Current);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(vm.Settings.IsSettingsDirty);
        Assert.Same(draft, vm.Settings.Editor.Current);
        Assert.Equal(ModalKind.Settings, vm.ModalHost.Top?.Kind);
        Assert.True(vm.Snackbars.Current?.HasAction);
        draft.EnableStartupUpdateCheck = !draft.EnableStartupUpdateCheck;
        vm.Snackbars.ExecuteActionCommand.Execute(vm.Snackbars.Current);
        context.Flush();
        Assert.Null(vm.ModalHost.Top);
        Assert.True(context.Single<GameTaskCard>().IsEffectivelyVisible);
        Assert.Null(vm.Snackbars.Current);
        OpenSettings(context);
        Assert.Null(vm.Snackbars.Current);
    }

    [AvaloniaFact]
    public void Feedback_TaskReminderFollowsVisibilityLanguageAndExplicitDismissal()
    {
        using var context = CreateContext();
        ShowLaunchSplitButton(context);
        var vm = context.ViewModel;
        var host = (IGameOperationJourneyHost)vm.Operations;
        vm.Operations.BeginTask(GameOperationKind.Repair, false);
        OpenSettings(context);
        vm.Dialogs.RepairConfirm.Show("Confirm");
        host.Present(new GameOperationPresentation.Completed(new GameOperationResult { Success = true }));
        context.Flush();
        Assert.Null(vm.Snackbars.Current);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        var first = Assert.Single(vm.Snackbars.ActiveSnackbars);
        Assert.True(first.HasAction);

        vm.Shell.ApplyLanguage(LauncherLanguages.Japanese, hasSnapshot: true);
        context.Flush();
        var localized = Assert.Single(vm.Snackbars.ActiveSnackbars);
        Assert.Equal(vm.Operations.TaskTitle, localized.Message);
        Assert.Equal(vm.Shell.I18n[LocalizationKeys.TaskViewResult], localized.Action?.Label);

        // 旧提示的关闭事件迟到时，新提示仍应随窗口隐藏和恢复。
        Assert.NotNull(first.Action?.Dismissed);
        first.Action.Dismissed();
        context.Window.Hide();
        context.Flush();
        Assert.Null(vm.Snackbars.Current);
        context.ShowAndFlush();
        var restored = Assert.Single(vm.Snackbars.ActiveSnackbars);
        Assert.Equal(localized.Message, restored.Message);
        vm.Snackbars.Dismiss(restored);
        context.Window.Hide();
        context.ShowAndFlush();
        Assert.Null(vm.Snackbars.Current);
        Assert.True(vm.Operations.HasTaskResult);

        vm.Operations.BeginTask(GameOperationKind.Download, false);
        host.Present(new GameOperationPresentation.Completed(new GameOperationResult { ErrorCode = GameOperationErrorCode.Network }));
        context.Flush();
        Assert.True(vm.Snackbars.Current?.HasAction);
        vm.Operations.BeginTask(GameOperationKind.Repair, false);
        context.Flush();
        Assert.Null(vm.Snackbars.Current);
        first.Action.Invoke();
        Assert.True(vm.ModalHost.IsSettingsInteractive);
    }

    [AvaloniaFact]
    public async Task Feedback_UpdateBadgeReopensTheSameReleaseAndAboutTracksSavedChannel()
    {
        using var context = CreateContext();
        ShowLaunchSplitButton(context);
        FitCompactDesktop(context);
        var vm = context.ViewModel;
        var updates = vm.Settings.Updates;
        var badge = context.ByName<Button>("LauncherUpdateBadge");
        Assert.False(badge.IsEffectivelyVisible);
        await updates.PresentAsync(LauncherUpdateCheckResult.Succeeded("v3.2.1", [], true, releaseNotes: "Release notes"),
            LauncherUpdateTrigger.Startup);
        context.Flush();
        AssertHit(context, badge);
        Assert.Null(vm.Snackbars.Current);
        ClickLaunchPart(context, badge);
        Assert.Equal(ModalKind.Update, vm.ModalHost.Top?.Kind);
        Assert.Equal("v3.2.1", vm.Dialogs.LauncherUpdate.Version);
        vm.Dialogs.LauncherUpdate.MarkFailed();
        context.Flush();
        Assert.Contains(context.All<InlineMessage>(), m => m.IsEffectivelyVisible && m.Message == vm.Dialogs.LauncherUpdate.ApplyError);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(badge.IsEffectivelyVisible);
        OpenSettings(context, SettingsCategoryCodes.About);
        Assert.Contains(context.All<InlineMessage>(), m => m.IsEffectivelyVisible && m.Message == updates.BadgeText);
        // 预发布构建的默认值已经是 Beta，测试必须实际切换一次通道。
        vm.Settings.Editor.Current.UpdateChannel = vm.Settings.Editor.GetSavedSnapshot().UpdateChannel == UpdateChannels.Beta
            ? UpdateChannels.Stable : UpdateChannels.Beta;
        Assert.True(updates.HasUpdate);
        vm.Settings.Editor.ApplySnapshot(vm.Settings.Editor.GetSnapshot());
        context.Flush();
        Assert.False(badge.IsVisible);
    }

    [AvaloniaFact]
    public async Task Feedback_DetailsExpandCopyAndRestoreFocusThroughNestedLogViewer()
    {
        using var context = CreateContext();
        ShowLaunchSplitButton(context);
        FitCompactDesktop(context);
        var vm = context.ViewModel;
        vm.Operations.OperationError = new("Launch failed", "Runtime unavailable", "Check your runner", "NoRunnerSelected");
        context.Flush();
        var opener = context.ByName<Button>("ViewErrorDetails");
        AssertHit(context, opener);
        Assert.True(opener.Focus(NavigationMethod.Tab));
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        var details = vm.Dialogs.ErrorDetails;
        Assert.True(vm.ModalHost.IsErrorDetailsInteractive);
        Assert.False(details.Expanded);
        var toggle = context.ByAutomationName<ToggleButton>(vm.Shell.I18n[LocalizationKeys.TechnicalDetails]);
        Assert.True(toggle.Focus(NavigationMethod.Tab));
        context.PressKey(Key.Space, PhysicalKey.Space);
        Assert.True(details.Expanded);
        var dialog = context.Single<ErrorDetailsDialog>();
        var copy = dialog.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == vm.Shell.I18n[LocalizationKeys.ViewLogCopyDetails]);
        AssertHit(context, copy);
        ClickLaunchPart(context, copy);
        await HeadlessTestHost.WaitUntilAsync(() => details.Copy.Copied, TimeSpan.FromSeconds(1));
        Assert.Equal(MaterialIconKind.Check, details.Copy.Icon);
        Assert.Null(vm.Snackbars.Current);
        var log = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.LogViewer.OpenCommand);
        Assert.True(log.Focus(NavigationMethod.Tab));
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.True(vm.ModalHost.IsLogViewerInteractive);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(vm.ModalHost.IsErrorDetailsInteractive);
        Assert.True(log.IsFocused);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(opener.IsFocused);
        Assert.NotNull(vm.Operations.OperationError);
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.False(details.Expanded);
        Assert.False(details.Copy.Copied);
    }

    [AvaloniaFact]
    public void Feedback_GameSettingsDetails_ReturnFocusToTheInlineAction()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Game);
        FitCompactDesktop(context);
        var vm = context.ViewModel;
        var error = new ErrorDetails("Folder unavailable", "Folder missing", "Select a folder", "GameFolderMissing");
        ((IGameOperationJourneyHost)vm.Operations).Present(new GameOperationPresentation.Issue(error, GameIssueKind.Folder));
        context.Flush();
        var opener = context.Single<SettingsGameSection>().GetVisualDescendants().OfType<Button>()
            .Single(b => b.Command == vm.Dialogs.ErrorDetails.ShowCommand);
        Assert.True(opener.Focus(NavigationMethod.Tab));
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.True(vm.ModalHost.IsErrorDetailsInteractive);
        Assert.Same(error, vm.Dialogs.ErrorDetails.Issue);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(vm.ModalHost.IsSettingsInteractive);
        Assert.True(opener.IsFocused);
        AssertHit(context, opener);
    }

    [AvaloniaFact]
    public void Feedback_ExportFailureIsVisibleAfterScrollingToOptions_AndPreservesTheForm()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        FitCompactDesktop(context);
        var export = context.ViewModel.LogExport;
        export.OpenCommand.Execute(null);
        export.IncludeUserData = true;
        context.Flush();
        var panel = context.Single<MainWindowLogExportOverlay>();
        var scroll = panel.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PART_ScrollViewer");
        scroll.ScrollToEnd();
        context.Flush();
        Assert.True(scroll.Offset.Y > 0);
        export.Error = context.ViewModel.Shell.I18n[LocalizationKeys.LogExportAccessDenied];
        context.Flush();
        var issue = panel.GetVisualDescendants().OfType<InlineMessage>().Single(m => m.Message == export.Error);
        Assert.True(WindowBounds(context, scroll).Contains(WindowBounds(context, issue)));
        Assert.True(export.IncludeUserData);
        AssertHit(context, context.ByCommand(export.ExportCommand));
    }

    [AvaloniaFact]
    public async Task Feedback_ExportResultKeepsLongPathAndButtonsReachableUntilDone()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        FitCompactDesktop(context);
        var export = context.ViewModel.LogExport;
        export.OpenCommand.Execute(null);
        context.Flush();
        var path = Path.Combine(context.Directory.Path, new string('x', 140), "diagnostics.zip");
        export.ExportedPath = path;
        context.Flush();
        var result = context.Single<SelectableTextBlock>(t => t.IsEffectivelyVisible && t.Text == path);
        Assert.True(result.TextLayout.TextLines.Count > 1);
        var copy = context.Single<Button>(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == context.ViewModel.Shell.I18n[LocalizationKeys.CopyPath]);
        AssertHit(context, copy);
        ClickLaunchPart(context, copy);
        await HeadlessTestHost.WaitUntilAsync(() => export.Copy.Copied, TimeSpan.FromSeconds(1));
        Assert.Equal(MaterialIconKind.Check, export.Copy.Icon);
        AssertHit(context, context.ByCommand(export.OpenDirectoryCommand));
        var done = context.ByAutomationName<Button>(context.ViewModel.Shell.I18n[LocalizationKeys.Done]);
        AssertHit(context, done);
        await HeadlessTestHost.WaitUntilAsync(() => !export.Copy.Copied, TimeSpan.FromSeconds(4));
        Assert.Equal(MaterialIconKind.ContentCopy, export.Copy.Icon);
        Assert.Null(context.ViewModel.Snackbars.Current);
        ClickLaunchPart(context, done);
        Assert.False(export.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(false, LauncherLanguages.English)]
    [InlineData(true, LauncherLanguages.SimplifiedChinese)]
    public void Feedback_TaskCardAndLaunchIssueStaySeparate(bool compact, string language)
    {
        using var theme = ThemeVariantSnapshot.Capture(compact ? ThemeVariant.Dark : ThemeVariant.Light);
        using var context = CreateContext();
        var split = ShowLaunchSplitButton(context);
        if (compact) FitCompactDesktop(context);
        var vm = context.ViewModel;
        vm.Shell.ApplyLanguage(language, hasSnapshot: true);
        vm.Operations.BeginTask(GameOperationKind.Repair, false);
        ((IGameOperationJourneyHost)vm.Operations).Present(new GameOperationPresentation.Completed(new GameOperationResult
        {
            Success = true, Message = vm.Shell.I18n[LocalizationKeys.RepairNoChanges]
        }));
        vm.Operations.OperationError = new(vm.Shell.I18n[LocalizationKeys.GameLaunchErrorTitle], vm.Shell.I18n[LocalizationKeys.GameLaunchErrorReason],
            vm.Shell.I18n[LocalizationKeys.GameLaunchAdvice], "LaunchFailed");
        context.Provider.GetRequiredService<SnackbarService>().Show(vm.Shell.I18n[LocalizationKeys.SettingsSaved]);
        context.Flush();
        var card = WindowBounds(context, context.Single<GameTaskCard>());
        var issue = WindowBounds(context, context.ByClass<InlineMessage>("operation-error"));
        Assert.True(card.Bottom < WindowBounds(context, split).Top);
        Assert.True(issue.Bottom < card.Top);
        Assert.True(issue.Top > WindowBounds(context, context.ByName<Grid>("TitleBar")).Bottom);
        AssertHit(context, context.ByName<Button>("ViewErrorDetails"));
        AssertHit(context, context.ByCommand(vm.Operations.ViewTaskLogCommand));
    }
}
