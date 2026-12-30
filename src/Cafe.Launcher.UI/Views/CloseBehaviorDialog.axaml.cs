using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class CloseBehaviorDialog : UserControl
{
    private CloseBehaviorPromptViewModel? observedPrompt;

    public CloseBehaviorDialog()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => Unsubscribe();
        AddHandler(KeyDownEvent, OnDialogKeyDown, RoutingStrategies.Bubble);
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        Unsubscribe();
        if (DataContext is MainWindowViewModel viewModel)
        {
            observedPrompt = viewModel.Dialogs.CloseBehaviorPrompt;
            observedPrompt.PropertyChanged += OnPromptPropertyChanged;
        }
    }

    private void Unsubscribe()
    {
        if (observedPrompt is not null)
        {
            observedPrompt.PropertyChanged -= OnPromptPropertyChanged;
            observedPrompt = null;
        }
    }

    private void OnPromptPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CloseBehaviorPromptViewModel.IsVisible)
            && observedPrompt?.IsVisible == true)
        {
            Dispatcher.UIThread.Post(FocusInitialAction, DispatcherPriority.Background);
        }
    }

    internal void FocusInitialAction()
    {
        this.FindControl<Button>("PrimaryActionButton")?.Focus(NavigationMethod.Unspecified);
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || observedPrompt is not { IsVisible: true })
        {
            return;
        }

        if (observedPrompt.ConfirmCommand.CanExecute(null))
        {
            observedPrompt.ConfirmCommand.Execute(null);
            e.Handled = true;
        }
    }
}
