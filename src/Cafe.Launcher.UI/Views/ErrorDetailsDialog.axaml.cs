using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class ErrorDetailsDialog : UserControl
{
    public ErrorDetailsDialog()
    {
        InitializeComponent();
        OverlayFocusBehavior.RememberFocusWhenCovered(DetailsLayer);
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || vm.Dialogs.ErrorDetails.Issue is not { } issue) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        await vm.Dialogs.ErrorDetails.Copy.WriteAsync(issue.TechnicalDetails,
            clipboard is null ? null : text => clipboard.SetTextAsync(text));
    }
}
