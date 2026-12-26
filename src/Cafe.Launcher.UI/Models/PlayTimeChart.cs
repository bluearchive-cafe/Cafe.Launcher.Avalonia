using System;
using System.Globalization;
using System.Linq;

namespace Cafe.Launcher.UI.Models;

/// <summary>Half-open interval in UTC seconds. Historical totals need no invented timestamps.</summary>
internal readonly record struct PlayInterval(long Start, long End)
{
    public static long Timestamp(DateTime local) => new DateTimeOffset(local).ToUnixTimeSeconds();

    public long Overlap(long from, long to) => Math.Max(0, Math.Min(to, End) - Math.Max(from, Start));
}

internal sealed record PlayTimeBar(string Label, long Seconds, long Maximum)
{
    public string Duration => PlayTimeChart.Format(Seconds);
    public string ShortDuration => Duration[..5];
    public string Detail => $"{Label}    {Duration}";
    public double Fraction => Maximum == 0 ? 0 : (double)Seconds / Maximum;
}

internal sealed record PlayTimeChart(PlayTimeBar[] Bars, string StartLabel, string EndLabel)
{
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";

    public long Seconds => Bars.Sum(bar => bar.Seconds);
    public bool IsWeek => Bars.Length == 7;
    public bool Empty => Seconds == 0;
    public string Total => Format(Seconds);
    public string Average => Format(Seconds / Bars.Length);
    public string Peak => Empty ? "—" : Bars.MaxBy(bar => bar.Seconds)!.Detail;
    public static string Format(long seconds) =>
        FormattableString.Invariant($"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");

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
