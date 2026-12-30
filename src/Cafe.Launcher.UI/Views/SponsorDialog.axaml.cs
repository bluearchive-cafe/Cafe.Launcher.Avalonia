using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class SponsorDialog : UserControl
{
    private SponsorDialogViewModel? observedDialog;

    public SponsorDialog()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        Unsubscribe();
        if (DataContext is MainWindowViewModel viewModel)
        {
            observedDialog = viewModel.Dialogs.Sponsor;
            observedDialog.PropertyChanged += OnDialogPropertyChanged;
        }
    }

    private void Unsubscribe()
    {
        if (observedDialog is not null)
        {
            observedDialog.PropertyChanged -= OnDialogPropertyChanged;
            observedDialog = null;
        }
    }

    private void OnDialogPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SponsorDialogViewModel.IsVisible)
            && observedDialog?.IsVisible == true)
        {
            Dispatcher.UIThread.Post(FocusInitialAction, DispatcherPriority.Background);
        }
    }

    internal void FocusInitialAction()
    {
        this.FindControl<Button>("PrimaryActionButton")?.Focus(NavigationMethod.Unspecified);
    }
}
