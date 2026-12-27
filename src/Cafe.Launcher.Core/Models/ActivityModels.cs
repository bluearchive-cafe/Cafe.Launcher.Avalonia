using System;

namespace Cafe.Launcher.Core.Models;

/// <summary>Half-open interval in UTC seconds. Historical totals need no invented timestamps.</summary>
public readonly record struct PlayInterval(long Start, long End)
{
    /// <summary>将本地时间转换为 UTC 秒级时间戳。</summary>
    public static long Timestamp(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();

    /// <summary>计算当前区间与 <c>[from, to)</c> 的重叠秒数。</summary>
    public long Overlap(long from, long to) => Math.Max(0, Math.Min(to, End) - Math.Max(from, Start));
}

/// <summary>单次安装、更新或修复任务的结果摘要条目。</summary>
public sealed record ActivityEntry(DateTime At, bool Repair, bool Success, bool Stopped);

/// <summary>持久化在 <c>activity.json</c> 中的本地游玩时长与近期任务摘要。</summary>
public sealed record ActivityData
{
    /// <summary>累计游玩秒数。</summary>
    public long Seconds { get; init; }

    /// <summary>累计启动次数。</summary>
    public int Sessions { get; init; }

    /// <summary>近 30 天内带时间戳的游玩区间；读取旧版文件时默认空数组。</summary>
    // Source-generated readers may pass null when opening pre-chart activity.json files.
    public PlayInterval[] Intervals { get; init => field = value ?? []; } = [];

    /// <summary>最近 10 条安装、更新或修复任务的结果记录。</summary>
    public ActivityEntry[] Recent { get; init; } = [];
}
