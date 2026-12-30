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
    public void UninstallDialog_WhileExecuting_GreysOutTheCloseButtonAndSaysWhy()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.Window.Show();
        var uninstall = context.ViewModel.Operations.Uninstall;
        uninstall.Open(UninstallSnapshot());
        Dispatcher.UIThread.RunJobs();

        var surface = context.Window.GetVisualDescendants()
            .OfType<DialogSurface>()
            .Single(control => control.Name == "UninstallSurface");
        var close = surface.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_CloseButton");
        Assert.True(close.IsEnabled);
        Assert.Equal(context.ViewModel.Shell.I18n["close"], uninstall.CloseToolTip);

        uninstall.BeginExecution();
        Dispatcher.UIThread.RunJobs();

        Assert.False(close.IsEnabled);
        Assert.Equal(context.ViewModel.Shell.I18n["uninstallCloseBusy"], uninstall.CloseToolTip);
        uninstall.Complete(new GameOperationResult { Success = true });
        Dispatcher.UIThread.RunJobs();
        Assert.True(close.IsEnabled);
    }

    private static LauncherStatusSnapshot UninstallSnapshot() => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = new LocalInstallationState { GamePath = @"D:\YostarGames\BlueArchive_JP" }
    };
}
