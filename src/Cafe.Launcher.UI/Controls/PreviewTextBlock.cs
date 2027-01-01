using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Cafe.Launcher.UI.Controls;

/// <summary>按实际排版行数提供预览，换行和字体回退都计入；滚动交给外层列表。</summary>
internal sealed class PreviewTextBlock : TextBlock
{
    private const int PreviewLines = 5;
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<PreviewTextBlock, bool>(nameof(IsExpanded));
    public static readonly DirectProperty<PreviewTextBlock, bool> CanExpandProperty =
        AvaloniaProperty.RegisterDirect<PreviewTextBlock, bool>(nameof(CanExpand), block => block.CanExpand);

    private bool canExpand;

    public PreviewTextBlock()
    {
        TextWrapping = TextWrapping.Wrap;
        TextTrimming = TextTrimming.CharacterEllipsis;
        MaxLines = PreviewLines;
    }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    public bool IsExpanded
    {
        get => GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public bool CanExpand => canExpand;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExpandedProperty)
        {
            MaxLines = IsExpanded ? 0 : PreviewLines;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        var lines = TextLayout.TextLines;
        // 短行以显式换行符结束时，达到 MaxLines 不一定会生成省略号。
        var truncated = lines.Count == PreviewLines && (lines[^1].HasCollapsed
            || lines[^1].FirstTextSourceIndex + lines[^1].Length < Text?.Length);
        SetAndRaise(CanExpandProperty, ref canExpand, IsExpanded || truncated);
        return size;
    }
}
