using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class MainWindowLogExportOverlay : UserControl
{
    public MainWindowLogExportOverlay()
    {
        InitializeComponent();
    }

    private async void OnCopyPath(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || vm.LogExport.ExportedPath is not { } path) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        await vm.LogExport.Copy.WriteAsync(path, clipboard is null ? null : text => clipboard.SetTextAsync(text));
    }
}
