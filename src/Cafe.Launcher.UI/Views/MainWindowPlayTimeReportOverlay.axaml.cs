using Avalonia.Controls;
using Avalonia.Input;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Views;

/// <summary>独立游戏报告面板的代码隐藏：将柱状图的悬停与键盘聚焦状态同步至图表头实时读数。</summary>
internal partial class MainWindowPlayTimeReportOverlay : UserControl
{
    public MainWindowPlayTimeReportOverlay() => InitializeComponent();

    private void OnBarPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: PlayTimeBar bar } && DataContext is MainWindowViewModel vm)
        {
            vm.Tools.HoveredBar = bar;
        }
    }

    private void OnBarPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Control { DataContext: PlayTimeBar bar }
            && DataContext is MainWindowViewModel vm
            && Equals(vm.Tools.HoveredBar, bar))
        {
            vm.Tools.HoveredBar = null;
        }
    }

    private void OnBarGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is Control { DataContext: PlayTimeBar bar } && DataContext is MainWindowViewModel vm)
        {
            vm.Tools.HoveredBar = bar;
        }
    }

    private void OnBarLostFocus(object? sender, FocusChangedEventArgs e)
    {
        if (sender is Control { DataContext: PlayTimeBar bar }
            && DataContext is MainWindowViewModel vm
            && Equals(vm.Tools.HoveredBar, bar))
        {
            vm.Tools.HoveredBar = null;
        }
    }
}
