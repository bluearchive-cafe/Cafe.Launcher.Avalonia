using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Shared base for boolean toggle rows (<see cref="SettingSwitch"/> and <see cref="SettingCheckBox"/>).
/// Owns two-way <see cref="IsChecked"/> synchronization and accessible name forwarding
/// while inheriting <see cref="SettingRow"/> styling and adaptive-wrap layout directly.
/// </summary>
internal abstract class SettingToggleRow : SettingRow
{
    public static readonly StyledProperty<string?> AutomationNameProperty =
        AvaloniaProperty.Register<SettingToggleRow, string?>(nameof(AutomationName));

    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<SettingToggleRow, bool?>(
            nameof(IsChecked),
            defaultBindingMode: BindingMode.TwoWay);

    private readonly Control toggleControl;
    private readonly StyledProperty<bool?> controlIsCheckedProperty;
    private bool syncingChecked;

    public string? AutomationName
    {
        get => GetValue(AutomationNameProperty);
        set => SetValue(AutomationNameProperty, value);
    }

    public bool? IsChecked
    {
        get => GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SettingRow);

    protected SettingToggleRow(
        Control toggleControl,
        StyledProperty<bool?> controlIsCheckedProperty,
        string controlClass)
    {
        this.toggleControl = toggleControl;
        this.controlIsCheckedProperty = controlIsCheckedProperty;
        toggleControl.VerticalAlignment = VerticalAlignment.Center;
        toggleControl.Classes.Add(controlClass);
        toggleControl.PropertyChanged += OnToggleControlPropertyChanged;
        Action = toggleControl;
    }

    protected void SetToggleEnabled(bool isEnabled) =>
        toggleControl.IsEnabled = isEnabled;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == AutomationNameProperty)
        {
            AutomationProperties.SetName(toggleControl, change.GetNewValue<string?>() ?? string.Empty);
        }
        else if (change.Property == IsCheckedProperty && !syncingChecked)
        {
            syncingChecked = true;
            try
            {
                toggleControl.SetValue(controlIsCheckedProperty, change.GetNewValue<bool?>());
            }
            finally
            {
                syncingChecked = false;
            }
        }
    }

    private void OnToggleControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != controlIsCheckedProperty || syncingChecked)
            return;

        syncingChecked = true;
        try
        {
            SetCurrentValue(IsCheckedProperty, change.GetNewValue<bool?>());
        }
        finally
        {
            syncingChecked = false;
        }
    }
}
