using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.Diagnostics;

internal sealed record ErrorDetails(string Title, string Reason, string Suggestion, string TechnicalDetails);

internal sealed partial class ErrorDetailsDialogViewModel : ObservableObject, IModalContentViewModel
{
    [ObservableProperty] private bool isVisible;
    [ObservableProperty] private bool expanded;
    [ObservableProperty] private ErrorDetails? issue;
    public CopyFeedback Copy { get; } = new();

    [RelayCommand]
    private void Show(ErrorDetails? error)
    {
        if (error is null) return;
        Copy.Reset();
        Issue = error;
        Expanded = false;
        IsVisible = true;
    }

    [RelayCommand]
    private void Close() => IsVisible = false;
}
