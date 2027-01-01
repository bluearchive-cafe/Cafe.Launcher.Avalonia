using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Features.Diagnostics;

/// <summary>单条已解析诊断日志的展示模型。</summary>
internal sealed partial class LogEntryDisplay : ObservableObject
{
    // 展开状态随记录保存，避免列表重用行容器时把展开状态带到其他记录。
    [ObservableProperty]
    private bool isExpanded;
    public CopyFeedback Copy { get; } = new();

    /// <summary>获取或设置向用户展示的格式化时间戳。</summary>
    public string TimestampText { get; set; } = "";
    /// <summary>获取或设置用于展示的日志级别标签。</summary>
    public string SeverityLabel { get; set; } = "";
    /// <summary>获取或设置日志首行标题。</summary>
    public string Title { get; set; } = "";
    /// <summary>获取或设置续行内容与异常详情。</summary>
    public string Details { get; set; } = "";
    /// <summary>获取或设置结构化的日志级别。</summary>
    public LogEntrySeverity Severity { get; set; }
}
