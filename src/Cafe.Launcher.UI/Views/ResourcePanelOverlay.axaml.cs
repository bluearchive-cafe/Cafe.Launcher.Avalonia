using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

internal partial class ResourcePanelOverlay : UserControl
{
    private ResourcePanelViewModel? panel;
    private Control? lastFocus;

    public ResourcePanelOverlay()
    {
        InitializeComponent();
        // 确认框会禁用整个面板，焦点在上层开始记录前就可能被清空。
        ResourceSurface.GotFocus += (_, e) => lastFocus = e.Source as Control;
        ResourceSurface.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsEffectivelyEnabledProperty && e.NewValue is true)
                Dispatcher.UIThread.Post(RestoreFocus, DispatcherPriority.Background);
        };
        AttachedToVisualTree += (_, _) => BindPanel(DataContext);
        DetachedFromVisualTree += (_, _) => BindPanel(null);
        DataContextChanged += (_, _) => BindPanel(this.IsAttachedToVisualTree() ? DataContext : null);
    }

    private void BindPanel(object? context)
    {
        lastFocus = null;
        if (panel is not null) panel.PropertyChanged -= OnPanelChanged;
        panel = (context as MainWindowViewModel)?.ResourcePanel;
        if (panel is not null) panel.PropertyChanged += OnPanelChanged;
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ResourcePanelViewModel.IsUidPage) or nameof(ResourcePanelViewModel.IsResourcePanelVisible)
            or nameof(ResourcePanelViewModel.IsResourcePanelBusy))
        {
            lastFocus = null;
            Dispatcher.UIThread.Post(FocusPage, DispatcherPriority.Background);
        }
    }

    private void RestoreFocus()
    {
        if (panel is { IsResourcePanelVisible: true, IsResourcePanelBusy: false } && !ResourceSurface.IsKeyboardFocusWithin
            && lastFocus is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true })
            lastFocus.Focus(NavigationMethod.Unspecified);
    }

    private void FocusPage()
    {
        if (panel is not { IsResourcePanelVisible: true, IsResourcePanelBusy: false } || !ResourceSurface.IsEffectivelyEnabled)
            return;

        ResourceSurface.ScrollToTop();
        Control target = panel.IsUidPage
            ? panel.ShowUidInput ? ManualUidInput : AutoUidButton
            : panel.IsResourcePanelUidPresent ? ManageUidButton : RefreshResourcesButton;
        target.Focus(NavigationMethod.Unspecified);
    }
}
