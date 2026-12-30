using System;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 诊断导出的左闭右开时间窗口：<see cref="From"/> 为包含下界，<see cref="To"/> 为不包含上界，
/// 任一边界为 <see langword="null"/> 表示该侧无界。两侧均为 <see langword="null"/> 时表示保留全部内容，
/// 调用方可直接整文件复制而无需逐行过滤。
/// </summary>
public readonly record struct ExportWindow(DateTimeOffset? From, DateTimeOffset? To)
{
    /// <summary>保留全部日志条目与诊断文件的无界窗口。</summary>
    internal static ExportWindow Unbounded => default;

    /// <summary>获取该窗口是否无界（保留全部内容）。</summary>
    public bool IsUnbounded => From is null && To is null;

    /// <summary>判断 <paramref name="timestamp"/> 是否落在该时间窗口内。</summary>
    public bool Contains(DateTimeOffset? timestamp)
    {
        // 无法解析时间戳的条目无法定位时间；导出时予以保留，避免静默丢弃诊断信息。
        if (timestamp is null)
        {
            return true;
        }

        return (From is null || timestamp.Value >= From.Value)
            && (To is null || timestamp.Value < To.Value);
    }

    /// <summary>判断在 <paramref name="lastWriteUtc"/> 写入的文件是否落在该时间窗口内。</summary>
    public bool ContainsFileWrittenAt(DateTime lastWriteUtc) =>
        Contains(new DateTimeOffset(lastWriteUtc, TimeSpan.Zero));
}
