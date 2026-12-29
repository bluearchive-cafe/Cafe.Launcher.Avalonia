using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for commit-style boolean options in form dialogs.
/// Inherits <see cref="SettingRow"/> directly so every checkbox row shares alignment,
/// styles, and adaptive-wrap metrics without an extra UserControl wrapper.
/// </summary>
internal sealed class SettingCheckBox : SettingToggleRow
{
    public static readonly StyledProperty<bool> IsCheckBoxEnabledProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool>(nameof(IsCheckBoxEnabled), true);

    public bool IsCheckBoxEnabled
    {
        get => GetValue(IsCheckBoxEnabledProperty);
        set => SetValue(IsCheckBoxEnabledProperty, value);
    }

    public SettingCheckBox()
        : base(new CheckBox(), ToggleButton.IsCheckedProperty, "setting-checkbox")
    {
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsCheckBoxEnabledProperty)
        {
            SetToggleEnabled(change.GetNewValue<bool>());
        }
    }
}
