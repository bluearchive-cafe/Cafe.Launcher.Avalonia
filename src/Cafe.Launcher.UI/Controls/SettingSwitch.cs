using Avalonia;
using Avalonia.Controls;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for boolean toggles in the settings workspace.
/// Inherits <see cref="SettingRow"/> directly so every switch row shares alignment,
/// styles, and adaptive-wrap metrics without an extra UserControl wrapper.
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
