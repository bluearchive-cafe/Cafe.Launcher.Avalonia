using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Metadata;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 轻量级 M3 分段容器，用于承载 2–3 个简短互斥的 <c>RadioButton</c> 选项。
/// 负责提供共享的 <c>Border.segmented</c> 胶囊外观并在调用方提供的选项之间插入发丝分隔线；
/// 选项内容、双向 <c>SegmentOptionConverter</c> 绑定、GroupName 与无障碍名称仍由各调用处自行声明。
/// 视觉契约位于 Views/Styles/Segmented.axaml（通过 <see cref="StyleKeyOverride"/> 关联）。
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
