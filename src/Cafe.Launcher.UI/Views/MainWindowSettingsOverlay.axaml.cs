using Avalonia.Controls;

namespace Cafe.Launcher.UI.Views;

internal partial class MainWindowSettingsOverlay : UserControl
{
    public MainWindowSettingsOverlay()
    {
        InitializeComponent();
        OverlayFocusBehavior.RememberFocusWhenCovered(SettingsLayer);
        SettingsNavigation.SelectionChanged += OnCategorySelectionChanged;
    }

    private void OnCategorySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 所有分类共享同一滚动视口；切换分类时重置滚动偏移，避免继承上一页的位置，同时保留导航栏的键盘焦点。
        if (ReferenceEquals(e.Source, SettingsNavigation))
            SettingsContentScroll.Offset = default;
    }
}
