using System;
using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable M3 settings row for selectable launcher options.
/// Inherits <see cref="SettingRow"/> directly so it shares layout, styles, and
/// adaptive-wrap metrics without an extra UserControl wrapper.
/// </summary>
internal sealed class SettingSelect : SettingRow
{
    private static readonly IDataTemplate SelectableOptionTemplate = new FuncDataTemplate<SelectableOption>(
        (_, _) =>
        {
            var panel = new StackPanel();

            var title = new TextBlock { TextWrapping = TextWrapping.Wrap };
            title.Bind(
                TextBlock.TextProperty,
                CompiledBinding.Create((SelectableOption option) => option.DisplayName));

            var description = new TextBlock { TextWrapping = TextWrapping.Wrap };
            description.Classes.Add("caption");
            description.Bind(
                TextBlock.TextProperty,
                CompiledBinding.Create((SelectableOption option) => option.Description));
            description.Bind(
                Visual.IsVisibleProperty,
                CompiledBinding.Create(
                    (SelectableOption option) => option.Description,
                    converter: StringConverters.IsNotNullOrEmpty));

            panel.Children.Add(title);
            panel.Children.Add(description);
            return panel;
        },
        supportsRecycling: false);

    public static readonly StyledProperty<string?> AutomationNameProperty =
        AvaloniaProperty.Register<SettingSelect, string?>(nameof(AutomationName));

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SettingSelect, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<object?> SelectedValueProperty =
        AvaloniaProperty.Register<SettingSelect, object?>(
            nameof(SelectedValue),
            defaultBindingMode: BindingMode.TwoWay);

    private readonly ComboBox comboBox;
    private bool syncingSelection;

    public string? AutomationName
    {
        get => GetValue(AutomationNameProperty);
        set => SetValue(AutomationNameProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedValue
    {
        get => GetValue(SelectedValueProperty);
        set => SetValue(SelectedValueProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SettingRow);

    public SettingSelect()
    {
        comboBox = new ComboBox
        {
            SelectedValueBinding = CompiledBinding.Create((SelectableOption option) => option.Code),
            ItemTemplate = SelectableOptionTemplate
        };
        comboBox.Classes.Add("setting-control");
        comboBox.PropertyChanged += OnComboBoxPropertyChanged;
        Action = comboBox;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == AutomationNameProperty)
        {
            AutomationProperties.SetName(comboBox, change.GetNewValue<string?>() ?? string.Empty);
        }
        else if (change.Property == ItemsSourceProperty)
        {
            comboBox.ItemsSource = change.GetNewValue<IEnumerable?>();
        }
        else if (change.Property == SelectedValueProperty && !syncingSelection)
        {
            syncingSelection = true;
            try
            {
                comboBox.SelectedValue = change.GetNewValue<object?>();
            }
            finally
            {
                syncingSelection = false;
            }
        }
    }

    private void OnComboBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property != ComboBox.SelectedValueProperty || syncingSelection)
            return;

        syncingSelection = true;
        try
        {
            SetCurrentValue(SelectedValueProperty, change.GetNewValue<object?>());
        }
        finally
        {
            syncingSelection = false;
        }
    }
}
