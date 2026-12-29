namespace Cafe.Launcher.HeadlessTests;

/// <summary>
/// ADR-040：确认框的默认按钮与焦点语义。
/// 默认按钮 = 非破坏性确认落在确认动作上，破坏性确认不设默认按钮（Enter 落回安全动作）。
/// </summary>
public sealed class ConfirmDialogHeadlessTests
{
    [AvaloniaFact]
    public void NonDangerConfirm_UsesTheConfirmActionAsDefaultButton()
    {
        var confirm = new RecorderCommand();
        using var host = CreateHost(new ConfirmDialog
        {
            IsOpen = true,
            ConfirmCommand = confirm,
            ConfirmText = "Repair",
            CancelText = "Cancel"
        });

        Assert.Same(confirm, host.Content.DefaultActionCommand);
        Assert.Same(FindButton(host.Content, "PrimaryActionButton"), FocusedElement(host.Window));

        RaiseEnter(host.Content);
        Assert.Equal(1, confirm.ExecuteCount);
    }

    [AvaloniaFact]
    public void DangerConfirm_LeavesEnterToTheSafeAction()
    {
        var confirm = new RecorderCommand();
        using var host = CreateHost(new ConfirmDialog
        {
            IsOpen = true,
            IsDangerConfirm = true,
            ConfirmCommand = confirm,
            ConfirmText = "Uninstall",
            CancelText = "Cancel"
        });

        Assert.Null(host.Content.DefaultActionCommand);
        Assert.Same(FindButton(host.Content, "SafeActionButton"), FocusedElement(host.Window));

        RaiseEnter(host.Content);
        Assert.Equal(0, confirm.ExecuteCount);
    }

    [AvaloniaFact]
    public void NonDangerConfirm_WhenTheCommandCannotExecute_IgnoresEnter()
    {
        var confirm = new RecorderCommand { CanExecuteResult = false };
        using var host = CreateHost(new ConfirmDialog
        {
            IsOpen = true,
            ConfirmCommand = confirm,
            ConfirmText = "Repair",
            CancelText = "Cancel"
        });

        RaiseEnter(host.Content);
        Assert.Equal(0, confirm.ExecuteCount);
    }

    [AvaloniaFact]
    public void NonDangerConfirm_WhenTheDefaultButtonHasFocus_EnterExecutesExactlyOnce()
    {
        var confirm = new RecorderCommand();
        using var host = CreateHost(new ConfirmDialog
        {
            IsOpen = true,
            ConfirmCommand = confirm,
            ConfirmText = "Repair",
            CancelText = "Cancel"
        });

        Assert.True(FindButton(host.Content, "PrimaryActionButton").IsFocused);
        PressEnter(host.Window);

        Assert.Equal(1, confirm.ExecuteCount);
    }

    private static void PressEnter(Window window)
    {
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, string.Empty);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, string.Empty);
        Dispatcher.UIThread.RunJobs();
    }

    private static void RaiseEnter(ConfirmDialog dialog)
    {
        dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Dispatcher.UIThread.RunJobs();
    }

    private static Button FindButton(ConfirmDialog dialog, string name) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name);

    private static object? FocusedElement(Window window) =>
        window.FocusManager?.GetFocusedElement();

    private static HeadlessWindowHost<ConfirmDialog> CreateHost(ConfirmDialog dialog)
    {
        var window = new Window { Content = dialog, Width = 640, Height = 480 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        dialog.FocusInitialAction();
        Dispatcher.UIThread.RunJobs();
        return new HeadlessWindowHost<ConfirmDialog>(window, dialog);
    }
}
