using System;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

/// <summary>管理阶段焦点和窗口剪贴板；退出权限和 Escape 均由特性命令判定。</summary>
internal partial class UninstallDialog : UserControl
{
    private UninstallDialogViewModel? presentation;

    public UninstallDialog()
    {
        InitializeComponent();
        DataContextChanged += OnContextChanged;
        DetachedFromVisualTree += (_, _) => Subscribe(null);
        AttachedToVisualTree += (_, _) => OnContextChanged(this, EventArgs.Empty);
    }

    private void OnContextChanged(object? sender, EventArgs e) =>
        Subscribe((DataContext as MainWindowViewModel)?.Operations.Uninstall);

    private async void OnCopyLeftoversClick(object? sender, RoutedEventArgs e)
    {
        if (presentation is { } dialog)
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            await dialog.CopyLeftoversAsync(clipboard is null ? null : text => clipboard.SetTextAsync(text));
        }
    }

    private void Subscribe(UninstallDialogViewModel? next)
    {
        if (ReferenceEquals(presentation, next))
        {
            return;
        }
        if (presentation is not null)
        {
            presentation.PropertyChanged -= OnPresentationChanged;
        }
        presentation = next;
        if (presentation is not null)
        {
            presentation.PropertyChanged += OnPresentationChanged;
        }
    }

    private void OnPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UninstallDialogViewModel.IsVisible))
        {
            Dispatcher.UIThread.Post(presentation?.IsVisible == true ? FocusPhase : RestoreOperationFocus, DispatcherPriority.Background);
        }
        else if (e.PropertyName == nameof(UninstallDialogViewModel.State)
            && presentation?.State is UninstallDialogState.Scanning or UninstallDialogState.Completed or UninstallDialogState.Failed)
        {
            // 只在进入执行页或结果页时移动焦点，后续进度更新不打断键盘操作。
            Dispatcher.UIThread.Post(FocusPhase, DispatcherPriority.Background);
        }
    }

    private void FocusPhase()
    {
        if (presentation?.IsVisible != true)
        {
            return;
        }
        UninstallSurface.ScrollToTop();
        Control target = presentation.IsConfirmation ? UninstallCancelButton
            : presentation.IsResult ? UninstallDoneButton : UninstallSurface;
        target.Focus(NavigationMethod.Unspecified);
    }

    private void RestoreOperationFocus()
    {
        if (DataContext is not MainWindowViewModel vm || !vm.ModalHost.IsBaseLayerInteractive)
        {
            return;
        }
        var window = TopLevel.GetTopLevel(this);
        if (window?.FocusManager?.GetFocusedElement() is Control { IsEffectivelyVisible: true, IsEnabled: true })
        {
            return;
        }
        window?.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Classes.Contains("primary-operation") && button.IsEffectivelyVisible && button.IsEnabled)
            ?.Focus(NavigationMethod.Unspecified);
    }
}
