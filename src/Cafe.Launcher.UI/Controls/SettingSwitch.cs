using Avalonia;
using Avalonia.Controls;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 可复用的 M3 开关设置行，用于设置页中的布尔切换项。
/// 继承 <see cref="SettingToggleRow"/>（并沿用 <see cref="SettingRow"/> 样式），无需额外包装 UserControl 即可共享对齐、样式与自适应换行度量。
/// </summary>
internal sealed class SettingSwitch : SettingToggleRow
{
    public static readonly StyledProperty<bool> IsSwitchEnabledProperty =
        AvaloniaProperty.Register<SettingSwitch, bool>(nameof(IsSwitchEnabled), true);

    public bool IsSwitchEnabled
    {
        get => GetValue(IsSwitchEnabledProperty);
        set => SetValue(IsSwitchEnabledProperty, value);
    }

    public SettingSwitch()
        : base(new ToggleSwitch(), ToggleSwitch.IsCheckedProperty, "setting-toggle")
    {
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsSwitchEnabledProperty)
        {
            SetToggleEnabled(change.GetNewValue<bool>());
        }
    }
}
