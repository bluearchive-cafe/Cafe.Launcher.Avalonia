using System;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Metadata;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 可复用的 M3 设置分组容器：顶部为可选的粗体分组标题与说明文字，中间为无边框的
/// <c>Border.settings-section-card</c> 色调表面卡片，底部支持可选的页脚插槽。
/// </summary>
internal sealed class SettingsCardGroup : StackPanel
{
    public static readonly StyledProperty<string?> HeaderProperty =
        AvaloniaProperty.Register<SettingsCardGroup, string?>(nameof(Header));

    public static readonly StyledProperty<string?> DescriptionProperty =
        AvaloniaProperty.Register<SettingsCardGroup, string?>(nameof(Description));

    public static readonly StyledProperty<object?> FooterProperty =
        AvaloniaProperty.Register<SettingsCardGroup, object?>(nameof(Footer));

    private readonly TextBlock headerText;
    private readonly TextBlock descriptionText;
    private readonly StackPanel cardStack;
    private readonly ContentPresenter footerPresenter;

    public string? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string? Description
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? Footer
    {
        get => GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    [Content]
    public Avalonia.Controls.Controls Items { get; } = new();

    protected override Type StyleKeyOverride => typeof(StackPanel);

    public SettingsCardGroup()
    {
        Classes.Add("settings-group");

        headerText = new TextBlock { IsVisible = false };
        headerText.Classes.Add("group-title");

        descriptionText = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap };
        descriptionText.Classes.Add("caption");

        cardStack = new StackPanel();
        var card = new Border { Child = cardStack };
        card.Classes.Add("settings-section-card");

        footerPresenter = new ContentPresenter { IsVisible = false };

        Children.Add(headerText);
        Children.Add(descriptionText);
        Children.Add(card);
        Children.Add(footerPresenter);

        ((INotifyCollectionChanged)Items).CollectionChanged += (_, _) => RebuildItems();
        RebuildItems();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HeaderProperty)
        {
            var value = change.GetNewValue<string?>();
            headerText.Text = value;
            headerText.IsVisible = !string.IsNullOrEmpty(value);
        }
        else if (change.Property == DescriptionProperty)
        {
            var value = change.GetNewValue<string?>();
            descriptionText.Text = value;
            descriptionText.IsVisible = !string.IsNullOrEmpty(value);
        }
        else if (change.Property == FooterProperty)
        {
            var value = change.GetNewValue<object?>();
            footerPresenter.Content = value;
            footerPresenter.IsVisible = value is not null;
        }
    }

    private void RebuildItems()
    {
        cardStack.Children.Clear();
        foreach (var item in Items)
        {
            cardStack.Children.Add(item);
        }
    }
}
