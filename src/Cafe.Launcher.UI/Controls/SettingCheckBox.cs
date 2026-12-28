using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for commit-style boolean options in form dialogs.
/// Inherits <see cref="SettingRow"/> directly so every checkbox row shares alignment,
/// styles, and adaptive-wrap metrics without an extra UserControl wrapper.
/// </summary>
internal sealed class SettingCheckBox : SettingRow
{
    public static readonly StyledProperty<string?> AutomationNameProperty =
        AvaloniaProperty.Register<SettingCheckBox, string?>(nameof(AutomationName));

    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool?>(
            nameof(IsChecked),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsCheckBoxEnabledProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool>(nameof(IsCheckBoxEnabled), true);

    private readonly CheckBox checkBox;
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

    public bool IsCheckBoxEnabled
    {
        get => GetValue(IsCheckBoxEnabledProperty);
        set => SetValue(IsCheckBoxEnabledProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SettingRow);

    public SettingCheckBox()
    {
        checkBox = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center
        };
        checkBox.Classes.Add("setting-checkbox");
        checkBox.PropertyChanged += OnCheckBoxPropertyChanged;
        Action = checkBox;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == AutomationNameProperty)
        {
            AutomationProperties.SetName(checkBox, change.GetNewValue<string?>() ?? string.Empty);
        }
        else if (change.Property == IsCheckBoxEnabledProperty)
        {
            checkBox.IsEnabled = change.GetNewValue<bool>();
        }
        else if (change.Property == IsCheckedProperty && !syncingChecked)
        {
            syncingChecked = true;
            try
            {
                checkBox.IsChecked = change.GetNewValue<bool?>();
            }
            finally
            {
                syncingChecked = false;
            }
        }
    }

    private void OnCheckBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != ToggleButton.IsCheckedProperty || syncingChecked)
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
