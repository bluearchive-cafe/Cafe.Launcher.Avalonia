using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 布尔切换设置行（<see cref="SettingSwitch"/> 与 <see cref="SettingCheckBox"/>）的共享基类。
/// 负责 <see cref="IsChecked"/> 的双向同步与无障碍名称转发，同时直接继承 <see cref="SettingRow"/> 的样式与自适应换行布局。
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
