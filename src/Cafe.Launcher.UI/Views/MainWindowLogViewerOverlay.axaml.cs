using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class MainWindowLogViewerOverlay : UserControl
{
    public MainWindowLogViewerOverlay()
    {
        InitializeComponent();
    }

    private async void OnCopyDetailsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LogEntryDisplay entry } && DataContext is MainWindowViewModel vm)
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            await vm.LogViewer.CopyDetailsAsync(entry, clipboard is null ? null : text => clipboard.SetTextAsync(text));
        }
    }
}
