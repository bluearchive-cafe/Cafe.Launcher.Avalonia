using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static SystemTrayService AttachTestTray(TestContext context)
    {
        var tray = new SystemTrayService(LauncherProfiles.Cafe, context.Window, new LocalizationService(), new TestTrayPlatform());
        context.Window.SetSystemTray(tray);
        return tray;
    }

    [AvaloniaTheory]
    [InlineData("1.2.3")]
    [InlineData("1.2.3-beta.4")]
    public void MainWindow_TitleBar_ShowsHostVersionAcrossLanguages(string launcherVersion)
    {
        using var context = CreateContext(configure: services => services.AddSingleton(
            new LauncherBuildIdentity(launcherVersion, "abc1234", "2026-11-01", "Debug")));
        context.Window.Width = context.Window.MinWidth;
        context.ShowAndFlush();

        var titleBar = context.ByName<Grid>("TitleBar");
        var title = titleBar.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("titlebar-brand"));
        var version = titleBar.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("titlebar-version"));
        var badge = Assert.IsType<Border>(version.Parent);
        Assert.True(Assert.IsAssignableFrom<ISolidColorBrush>(badge.Background).Color.A is > 0 and < byte.MaxValue);
        Assert.Equal(context.Window.FindResource("Launcher.Text.OnChrome.Muted"), version.Foreground);
        Assert.True(version.FontSize < title.FontSize);

        foreach (var language in new[] { LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese })
        {
            context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
            context.Flush();
            Assert.Equal($"v{launcherVersion}", version.Text);
            Assert.True(version.IsEffectivelyVisible);
            AssertControlInsideWindow(version, context.Window);
            Assert.True(version.TranslatePoint(default, titleBar)!.Value.X > title.TranslatePoint(new Point(title.Bounds.Width, 0), titleBar)!.Value.X);
            Assert.True(context.Window.IsWithinTitleBar(version));
            Assert.False(MainWindow.IsInteractive(version));
            Assert.False(MainWindow.IsInteractive(badge));
        }
    }

    [AvaloniaFact]
    public void MainWindow_WhenShown_LoadsRealXamlAndOverlayBindings()
    {
        using var context = CreateContext();
        context.ShowAndFlush();

        var settingsOverlay = context.ByClass<Grid>("settings-overlay");
        Assert.False(settingsOverlay.IsVisible);

        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.Flush();
        Assert.True(settingsOverlay.IsVisible);
        Assert.Single(context.All<MainWindowSettingsOverlay>());
        Assert.Single(context.All<MainWindowDialogsOverlay>());
        Assert.Single(context.All<MainWindowToastOverlay>());
    }

    [AvaloniaFact]
    public void MainWindow_TitleBarDragHitTesting_ExcludesInteractiveControlsAndNonTitleContent()
    {
        using var context = CreateContext();
        context.ShowAndFlush();

        var titleBar = context.ByName<Grid>("TitleBar");
        var settingsButton = titleBar.GetVisualDescendants().OfType<Button>().Single(c => c.Classes.Contains("settings"));
        var title = titleBar.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("titlebar-brand"));
        var outsideTitleBar = context.ByClass<Grid>("operation-layout");

        Assert.True(context.Window.IsWithinTitleBar(settingsButton));
        Assert.True(context.Window.IsWithinTitleBar(title));
        Assert.True(MainWindow.IsInteractive(settingsButton));
        Assert.False(MainWindow.IsInteractive(title));
        Assert.False(context.Window.IsWithinTitleBar(outsideTitleBar));
    }

    [AvaloniaFact]
    public void MainWindow_TitleBarDrag_WithASecondTouchContact_DoesNotStartADrag()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var titleBar = context.ByName<Grid>("TitleBar");
        var pressPoint = new Point(titleBar.Bounds.Width / 2, titleBar.Bounds.Height / 2);

        var firstContact = context.Window.TouchBegin(pressPoint);
        var secondContact = context.Window.TouchBegin(pressPoint);
        context.Flush();
        context.Window.TouchEnd(secondContact, pressPoint);
        context.Window.TouchEnd(firstContact, pressPoint);
        context.Flush();
        Assert.True(context.Window.IsVisible);
    }

    [AvaloniaFact]
    public void ConfigureViewModel_WiresAndUnwiresPlatformCapabilities()
    {
        var context = CreateContext();
        var vm = context.ViewModel;
        Assert.NotNull(vm.Settings.Appearance.GetBackgroundBitmapAsync);
        Assert.NotNull(vm.Settings.PreviewAppearanceAsync);
        Assert.NotNull(vm.Settings.SavedSettingsFollowThrough);
        Assert.NotNull(vm.RemoteContent.OpenExternalUrlRequested);

        context.Dispose();
        Assert.Null(vm.Settings.Appearance.GetBackgroundBitmapAsync);
        Assert.Null(vm.Settings.PreviewAppearanceAsync);
        Assert.Null(vm.Settings.SavedSettingsFollowThrough);
        Assert.Null(vm.RemoteContent.OpenExternalUrlRequested);
    }

    [AvaloniaFact]
    public void DebugEntry_VisibilityMatchesBuildConfiguration()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var button = context.ByCommand(context.ViewModel.WindowChrome.OpenDebugPanelCommand);
