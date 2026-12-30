using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 可复用的 M3 设置复选框行，用于表单对话框中的提交式布尔选项。
/// 继承自 <see cref="SettingToggleRow"/>（底层复用 <see cref="SettingRow"/>），
/// 使所有复选框行共享对齐方式、样式与自适应换行度量，无需额外的 UserControl 包装层。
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
