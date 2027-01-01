using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class MainWindowSnackbarOverlay : UserControl
{
    public MainWindowSnackbarOverlay()
    {
        InitializeComponent();
    }

    private void OnInteractionChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SnackbarMessage message } card && DataContext is MainWindowViewModel vm)
            vm.Snackbars.SetInteraction(message, card.IsPointerOver || card.IsKeyboardFocusWithin);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsKeyboardFocusWithin && DataContext is MainWindowViewModel vm
            && vm.Snackbars.Current is { } message)
        {
            vm.Snackbars.Dismiss(message);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
