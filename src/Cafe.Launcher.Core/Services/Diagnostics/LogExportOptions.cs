using System;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>诊断导出可选的时间窗口预设。</summary>
public enum LogExportRangePreset
{
    All,
    LastHour,
    Last24Hours,
    Last7Days,
    Last30Days
}

/// <summary>
/// 描述诊断导出的包含内容。解析出的时间窗口为左闭右开区间：
/// <see cref="ResolveWindow"/> 返回的 <c>From</c> 为包含边界，<c>To</c> 为排除边界，
/// 任一侧为 <see langword="null"/> 表示该侧无界。
/// </summary>
public sealed record LogExportOptions
{
    /// <summary>默认选项：完整导出全部日志文件，不含额外附件。</summary>
    public static LogExportOptions Default { get; } = new();

    /// <summary>用于裁剪导出日志与崩溃报告的时间范围。</summary>
    public LogExportRangePreset Range { get; init; } = LogExportRangePreset.All;

    /// <summary>是否在归档中包含时间范围内的崩溃报告。</summary>
    public bool IncludeCrashReports { get; init; }

    /// <summary>是否在归档中包含启动器状态与用户配置文件（可能含本地路径与玩家 UID）。</summary>
    public bool IncludeUserData { get; init; }

    /// <summary>相对于 <paramref name="now"/> 解析实际生效的时间窗口。</summary>
    public ExportWindow ResolveWindow(DateTimeOffset now) => Range switch
    {
        LogExportRangePreset.LastHour => new ExportWindow(now.AddHours(-1), now),
        LogExportRangePreset.Last24Hours => new ExportWindow(now.AddDays(-1), now),
        LogExportRangePreset.Last7Days => new ExportWindow(now.AddDays(-7), now),
        LogExportRangePreset.Last30Days => new ExportWindow(now.AddDays(-30), now),
        _ => ExportWindow.Unbounded
    };
}
