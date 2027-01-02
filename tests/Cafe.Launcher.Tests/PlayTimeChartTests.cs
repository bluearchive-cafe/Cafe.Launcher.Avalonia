using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.Tests;

public sealed class PlayTimeChartTests
{
    [Fact]
    public void Build_WithIntervalsCrossingMidnightAndRollingWindow_SplitsAndClipsAccurately()
    {
        var now = new DateTime(2026, 12, 26, 1, 30, 0);
        var end = PlayInterval.Timestamp(now);
        PlayInterval[] records =
        [
            new(end - 25 * 3600, end - 23 * 3600),
            new(end - 7200, end - 3600),
            new(end - 10 * 86400, end - 10 * 86400 + 12)
        ];
        PlayInterval live = new(end - 61, end);

        var hours = PlayTimeChart.Build(PlayTimeChart.Day, now, records, live);
        Assert.Equal(24, hours.Bars.Length);
        Assert.Equal("02:01:01", hours.Total);
        Assert.Equal(3600, hours.Bars[0].Seconds);
        Assert.Equal("00:01:01", hours.Bars[^1].Duration);
        Assert.Equal(1, hours.Bars[0].Fraction);
        Assert.Equal(0, hours.Bars[1].Fraction);
        Assert.True(hours.Bars[0].HasPlayTime);
        Assert.True(hours.Bars[0].IsPeak);
        Assert.False(hours.Bars[1].HasPlayTime);
        Assert.Equal(3, hours.ActiveBars.Length);
        Assert.NotEmpty(hours.MidLabel);

        var week = PlayTimeChart.Build(PlayTimeChart.Week, now, records, live);
        Assert.Equal(7, week.Bars.Length);
        Assert.Equal(9000, week.Bars[^2].Seconds);
        Assert.Equal(1861, week.Bars[^1].Seconds);
        Assert.Equal(week.Bars[^2].Detail, week.Peak);
        Assert.Equal(week.Bars[^2], week.PeakBar);
        Assert.Equal(2, week.ActiveBars.Length);

        var month = PlayTimeChart.Build(PlayTimeChart.Month, now, records, live);
        Assert.Equal(30, month.Bars.Length);
        Assert.Equal(week.Seconds + 12, month.Seconds);
        Assert.Equal("00:06:02", month.Average);
        Assert.Equal(3, month.ActiveBars.Length);
        Assert.NotEmpty(month.MidLabel);
        Assert.Equal("125:01:01", PlayTimeChart.Format(450061));
    }
}
