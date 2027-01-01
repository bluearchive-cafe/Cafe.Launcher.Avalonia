using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

/// <summary>非模态任务卡片；由窗口可见性与模态层交互状态共同决定结果通知的投递方式。</summary>
internal partial class GameTaskCard : UserControl
{
    private Window? window;
    private MainWindowViewModel? owner;

    public GameTaskCard() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != DataContextProperty || window is null) return;
        Observe(DataContext as MainWindowViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        window = TopLevel.GetTopLevel(this) as Window;
        if (window is not null) window.PropertyChanged += OnWindowChanged;
        Observe(DataContext as MainWindowViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (window is not null) window.PropertyChanged -= OnWindowChanged;
        Observe(null);
        window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Observe(MainWindowViewModel? next)
    {
        if (owner is not null)
        {
            owner.ModalHost.PropertyChanged -= OnModalChanged;
            owner.LogExport.PropertyChanged -= OnModalChanged;
            owner.Settings.PropertyChanged -= OnModalChanged;
            owner.Operations.SetTaskSurfaceVisibility(false, false);
        }
        owner = next;
        if (owner is null) return;
        owner.ModalHost.PropertyChanged += OnModalChanged;
        owner.LogExport.PropertyChanged += OnModalChanged;
        owner.Settings.PropertyChanged += OnModalChanged;
        UpdateVisibility();
    }

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.IsActiveProperty || e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) UpdateVisibility();
    }

    private void OnModalChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModalHostViewModel.Top) or nameof(Features.Diagnostics.LogExportDialogViewModel.IsExporting)
            or nameof(Features.Settings.SettingsViewModel.IsSaving)) UpdateVisibility();
    }

    private void UpdateVisibility() => owner?.Operations.SetTaskSurfaceVisibility(
        window is { IsVisible: true, IsActive: true } && window.WindowState != WindowState.Minimized,
        owner.ModalHost.IsBaseLayerInteractive,
        !owner.ModalHost.CanRevealTask || owner.LogExport.IsExporting || owner.Settings.IsSaving);
}