#if DEBUG
        Assert.True(button.IsEffectivelyVisible);
#else
        Assert.False(button.IsEffectivelyVisible);
#endif
    }

    [AvaloniaFact]
    public void DebugResetSettings_WhenRequested_ShowsConfirmationDialog()
    {
        using var context = CreateContext();
        context.ViewModel.Debug.ResetSettingsCommand.Execute(null);
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.DebugResetConfirm.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(LauncherLanguages.SimplifiedChinese, 1.0)]
    [InlineData(LauncherLanguages.English, 1.5)]
    public void SettingsResetConfirmation_HasRoomForMessageAndActions(string language, double textScale)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        OpenSettings(context, SettingsCategoryCodes.Advanced);

        var resetButton = context.ByCommand(context.ViewModel.Settings.RequestResetSettingsCommand);
        Assert.True(resetButton.IsEffectivelyVisible);
        resetButton.Command!.Execute(null);
        context.Flush();

        var dialog = context.Single<ConfirmDialog>(c => c.IsOpen);
        using var typography = new TypographyScaleSnapshot(dialog, textScale);
        context.Flush();

        var surface = dialog.GetVisualDescendants().OfType<DialogSurface>().Single();
        var message = surface.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("dialog-message"));
        var cancel = dialog.FindControl<Button>("SafeActionButton")!;
        var messageBottom = message.TranslatePoint(new Point(0, message.Bounds.Height), surface)!.Value;
        var cancelTop = cancel.TranslatePoint(default, surface)!.Value;

        Assert.Equal(440, surface.Bounds.Width);
        Assert.True(cancelTop.Y - messageBottom.Y >= 24);
        Assert.True(message.IsEffectivelyVisible);
        Assert.True(cancel.IsEffectivelyVisible);
        Assert.True(cancelTop.Y + cancel.Bounds.Height <= surface.Bounds.Height);
    }

    [AvaloniaTheory]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.Japanese)]
    public void ShortConfirmations_KeepActionsInsideSurfaceWithLargerText(string language)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        context.Window.Show();

        var vm = context.ViewModel;
        (Action Show, Action Hide, double Width)[] confirmations =
        [
            (vm.Dialogs.ShowStopConfirm, () => vm.Dialogs.StopConfirm.IsVisible = false, 440),
            (vm.Dialogs.ShowDownloadRunningCloseConfirm, () => vm.Dialogs.DownloadRunningCloseConfirm.IsVisible = false, 540),
            (() => vm.Settings.IsUnsavedChangesVisible = true, () => vm.Settings.IsUnsavedChangesVisible = false, 440),
            (() => vm.ResourcePanel.DiscardChangesConfirm.Show(vm.Shell.I18n[LocalizationKeys.ResourcePanelUnsavedChangesMessage]),
                () => vm.ResourcePanel.DiscardChangesConfirm.IsVisible = false, 440),
            (() => vm.Dialogs.ShowSetupWizardExitConfirmCommand.Execute(null), () => vm.Dialogs.SetupWizardExitConfirm.IsVisible = false, 440)
        ];

        foreach (var (show, hide, width) in confirmations)
        {
            show();
            context.Flush();
            var dialog = context.Single<ConfirmDialog>(c => c.IsOpen);
            using (new TypographyScaleSnapshot(dialog, 1.5))
            {
                context.Flush();
                var surface = dialog.GetVisualDescendants().OfType<DialogSurface>().Single();
                var confirm = dialog.FindControl<Button>(dialog.IsDangerConfirm ? "DangerActionButton" : "PrimaryActionButton")!;
                var cancel = dialog.FindControl<Button>("SafeActionButton")!;
                var confirmStart = confirm.TranslatePoint(default, surface)!.Value;
                var cancelEnd = cancel.TranslatePoint(new Point(cancel.Bounds.Width, cancel.Bounds.Height), surface)!.Value;
                Assert.Equal(width, surface.Bounds.Width);
                Assert.True(confirm.IsEffectivelyVisible);
                Assert.True(cancel.IsEffectivelyVisible);
                Assert.InRange(confirmStart.X, 28, surface.Bounds.Width);
                Assert.InRange(cancelEnd.X, confirmStart.X, surface.Bounds.Width - 28);
                Assert.InRange(cancelEnd.Y, 0, surface.Bounds.Height);
            }
            hide();
            context.Flush();
        }
    }

    private static GameOperationPanelMode ParsePanelMode(string panelMode) => panelMode switch
    {
        "install" => GameOperationPanelMode.Install,
        "progress" => GameOperationPanelMode.Progress,
        "control" => GameOperationPanelMode.Control,
        _ => throw new ArgumentOutOfRangeException(nameof(panelMode))
    };

    [AvaloniaTheory]
    [InlineData("install")]
    [InlineData("progress")]
    [InlineData("control")]
    public void MainWindow_AtMinimumWindowSize_RemoteContentDoesNotOverlapOperationPanel(string panelMode)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.ViewModel.RemoteContent.IsPanelVisible = true;
        context.ViewModel.Operations.PanelMode = ParsePanelMode(panelMode);
        context.ShowAndFlush();

        var remotePanel = context.ByClass<Border>("remote-surface");
        var operationPanel = context.ByClass<Border>("operation-surface");
        Assert.True(remotePanel.IsEffectivelyVisible);
        Assert.True(remotePanel.Bounds.Bottom <= operationPanel.Bounds.Top,
            $"Remote panel bottom {remotePanel.Bounds.Bottom} overlaps operation panel top {operationPanel.Bounds.Top}.");
    }

    [AvaloniaTheory]
    [InlineData("install", 1, 1)]
    [InlineData("progress", 1, 1)]
    [InlineData("control", 1, 1)]
    public void MainWindow_AtMinimumWindowSize_KeepsOperationActionsInsideWindow(
        string panelMode, int expectedActionCount, int expectedPrimaryActionCount)
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.Current.StatusDetailMode = StatusDetailModes.Compact;
        context.SetSize(1024, 640);
        context.ViewModel.Operations.PanelMode = ParsePanelMode(panelMode);
        context.ViewModel.Operations.CanPauseOperation = panelMode == "progress";
        context.ShowAndFlush();

        var actions = context.All<Control>()
            .Where(c => c.IsEffectivelyVisible && (c.Classes.Contains("primary-operation") || c.Classes.Contains("secondary-operation"))).ToArray();
        Assert.Equal(expectedActionCount, actions.Length);
        Assert.Equal(expectedPrimaryActionCount, actions.Count(c => c.Classes.Contains("primary-operation")));
        Assert.All(actions, c => { Assert.True(c.IsEffectivelyVisible); AssertControlInsideWindow(c, context.Window); });
    }

    [AvaloniaTheory]
    [InlineData(1300, 754)]
    [InlineData(1024, 640)]
    public void MainWindow_InstallPanel_AtDefaultAndMinimumWindowSizes_KeepsPathAndActionsReachable(double width, double height)
    {
        using var context = CreateContext();
        context.SetSize(width, height);
        context.ViewModel.Shell.IsBusy = false;
        context.ViewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot
        { RuntimeState = LauncherRuntimeState.NotInstalled, LocalGame = new LocalInstallationState { GamePath = @"D:\Games\BlueArchive_JP" } });
        context.ViewModel.Operations.OpenInstallPreparationCommand.Execute(null);
        context.ShowAndFlush();

        var surface = context.ByName<DialogSurface>("GameTaskSurface");
        var path = surface.GetVisualDescendants().OfType<TextBox>().Single(c => c.IsEffectivelyVisible && c.Text == context.ViewModel.Operations.TaskPath);
        AssertControlInsideWindow(path, context.Window);
        var actions = surface.GetVisualDescendants().OfType<Button>().Where(c => c.IsEffectivelyVisible).ToArray();
        Assert.NotEmpty(actions);
        Assert.All(actions, a => AssertControlInsideWindow(a, context.Window));
    }

    [AvaloniaTheory]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public void MainWindow_InstallButton_CombinesDiskSpaceCommandAndBusyBinding(bool isBlockedByDiskSpace, bool isBusy, bool expectedEnabled)
    {
        using var context = CreateContext();
        context.ViewModel.Shell.IsBusy = false;
        context.ViewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot
        { RuntimeState = LauncherRuntimeState.NotInstalled, LocalGame = new LocalInstallationState { GamePath = @"D:\Games\BlueArchive_JP" } });
        context.ViewModel.Operations.OpenInstallPreparationCommand.Execute(null);
        context.ViewModel.Shell.IsInstallBlockedByDiskSpace = isBlockedByDiskSpace;
        context.ViewModel.Shell.IsBusy = isBusy;
        context.ShowAndFlush();

        Assert.Equal(expectedEnabled, context.ByCommand(context.ViewModel.Operations.ConfirmInstallCommand).IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void MainWindow_SettingsButtonHasBoundCommandAndAutomationName()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var button = context.ByClass<Button>("settings");
        Assert.Same(context.ViewModel.WindowChrome.ToggleSettingsCommand, button.Command);
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));

        button.Command!.Execute(button.CommandParameter);
        context.Flush();
        Assert.True(context.ViewModel.WindowChrome.IsSettingsVisible);
    }

    [AvaloniaFact]
    public void MainWindow_WhenEscapeRouteIsInvoked_ClosesSettingsOverlay()
    {
        using var context = CreateContext();
        context.Window.Show();
        var vm = context.ViewModel;
        vm.Dialogs.DownloadRunningCloseConfirm.IsVisible = false;
        vm.Dialogs.StopConfirm.IsVisible = false;
        vm.Settings.IsUnsavedChangesVisible = false;
        vm.Dialogs.RepairConfirm.IsVisible = false;
        vm.Dialogs.ResourcePanelSourceConfirm.IsVisible = false;
        vm.Operations.Uninstall.CloseCommand.Execute(null);
        vm.Dialogs.IsNoticeDialogVisible = false;
        vm.ResourcePanel.IsResourcePanelVisible = false;
        vm.WindowChrome.IsSettingsVisible = true;
        context.Flush();

        Assert.True(vm.TryHandleEscape());
        context.Flush();
        Assert.False(vm.WindowChrome.IsSettingsVisible);
    }

    [AvaloniaFact]
    public void MainWindow_CloseCommand_WhenConfiguredToMinimize_UsesWindowFallback()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings { CloseBehavior = CloseBehaviors.Minimize });
        context.Window.Show();
        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public void MainWindow_WindowStateSetting_RestoresAndCapturesNormalWindowBounds()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.Window.ApplySavedWindowState(new LauncherSettings
        {
            RememberWindowPositionAndSize = true,
            WindowPositionX = 120, WindowPositionY = 240, WindowWidth = 1200, WindowHeight = 700
        });
        Assert.Equal(new PixelPoint(120, 240), context.Window.Position);
        Assert.Equal(1200, context.Window.Width);
        Assert.Equal(700, context.Window.Height);

        var captured = new LauncherSettings { RememberWindowPositionAndSize = true };
        var geometry = context.Window.TryCaptureGeometry();
        Assert.True(geometry.HasValue);
        geometry.Value.ApplyTo(captured);
        Assert.Equal((120, 240, 1200d, 700d), (captured.WindowPositionX, captured.WindowPositionY, captured.WindowWidth, captured.WindowHeight));
    }

    [AvaloniaFact]
    public void MainWindow_WindowStateSetting_WhenDisabledLeavesBoundsUnchanged()
    {
        using var context = CreateContext();
        context.Window.Show();
        var (origPos, origW, origH) = (context.Window.Position, context.Window.Width, context.Window.Height);

        context.Window.ApplySavedWindowState(new LauncherSettings
        {
            RememberWindowPositionAndSize = false,
            WindowPositionX = 120, WindowPositionY = 240, WindowWidth = 1200, WindowHeight = 700
        });
        var captured = new LauncherSettings { RememberWindowPositionAndSize = false };
        var geometry = context.Window.TryCaptureGeometry();
        Assert.True(geometry.HasValue);
        geometry.Value.ApplyTo(captured);

        Assert.Equal((origPos, origW, origH), (context.Window.Position, context.Window.Width, context.Window.Height));
        Assert.Null(captured.WindowPositionX);
        Assert.Null(captured.WindowPositionY);
        Assert.Null(captured.WindowWidth);
        Assert.Null(captured.WindowHeight);
    }

    [AvaloniaFact]
    public void MainWindow_CloseCommand_WhenTrayIsConfigured_HidesWindow()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings { CloseBehavior = CloseBehaviors.Minimize });
        using var tray = AttachTestTray(context);
        context.Window.Show();
        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();
        Assert.False(context.Window.IsVisible);
        Assert.NotEqual(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public void MainWindow_LaunchMinimize_WhenTrayIsConfigured_HidesWindow()
    {
        using var context = CreateContext();
        using var tray = AttachTestTray(context);
        context.Window.Show();
        ((IGameOperationJourneyHost)context.ViewModel.Operations).Present(new GameOperationPresentation.Window(GameOperationWindowAction.Minimize));
        context.Flush();
        Assert.False(context.Window.IsVisible);
        Assert.NotEqual(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public void MainWindow_LaunchMinimize_WithoutTray_FallsBackToTaskbarMinimize()
    {
        using var context = CreateContext();
        context.Window.Show();
        ((IGameOperationJourneyHost)context.ViewModel.Operations).Present(new GameOperationPresentation.Window(GameOperationWindowAction.Minimize));
        context.Flush();
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public void MainWindow_LaunchExit_WhenCloseBehaviorIsMinimize_ClosesInsteadOfHidingToTray()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings { CloseBehavior = CloseBehaviors.Minimize });
        using var tray = AttachTestTray(context);
        context.ShowAndFlush();
        var closed = false;
        context.Window.Closed += (_, _) => closed = true;

        ((IGameOperationJourneyHost)context.ViewModel.Operations).Present(new GameOperationPresentation.Window(GameOperationWindowAction.Exit));
        context.Flush();
        Assert.True(closed);
        Assert.False(context.Window.IsVisible);
    }

    [AvaloniaFact]
    public void MainWindow_TitleBarMinimize_WhenTrayIsConfigured_StaysOnTaskbar()
    {
        using var context = CreateContext();
        using var tray = AttachTestTray(context);
        context.Window.Show();
        context.ViewModel.WindowChrome.MinimizeCommand.Execute(null);
        context.Flush();
        Assert.True(context.Window.IsVisible);
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public void MainWindow_WhenEscapeKeyIsPressed_ClosesSettingsOverlay()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var (isDirty, isUnsaved) = (context.ViewModel.Settings.IsSettingsDirty, context.ViewModel.Settings.IsUnsavedChangesVisible);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(context.ViewModel.WindowChrome.IsSettingsVisible,
            $"IsDirty={isDirty} IsUnsaved={isUnsaved} IsVisible={context.ViewModel.WindowChrome.IsSettingsVisible}");
    }

    [AvaloniaFact]
    public void MainWindow_WhenEscapeIsPressedWithDirtySettings_RoutesCloseThroughUnsavedConfirmation()
    {
        using var context = CreateContext();
        OpenSettings(context);
        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        Assert.True(context.ViewModel.Settings.IsSettingsDirty);

        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(context.ViewModel.WindowChrome.IsSettingsVisible);
        Assert.True(context.ViewModel.Settings.IsUnsavedChangesVisible);
    }

    [AvaloniaFact]
    public void MainWindow_WhenEscapeIsPressedInLogSearchBox_ClosesLogViewer()
    {
        using var context = CreateContext();
        context.Window.Show();
        ShowLogViewer(context);
        var searchBox = context.ByName<TextBox>("LogSearchBox");
        searchBox.Focus();
        context.Flush();
        Assert.True(searchBox.IsFocused);

        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(context.ViewModel.LogViewer.IsVisible);
    }

    [AvaloniaFact]
    public void ConfigureViewModel_WhenCalledAgain_UnsubscribesPreviousViewModel()
    {
        using var first = CreateContext();
        using var second = CreateContext();
        first.Window.ConfigureViewModel(second.ViewModel);
        first.Window.WindowState = WindowState.Normal;

        first.ViewModel.WindowChrome.MinimizeCommand.Execute(null);
        Assert.Equal(WindowState.Normal, first.Window.WindowState);
        second.ViewModel.WindowChrome.MinimizeCommand.Execute(null);
        Assert.Equal(WindowState.Minimized, first.Window.WindowState);
    }
}
