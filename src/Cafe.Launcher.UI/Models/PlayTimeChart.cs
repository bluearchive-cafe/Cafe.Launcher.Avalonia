using System;
using System.Globalization;
using System.Linq;

namespace Cafe.Launcher.UI.Models;

/// <summary>Half-open interval in UTC seconds. Historical totals need no invented timestamps.</summary>
internal readonly record struct PlayInterval(long Start, long End)
{
    /// <summary>将本地时间转换为 UTC 秒级时间戳。</summary>
    public static long Timestamp(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();

    /// <summary>计算当前区间与 <c>[from, to)</c> 的重叠秒数。</summary>
    public long Overlap(long from, long to) => Math.Max(0, Math.Min(to, End) - Math.Max(from, Start));
}

/// <summary>游玩时长柱状图的单个时间桶。</summary>
internal sealed record PlayTimeBar(string Label, long Seconds, long Maximum)
{
    /// <summary>按秒格式化的时长文本（<c>HH:mm:ss</c>）。</summary>
    public string Duration => PlayTimeChart.Format(Seconds);
    /// <summary>柱顶显示的简短时长文本（<c>HH:mm</c>）。</summary>
    public string ShortDuration => Duration[..5];
    /// <summary>用于工具提示与无障碍名称的完整区间说明。</summary>
    public string Detail => $"{Label}    {Duration}";
    /// <summary>相对于当前图表峰值的归一化高度比例（0..1）。</summary>
    public double Fraction => Maximum == 0 ? 0 : (double)Seconds / Maximum;
}

/// <summary>按 24 小时、7 天或 30 天聚合的游玩时长图表模型。</summary>
internal sealed record PlayTimeChart(PlayTimeBar[] Bars, string StartLabel, string EndLabel)
{
    /// <summary>最近 24 小时按小时聚合的区间代码。</summary>
    public const string Day = "day";
    /// <summary>最近 7 天按日聚合的区间代码。</summary>
    public const string Week = "week";
    /// <summary>最近 30 天按日聚合的区间代码。</summary>
    public const string Month = "month";

    /// <summary>当前图表区间内的累计游玩秒数。</summary>
    public long Seconds => Bars.Sum(bar => bar.Seconds);
    /// <summary>指示当前图表是否为 7 天视图。</summary>
    public bool IsWeek => Bars.Length == 7;
    /// <summary>指示当前图表区间内是否没有任何游玩时长。</summary>
    public bool Empty => Seconds == 0;
    /// <summary>区间总时长的格式化文本。</summary>
    public string Total => Format(Seconds);
    /// <summary>按桶平均时长的格式化文本。</summary>
    public string Average => Format(Seconds / Bars.Length);
    /// <summary>最长游玩时段说明；无数据时为破折号。</summary>
    public string Peak => Empty ? "—" : Bars.MaxBy(bar => bar.Seconds)!.Detail;
    /// <summary>将秒数格式化为 <c>HH:mm:ss</c>。</summary>
    public static string Format(long seconds) =>
        FormattableString.Invariant($"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");

    /// <summary>根据时间范围、已落盘区间与当前活跃会话构建游玩时长图表。</summary>
    public static PlayTimeChart Build(string range, DateTime now, PlayInterval[] intervals, PlayInterval? live)
    {
        var hourly = range == Day;
        var count = hourly ? 24 : range == Month ? 30 : 7;
        var end = PlayInterval.Timestamp(now);
        var firstDate = now.Date.AddDays(1 - count);
        // Hourly bins span exactly 24 elapsed hours. Calendar days can be 23 or 25 hours.
        long Boundary(int index) => hourly ? end - (count - index) * 3600L
            : PlayInterval.Timestamp(firstDate.AddDays(index));
        string Label(long stamp) => DateTimeOffset.FromUnixTimeSeconds(stamp).ToLocalTime()
            .ToString(hourly ? "MM/dd HH:mm" : "MM/dd", CultureInfo.InvariantCulture);

        var totals = new long[count];
        for (var i = 0; i < count; i++)
        {
            var from = Boundary(i);
            var to = Math.Min(end, Boundary(i + 1));
            totals[i] = intervals.Sum(interval => interval.Overlap(from, to)) + (live?.Overlap(from, to) ?? 0);
        }

        var max = totals.Max();
        var bars = totals.Select((value, i) => new PlayTimeBar(hourly
            ? $"{Label(Boundary(i))} – {Label(Boundary(i + 1))[^5..]}"
            : Label(Boundary(i)), value, max)).ToArray();
        return new PlayTimeChart(bars, Label(Boundary(0)), Label(end));
    }
}
