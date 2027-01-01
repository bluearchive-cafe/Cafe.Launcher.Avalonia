using Avalonia.Input.Platform;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void UninstallDialog_WhenOpened_FocusesCancelAndEnterDoesNotDelete()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        context.ViewModel.Operations.Uninstall.Open(new LauncherStatusSnapshot());
        Dispatcher.UIThread.RunJobs();
        var focused = Assert.IsType<Button>(context.Window.FocusManager!.GetFocusedElement());
        Assert.Equal("UninstallCancelButton", focused.Name);
        context.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
        context.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.ViewModel.Operations.Uninstall.IsVisible);
        Assert.False(context.ViewModel.Operations.IsUninstallExecuting);
    }

    [AvaloniaFact]
    public void UninstallDialog_TabNavigationCyclesWithinTheVisibleModal()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        context.ViewModel.Operations.Uninstall.Open(UninstallSnapshot());
        Dispatcher.UIThread.RunJobs();
        var surface = context.Window.GetVisualDescendants().OfType<DialogSurface>().Single(control => control.Name == "UninstallSurface");
        for (int index = 0; index < 16; index++)
        {
            var modifiers = index < 8 ? RawInputModifiers.None : RawInputModifiers.Shift;
            context.Window.KeyPress(Key.Tab, modifiers, PhysicalKey.Tab, "");
            context.Window.KeyRelease(Key.Tab, modifiers, PhysicalKey.Tab, "");
            Dispatcher.UIThread.RunJobs();
            var focused = Assert.IsAssignableFrom<Control>(context.Window.FocusManager!.GetFocusedElement());
            Assert.True(focused.IsEffectivelyVisible);
            Assert.True(focused == surface || focused.GetVisualAncestors().Contains(surface));
        }
        context.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
        context.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
        Dispatcher.UIThread.RunJobs();
        Assert.False(context.ViewModel.Operations.Uninstall.IsVisible);
    }

    [AvaloniaFact]
    public void UninstallDialog_WhileExecuting_BlocksEscapeAndWindowCloseButAllowsMinimize()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var uninstall = context.ViewModel.Operations.Uninstall;
        uninstall.Open(new LauncherStatusSnapshot());
        uninstall.BeginExecution();
        Dispatcher.UIThread.RunJobs();
        Assert.True(context.ViewModel.TryHandleEscape());
        Assert.True(uninstall.IsVisible);
        Assert.False(context.Provider.GetRequiredService<LauncherPresentationSession>().CanShutdown);
        var closed = false;
        context.Window.Closed += (_, _) => closed = true;
        context.ViewModel.WindowChrome.CloseCommand.Execute(null);
        context.ViewModel.WindowChrome.RequestShutdown();
        context.Window.Close();
        Assert.False(closed);
        context.ViewModel.WindowChrome.MinimizeCommand.Execute(null);
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
        uninstall.Complete(new GameOperationResult { Success = true });
        Assert.True(context.Provider.GetRequiredService<LauncherPresentationSession>().CanShutdown);
        context.Window.Close();
        Assert.True(closed);
    }

    [AvaloniaFact]
    public void UninstallDialog_WhileExecuting_HidesCloseAndKeepsMinimizeAvailableFromKeyboard()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var uninstall = context.ViewModel.Operations.Uninstall;
        uninstall.Open(UninstallSnapshot());
        Dispatcher.UIThread.RunJobs();

        var surface = context.ByName<DialogSurface>("UninstallSurface");
        var close = context.ByName<Button>("UninstallCloseButton");
        var minimize = context.ByName<Button>("UninstallMinimizeButton");
        Assert.True(close.IsEffectivelyVisible);
        Assert.Same(uninstall.CloseCommand, close.Command);
        Assert.False(minimize.IsEffectivelyVisible);

        uninstall.BeginExecution();
        Dispatcher.UIThread.RunJobs();

        Assert.False(close.IsEffectivelyVisible);
        Assert.True(minimize.IsEffectivelyVisible);
        Assert.Same(surface, context.Window.FocusManager!.GetFocusedElement());
        context.PressKey(Key.Tab, PhysicalKey.Tab);
        Assert.Same(minimize, context.Window.FocusManager.GetFocusedElement());
        uninstall.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.Uninstalling, Progress = 47 });
        context.Flush();
        Assert.Same(minimize, context.Window.FocusManager.GetFocusedElement());
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
        uninstall.Complete(new GameOperationResult { Success = true });
        context.Flush();
        Assert.Equal(WindowState.Minimized, context.Window.WindowState);
        Assert.True(uninstall.IsVisible);
        Assert.True(close.IsVisible);
        Assert.False(minimize.IsVisible);
    }

    [AvaloniaFact]
    public void UninstallDialog_LongGamePath_WrapsInsideBasicSurfaceWithFixedHeaderAndActions()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var snapshot = UninstallSnapshot(@"D:\" + new string('a', 700) + @"\BlueArchive_JP");
        var dialog = context.ViewModel.Operations.Uninstall;
        dialog.Open(snapshot);
        context.Flush();
        var surface = context.ByName<DialogSurface>("UninstallSurface");
        var path = context.ByName<SelectableTextBlock>("UninstallGamePath");
        var open = context.ByName<Button>("UninstallOpenFolderButton");
        var scroll = surface.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "PART_ScrollViewer");
        Assert.Equal(DialogSurfaceForm.Basic, surface.Form);
        Assert.Equal(440, surface.Bounds.Width);
        Assert.InRange(surface.Bounds.Height, 1, 480);
        Assert.Equal(new CornerRadius(28), surface.CornerRadius);
        Assert.Equal(dialog.Title, AutomationProperties.GetName(surface));
        var title = surface.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("dialog-title"));
        var warning = scroll.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == context.ViewModel.Shell.I18n["uninstallScopeDescription"]);
        Assert.Equal(warning.TranslatePoint(default, surface)!.Value.X, title.TranslatePoint(default, surface)!.Value.X);
        Assert.Equal(dialog.GamePath, path.Text);
        Assert.Equal(TextWrapping.Wrap, path.TextWrapping);
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        Assert.Same(dialog.OpenFolderCommand, open.Command);
        Assert.Equal(context.ViewModel.Shell.I18n["gameOpenFolder"], AutomationProperties.GetName(open));
        Assert.Equal(OperatingSystem.IsLinux(), context.ByName<CheckBox>("CompatibilityOption").IsEffectivelyVisible);
        Assert.DoesNotContain(scroll, context.ByName<Button>("UninstallCloseButton").GetVisualAncestors());
        Assert.DoesNotContain(scroll, context.ByName<Button>("UninstallCancelButton").GetVisualAncestors());
        var point = new Point(20, 100);
        context.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        context.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        context.Flush();
        Assert.True(dialog.IsVisible);
        Assert.True(context.ByName<Button>("UninstallCloseButton").Focus());
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public void UninstallDialog_ReopenedImmediately_ShowsDeletionWarningAndFocusesCancel()
    {
        using var context = CreateContext();
        context.Window.Show();
        var snapshot = UninstallSnapshot(@"D:\" + new string('a', 700) + @"\BlueArchive_JP");
        var dialog = context.ViewModel.Operations.Uninstall;
        dialog.Open(snapshot);
        context.Flush();
        var surface = context.ByName<DialogSurface>("UninstallSurface");
        var scroll = surface.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "PART_ScrollViewer");
        scroll.ScrollToEnd();
        context.Flush();
        Assert.True(scroll.Offset.Y > 0);

        dialog.CloseCommand.Execute(null);
        dialog.Open(snapshot);
        context.Flush();
        Assert.Equal(0, scroll.Offset.Y);
        Assert.True(surface.IsEffectivelyVisible);
        Assert.Same(context.ByName<Button>("UninstallCancelButton"), context.Window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public async Task UninstallDialog_Leftovers_ExpandsAndCopiesEveryPathWithTemporaryFeedback()
    {
        using var theme = ThemeVariantSnapshot.Capture(ThemeVariant.Dark);
        using var context = CreateContext();
        context.Provider.GetRequiredService<ThemeApplier>().ApplyThemeMode(ThemeModes.Dark);
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var dialog = context.ViewModel.Operations.Uninstall;
        dialog.Open(UninstallSnapshot());
        dialog.BeginExecution();
        var paths = Enumerable.Range(0, 30).Select(i => $@"D:\Game\{i}.bin").ToArray();
        dialog.Complete(new GameOperationResult
        {
            Success = true, AffectedFileCount = 12345, AffectedBytes = 2048,
            UninstallDetails = new UninstallResultDetails(paths, "custom-prefix")
        });
        context.Flush();
        Assert.True(context.ByName<Grid>("UninstallMetrics").IsEffectivelyVisible);
        Assert.True(context.ByName<Button>("UninstallViewLogsButton").IsEffectivelyVisible);
        Assert.Same(context.ByName<Button>("UninstallDoneButton"), context.Window.FocusManager!.GetFocusedElement());
        var expander = context.ByName<Expander>("UninstallLeftovers");
        Assert.True(expander.IsEffectivelyVisible);
        Assert.False(expander.IsExpanded);
        Assert.Equal(dialog.LeftoversSummary, expander.Header);
        expander.IsExpanded = true;
        context.Flush();
        var expected = string.Join(Environment.NewLine, paths);
        var text = context.ByName<SelectableTextBlock>("UninstallLeftoverPaths");
        Assert.True(text.IsEffectivelyVisible);
        Assert.Equal(expected, text.Text);
        var copy = context.ByName<Button>("CopyLeftoversButton");
        Assert.True(copy.Focus());
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        await HeadlessTestHost.WaitUntilAsync(() => dialog.Copy.Copied, TimeSpan.FromSeconds(3));
        Assert.Equal(Material.Icons.MaterialIconKind.Check, dialog.Copy.Icon);
        Assert.Equal(expected, await context.Window.Clipboard!.TryGetTextAsync());
        Assert.Equal(context.ViewModel.Shell.I18n["uninstallCopied"], AutomationProperties.GetName(copy));
        await HeadlessTestHost.WaitUntilAsync(() => !dialog.Copy.Copied, TimeSpan.FromSeconds(4));
        Assert.Equal(Material.Icons.MaterialIconKind.ContentCopy, dialog.Copy.Icon);
        Assert.Equal(context.ViewModel.Shell.I18n["uninstallCopyPaths"], AutomationProperties.GetName(copy));
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(dialog.IsVisible);
        Assert.False(expander.IsExpanded);
    }

    [AvaloniaFact]
    public void UninstallDialog_Failed_ShowsReasonAndLogsWithCloseFocused()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var dialog = context.ViewModel.Operations.Uninstall;
        dialog.Open(UninstallSnapshot());
        dialog.BeginExecution();
        dialog.Complete(new GameOperationResult { Message = "access denied" });
        context.Flush();
        Assert.False(context.ByName<Grid>("UninstallMetrics").IsEffectivelyVisible);
        Assert.False(context.ByName<Expander>("UninstallLeftovers").IsEffectivelyVisible);
        Assert.True(context.ByName<Button>("UninstallViewLogsButton").IsEffectivelyVisible);
        Assert.Equal("access denied", context.ByClass<SelectableTextBlock>("uninstall-message").Text);
        var done = context.ByName<Button>("UninstallDoneButton");
        Assert.Same(done, context.Window.FocusManager!.GetFocusedElement());
        Assert.Equal(context.ViewModel.Shell.I18n["close"], done.Content);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(dialog.IsVisible);
    }

    private static LauncherStatusSnapshot UninstallSnapshot(string gamePath = @"D:\YostarGames\BlueArchive_JP") => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = new LocalInstallationState { GamePath = gamePath }
    };
}
