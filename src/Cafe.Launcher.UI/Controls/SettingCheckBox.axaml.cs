using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for commit-style boolean options (settings and form dialogs).
/// Mirrors <see cref="SettingSelect"/> so every checkbox row shares alignment, automation name,
/// and adaptive-wrap metrics without repeating boilerplate.
/// </summary>
internal partial class SettingCheckBox : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SettingCheckBox, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingCheckBox, string?>(nameof(Description));

    public static readonly StyledProperty<string?> AutomationNameProperty =
        AvaloniaProperty.Register<SettingCheckBox, string?>(nameof(AutomationName));

    public static readonly StyledProperty<bool?> IsCheckedProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool?>(
            nameof(IsChecked),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsCheckBoxEnabledProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool>(nameof(IsCheckBoxEnabled), true);

    public static readonly StyledProperty<bool> ShowTopDividerProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool>(nameof(ShowTopDivider), true);

    public static readonly StyledProperty<string?> HintProperty =
        AvaloniaProperty.Register<SettingCheckBox, string?>(nameof(Hint));

    /// <summary>提示显示闸门，默认开启；提示文本为空时始终折叠。</summary>
    public static readonly StyledProperty<bool> IsHintVisibleProperty =
        AvaloniaProperty.Register<SettingCheckBox, bool>(nameof(IsHintVisible), true);

    /// <inheritdoc cref="SettingRow.MinimumCopyWidthProperty"/>
    public static readonly StyledProperty<double> MinimumCopyWidthProperty =
        AvaloniaProperty.Register<SettingCheckBox, double>(nameof(MinimumCopyWidth));

    /// <inheritdoc cref="SettingRow.ContentSpacingProperty"/>
    public static readonly StyledProperty<double> ContentSpacingProperty =
        AvaloniaProperty.Register<SettingCheckBox, double>(nameof(ContentSpacing));

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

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

    public bool ShowTopDivider
    {
        get => GetValue(ShowTopDividerProperty);
        set => SetValue(ShowTopDividerProperty, value);
    }

    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public bool IsHintVisible
    {
        get => GetValue(IsHintVisibleProperty);
        set => SetValue(IsHintVisibleProperty, value);
    }

    /// <inheritdoc cref="MinimumCopyWidthProperty"/>
    public double MinimumCopyWidth
    {
        get => GetValue(MinimumCopyWidthProperty);
        set => SetValue(MinimumCopyWidthProperty, value);
    }

    /// <inheritdoc cref="ContentSpacingProperty"/>
    public double ContentSpacing
    {
        get => GetValue(ContentSpacingProperty);
        set => SetValue(ContentSpacingProperty, value);
    }

    public SettingCheckBox()
    {
        InitializeComponent();
    }
}
