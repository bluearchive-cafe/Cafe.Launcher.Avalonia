using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static SystemTrayService AttachTestTray(TestContext context)
    {
        var tray = new SystemTrayService(LauncherProfiles.Cafe, context.Window, new LocalizationService(), new TestTrayPlatform());
        context.Window.SetSystemTray(tray);
        return tray;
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
        Assert.Single(context.All<MainWindowSnackbarOverlay>());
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

    [AvaloniaFact]
    public void MainWindow_CloseCommand_WhenConfiguredToMinimize_UsesWindowFallback()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = true
        });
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
    public void MainWindow_CloseCommand_WhenTrayIsConfigured_HidesWindow()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = true
        });
        using var tray = AttachTestTray(context);
        context.Window.Show();
        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();
        Assert.False(context.Window.IsVisible);
        Assert.NotEqual(WindowState.Minimized, context.Window.WindowState);
    }

    [AvaloniaFact]
    public async Task MainWindow_FirstClose_PromptsAndPersistsSelectedBehavior()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = false
        });
        using var tray = AttachTestTray(context);
        context.ShowAndFlush();

        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();

        Assert.True(context.ViewModel.Dialogs.CloseBehaviorPrompt.IsVisible);
        Assert.True(context.Window.IsVisible);

        await context.ViewModel.Dialogs.CloseBehaviorPrompt.ConfirmCommand.ExecuteAsync(null);
        context.Flush();

        Assert.False(context.ViewModel.Dialogs.CloseBehaviorPrompt.IsVisible);
        Assert.False(context.Window.IsVisible);
        Assert.True(context.ViewModel.Settings.Editor.GetSavedSnapshot().CloseBehaviorConfirmed);
        Assert.Equal(CloseBehaviors.Minimize, context.ViewModel.Settings.Editor.GetSavedSnapshot().CloseBehavior);
    }

    [AvaloniaFact]
    public async Task MainWindow_FirstClose_WhenRememberUnchecked_AppliesChoiceWithoutPersisting()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = false
        });
        context.ShowAndFlush();
        var closed = false;
        context.Window.Closed += (_, _) => closed = true;

        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();

        context.ViewModel.Dialogs.CloseBehaviorPrompt.SelectedBehavior = CloseBehaviors.Exit;
        context.ViewModel.Dialogs.CloseBehaviorPrompt.RememberChoice = false;
        await context.ViewModel.Dialogs.CloseBehaviorPrompt.ConfirmCommand.ExecuteAsync(null);
        context.Flush();

        Assert.True(closed);
        Assert.False(context.ViewModel.Settings.Editor.GetSavedSnapshot().CloseBehaviorConfirmed);
        Assert.Equal(CloseBehaviors.Minimize, context.ViewModel.Settings.Editor.GetSavedSnapshot().CloseBehavior);
    }

    [AvaloniaFact]
    public void MainWindow_FirstClose_WhenEscapePressed_CancelsDialog()
    {
        using var context = CreateContext();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            CloseBehavior = CloseBehaviors.Minimize,
            CloseBehaviorConfirmed = false
        });
        context.ShowAndFlush();

        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.CloseBehaviorPrompt.IsVisible);

        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(context.ViewModel.Dialogs.CloseBehaviorPrompt.IsVisible);
        Assert.True(context.Window.IsVisible);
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
    public void MainWindow_WhenEscapeKeyIsPressed_ClosesSettingsOverlay()
    {
        using var context = CreateContext();
        OpenSettings(context);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(context.ViewModel.WindowChrome.IsSettingsVisible);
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
        context.ViewModel.LogViewer.IsVisible = true;
        context.Flush();
        var searchBox = context.ByName<TextBox>("LogSearchBox");
        searchBox.Focus();
        context.Flush();
        Assert.True(searchBox.IsFocused);

        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(context.ViewModel.LogViewer.IsVisible);
    }

    [AvaloniaFact]
    public void MainWindow_SocialActions_AlignLeftWithRemoteSurfaceAndSitLeftOfPlayTimeButton()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings());
        context.ViewModel.RemoteContent.IsPanelVisible = true;
        context.ViewModel.RemoteContent.HasRemoteContent = true;
        context.ViewModel.RemoteContent.SocialMediaItems.Add(new RemoteContentItem
        {
            Title = "YouTube",
            Url = "https://example.invalid/yt",
            SocialIconKind = "Youtube"
        });
        context.ShowAndFlush();

        var remoteSurface = context.Window.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Classes.Contains("remote-surface"));
        var socialActions = context.Window.GetVisualDescendants().OfType<StackPanel>()
            .Single(p => p.Classes.Contains("social-actions"));
        var playTimeButton = context.ByName<Button>("PlayTimeButton");

        var remoteLeft = remoteSurface.TranslatePoint(new Point(0, 0), context.Window)!.Value.X;
        var socialOrigin = socialActions.TranslatePoint(new Point(0, 0), context.Window)!.Value;
        var playTimeOrigin = playTimeButton.TranslatePoint(new Point(0, 0), context.Window)!.Value;

        Assert.Equal(Avalonia.Layout.Orientation.Horizontal, socialActions.Orientation);
        Assert.Equal(remoteLeft, socialOrigin.X, precision: 1);
        Assert.True(socialOrigin.X + socialActions.Bounds.Width <= playTimeOrigin.X);
    }
}
