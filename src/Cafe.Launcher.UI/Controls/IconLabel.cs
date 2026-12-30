using System;
using Avalonia;
using Avalonia.Controls;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 可复用的水平图标与标签组合控件，用于按钮和轻量操作，
/// 替代各视图中重复的 <c>StackPanel.button-content</c> 标记。
/// </summary>
internal sealed class IconLabel : StackPanel
{
    public static readonly StyledProperty<MaterialIconKind> IconKindProperty =
        AvaloniaProperty.Register<IconLabel, MaterialIconKind>(nameof(IconKind));

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<IconLabel, string?>(nameof(Text));

    public static readonly StyledProperty<string?> LabelClassProperty =
        AvaloniaProperty.Register<IconLabel, string?>(nameof(LabelClass));

    private readonly MaterialIcon icon;
    private readonly TextBlock label;
    private string? appliedLabelClass;

    public MaterialIconKind IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string? LabelClass
    {
        get => GetValue(LabelClassProperty);
        set => SetValue(LabelClassProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(StackPanel);

    public IconLabel()
    {
        Classes.Add("button-content");

        icon = new MaterialIcon();
        icon.Classes.Add("icon-label-icon");

        label = new TextBlock();

        Children.Add(icon);
        Children.Add(label);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IconKindProperty)
        {
            icon.Kind = change.GetNewValue<MaterialIconKind>();
        }
        else if (change.Property == TextProperty)
        {
            label.Text = change.GetNewValue<string?>();
        }
        else if (change.Property == LabelClassProperty)
        {
            if (!string.IsNullOrEmpty(appliedLabelClass))
            {
                label.Classes.Remove(appliedLabelClass);
            }

            appliedLabelClass = change.GetNewValue<string?>();
            if (!string.IsNullOrEmpty(appliedLabelClass))
            {
                label.Classes.Add(appliedLabelClass);
            }
        }
    }
}
