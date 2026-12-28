using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 full-row interactive action/navigation button inside settings section cards.
/// Renders a leading icon, title, optional wrapping description, and trailing chevron
/// directly as a <see cref="Button"/> without an extra UserControl shell.
/// </summary>
internal sealed class SettingActionRow : Button
{
    public static readonly StyledProperty<MaterialIconKind> IconKindProperty =
        AvaloniaProperty.Register<SettingActionRow, MaterialIconKind>(nameof(IconKind));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<SettingActionRow, string?>(nameof(Title));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingActionRow, string?>(nameof(Description));

    private readonly MaterialIcon leadingIcon;
    private readonly TextBlock titleText;
    private readonly TextBlock descriptionText;

    public MaterialIconKind IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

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

    protected override Type StyleKeyOverride => typeof(Button);

    public SettingActionRow()
    {
        Classes.Add("settings-action-row");

        leadingIcon = new MaterialIcon { VerticalAlignment = VerticalAlignment.Center };
        leadingIcon.Classes.Add("settings-action-row-icon");

        titleText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        titleText.Classes.Add("settings-action-row-title");
        descriptionText = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        descriptionText.Classes.Add("caption");

        var copyPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copyPanel.Classes.Add("settings-action-row-copy");
        copyPanel.Children.Add(titleText);
        copyPanel.Children.Add(descriptionText);
        Grid.SetColumn(copyPanel, 1);

        var chevron = new MaterialIcon
        {
            Kind = MaterialIconKind.ChevronRight,
            VerticalAlignment = VerticalAlignment.Center
        };
        chevron.Classes.Add("settings-action-row-chevron");
        Grid.SetColumn(chevron, 2);

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto")
        };
        layout.Classes.Add("settings-action-row-layout");
        layout.Children.Add(leadingIcon);
        layout.Children.Add(copyPanel);
        layout.Children.Add(chevron);

        Content = layout;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IconKindProperty)
        {
            leadingIcon.Kind = change.GetNewValue<MaterialIconKind>();
        }
        else if (change.Property == TitleProperty)
        {
            titleText.Text = change.GetNewValue<string?>();
        }
        else if (change.Property == DescriptionProperty)
        {
            var value = change.GetNewValue<string?>();
            descriptionText.Text = value;
            descriptionText.IsVisible = !string.IsNullOrEmpty(value);
        }
    }
}
