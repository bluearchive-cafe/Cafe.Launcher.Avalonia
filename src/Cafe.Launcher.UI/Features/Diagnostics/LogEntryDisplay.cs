using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Features.Diagnostics;

/// <summary>单条已解析诊断日志的展示模型。</summary>
internal sealed class LogEntryDisplay
{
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
