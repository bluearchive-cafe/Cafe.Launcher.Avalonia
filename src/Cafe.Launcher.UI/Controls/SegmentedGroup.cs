using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Metadata;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Lightweight M3 segmented container for 2–3 short mutually exclusive <c>RadioButton</c> options.
/// Owns the shared <c>Border.segmented</c> capsule chrome and inserts the hairline dividers between
/// caller-supplied options; option content, TwoWay <c>SegmentOptionConverter</c> bindings, GroupName
/// and accessible names stay declared at each call site.
/// Visual contract: Views/Styles/Segmented.axaml (via <see cref="StyleKeyOverride"/>).
/// </summary>
internal sealed class SegmentedGroup : Border
{
    private readonly StackPanel segmentPanel;

    protected override Type StyleKeyOverride => typeof(Border);

    public SegmentedGroup()
    {
        Classes.Add("segmented");
        segmentPanel = new StackPanel { Orientation = Orientation.Horizontal };
        // 同心内圆角裁切层：把选中段的不透明填充严格限制在 1 DIP 外描边内侧，避免覆盖外层圆弧描边。
        Child = new Border
        {
            Classes = { "segmented-clip" },
            Child = segmentPanel
        };
        ((INotifyCollectionChanged)Options).CollectionChanged += (_, _) => RebuildPanel();
        RebuildPanel();
    }

    [Content]
    public Avalonia.Controls.Controls Options { get; } = new();

    private void RebuildPanel()
    {
        segmentPanel.Children.Clear();
        foreach (var option in Options)
        {
            if (segmentPanel.Children.Count > 0)
            {
                segmentPanel.Children.Add(new Border { Classes = { "segmented-divider" } });
            }

            segmentPanel.Children.Add(option);
        }
    }
}
