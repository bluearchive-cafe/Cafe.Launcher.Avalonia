using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for boolean toggles in the settings workspace.
/// Inherits <see cref="SettingRow"/> directly so every switch row shares alignment,
/// styles, and adaptive-wrap metrics without an extra UserControl wrapper.
/// </summary>
internal sealed class SettingSwitch : SettingRow
{
    public static readonly StyledProperty<string?> AutomationNameProperty =
        AvaloniaProperty.Register<SettingSwitch, string?>(nameof(AutomationName));

    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<SettingSwitch, bool?>(
            nameof(IsChecked),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsSwitchEnabledProperty =
        AvaloniaProperty.Register<SettingSwitch, bool>(nameof(IsSwitchEnabled), true);

    private readonly ToggleSwitch toggleSwitch;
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

    public bool IsSwitchEnabled
    {
        get => GetValue(IsSwitchEnabledProperty);
        set => SetValue(IsSwitchEnabledProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SettingRow);

    public SettingSwitch()
    {
        toggleSwitch = new ToggleSwitch
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        toggleSwitch.Classes.Add("setting-toggle");
        toggleSwitch.PropertyChanged += OnToggleSwitchPropertyChanged;
        Action = toggleSwitch;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == AutomationNameProperty)
        {
            AutomationProperties.SetName(toggleSwitch, change.GetNewValue<string?>() ?? string.Empty);
        }
        else if (change.Property == IsSwitchEnabledProperty)
        {
            toggleSwitch.IsEnabled = change.GetNewValue<bool>();
        }
        else if (change.Property == IsCheckedProperty && !syncingChecked)
        {
            syncingChecked = true;
            try
            {
                toggleSwitch.IsChecked = change.GetNewValue<bool?>();
            }
            finally
            {
                syncingChecked = false;
            }
        }
    }

    private void OnToggleSwitchPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != ToggleSwitch.IsCheckedProperty || syncingChecked)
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
