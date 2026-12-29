using Cafe.Launcher.Core.Models;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void LaunchSplitButton_ClickingEachPart_SeparatesLaunchFromManagement()
    {
        using var context = CreateContext();
        var split = ShowLaunchSplitButton(context);
        Assert.Same(context.ViewModel.Operations.PrimaryActionCommand, split.Command);
        var launches = 0;
        split.Command = new RelayCommand(() => launches++);
        var primary = split.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_PrimaryButton");
        var secondary = split.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_SecondaryButton");
        Assert.Equal(AutomationProperties.GetName(split), AutomationProperties.GetName(primary));
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.GameManagement], AutomationProperties.GetName(secondary));

        ClickLaunchPart(context, primary);
        Assert.Equal(1, launches);
        Assert.False(split.Flyout!.IsOpen);

        ClickLaunchPart(context, secondary);
        Assert.Equal(1, launches);
        var menu = Assert.IsType<MenuFlyout>(split.Flyout);
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Assert.Equal(6, items.Length);
        Assert.Same(context.ViewModel.Operations.RequestRepairCommand, items[3].Command);
        Assert.Same(context.ViewModel.Operations.RequestTerminateGameCommand, items[4].Command);
        Assert.Same(context.ViewModel.Operations.RequestUninstallCommand, items[5].Command);
        menu.Hide();
        Assert.Equal(1, launches);
    }

    [AvaloniaFact]
    public void LaunchSplitButton_Keyboard_ExecutesPrimaryAndOpensMenu()
    {
        using var context = CreateContext();
        var split = ShowLaunchSplitButton(context);
        var launches = 0;
        split.Command = new RelayCommand(() => launches++);
        Assert.True(split.Focus(NavigationMethod.Tab));
        Dispatcher.UIThread.RunJobs();

        context.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
        context.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "");
        Assert.Equal(1, launches);

        context.Window.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, "");
        context.Window.KeyRelease(Key.F4, RawInputModifiers.None, PhysicalKey.F4, "");
        Dispatcher.UIThread.RunJobs();
        Assert.True(split.Flyout!.IsOpen);
        Assert.Equal(1, launches);

        context.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
        context.Window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
        Dispatcher.UIThread.RunJobs();
        Assert.False(split.Flyout.IsOpen);
        Assert.True(split.IsFocused);
    }

    [AvaloniaFact]
    public void LaunchSplitButton_WhenBusy_DisablesBothParts()
    {
        using var context = CreateContext();
        var split = ShowLaunchSplitButton(context);
        var launches = 0;
        split.Command = new RelayCommand(() => launches++);
        context.ViewModel.Shell.IsBusy = true;
        Dispatcher.UIThread.RunJobs();
        Assert.False(split.IsEffectivelyEnabled);
        foreach (var part in split.GetVisualDescendants().OfType<Button>())
        {
            Assert.False(part.IsEffectivelyEnabled);
            ClickLaunchPart(context, part);
        }

        Assert.Equal(0, launches);
        Assert.False(split.Flyout!.IsOpen);
    }

    [AvaloniaFact]
    public async Task LaunchSplitButton_WhenGameRunning_PrimaryActionOpensTerminateConfirmation()
    {
        var monitor = new FakeGameSessionMonitor();
        var executor = new StubGameOperationExecutor
        {
            FindRunningGameResult = ["BlueArchive"]
        };
        using var context = CreateContext(
            executor,
            configure: services => services.AddSingleton<IGameSessionMonitor>(monitor));
        var split = ShowLaunchSplitButton(context);
        monitor.Transition(GameSessionState.Running);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(
            context.ViewModel.Shell.I18n[LocalizationKeys.TerminateGame],
            AutomationProperties.GetName(split));

        var primary = split.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_PrimaryButton");
        ClickLaunchPart(context, primary);
        if (context.ViewModel.Operations.PrimaryActionCommand.ExecutionTask is { } execution)
        {
            await execution;
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(context.ViewModel.Dialogs.TerminateGameConfirm.IsVisible);
        Assert.Equal(ModalKind.TerminateGameConfirmation, context.ViewModel.ModalHost.Top?.Kind);
    }

    [AvaloniaFact]
    public void UninstallProgress_WhenScanFinishes_SwitchesToDeterminateProgressAndShowsPercentage()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Operations.Uninstall.Open(new LauncherStatusSnapshot());
        context.ViewModel.Operations.Uninstall.BeginExecution();
        context.ViewModel.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Uninstall,
            Stage = GameOperationStage.UninstallScanning,
            IsRunning = true
        });
        Dispatcher.UIThread.RunJobs();
        var panel = context.Window.GetVisualDescendants().OfType<DialogSurface>()
            .Single(surface => surface.Name == "UninstallSurface");
        var bar = panel.GetVisualDescendants().OfType<ProgressBar>().Single();
        var percentage = panel.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Name == "UninstallPercentage");

        Assert.True(panel.IsEffectivelyVisible);
        Assert.True(bar.IsIndeterminate);
        Assert.False(percentage.IsVisible);

        context.ViewModel.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Uninstall,
            Stage = GameOperationStage.Uninstalling,
            Progress = 47,
            ProcessedEntryCount = 50,
            TotalEntryCount = 100,
            IsRunning = true
        });
        Dispatcher.UIThread.RunJobs();

        Assert.False(bar.IsIndeterminate);
        Assert.Equal(47, bar.Value);
        Assert.True(percentage.IsVisible);
        Assert.Equal("47%", percentage.Text);
        Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text == context.ViewModel.Operations.Uninstall.ProgressDetail && text.IsVisible);
        context.ViewModel.Operations.Uninstall.Complete(new GameOperationResult { Success = true });
    }

    private static SplitButton ShowLaunchSplitButton(TestContext context)
    {
        context.ViewModel.IsMotionReduced = true;
        context.ViewModel.Shell.IsBusy = false;
        context.ViewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.Ready });
        context.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return context.Window.GetVisualDescendants().OfType<SplitButton>().Single(button => button.IsEffectivelyVisible);
    }

    private static void ClickLaunchPart(TestContext context, Control part)
    {
        var center = part.TranslatePoint(new Point(part.Bounds.Width / 2, part.Bounds.Height / 2), context.Window)!.Value;
        context.Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        context.Window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
