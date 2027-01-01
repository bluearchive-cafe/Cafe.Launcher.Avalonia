using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.Tests;

public sealed class EventCalendarViewModelTests
{
    private const string Feed = """
        {"activities":[
          {"name":"Later","kind":"Raid","startTime":"2027-01-01T09:00:00","endTime":"2027-01-01T10:00:00"},
          {"name":"Current","startTime":"2027-01-01T07:00:00","endTime":"2027-01-01T09:00:00"},
          {"name":"Expired","startTime":"2026-12-31T00:00:00","endTime":"2027-01-01T00:00:00Z"},
          {"name":"Invalid","startTime":"bad","endTime":"bad"}
        ]}
        """;

    private const string MaintenanceFeed = """
        {"meta":{"ok":true},"data":{"rows":[
          {"summary":"メンテナンスのお知らせ（1/6 11:00 - 19:00予定）","publishTime":1798675200000}
        ]}}
        """;

    private const string MaintenancePastFeed = """
        {"meta":{"ok":true},"data":{"rows":[
          {"summary":"メンテナンスのお知らせ（12/23 11:00 - 21:00予定）","publishTime":1797918900000}
        ]}}
        """;

    private sealed class Clock : TimeProvider
    {
        private static readonly TimeZoneInfo UtcPlusEight = TimeZoneInfo.CreateCustomTimeZone(
            "Test+8", TimeSpan.FromHours(8), "Test+8", "Test+8");

        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public TimeZoneInfo LocalZone { get; set; } = UtcPlusEight;
        public override TimeZoneInfo LocalTimeZone => LocalZone;
    }

    private static object? Respond(Uri uri) => uri.Host switch
    {
        "starrailassistant.top" => Feed,
        "api-web.bluearchive.jp" => MaintenanceFeed,
        _ => throw new InvalidOperationException(uri.ToString()),
    };

    private static int EventRequests(StubRemoteHttpTransport transport) =>
        transport.RequestedUris.Count(uri => uri.Host == "starrailassistant.top");

    [Fact]
    public async Task Tick_UsesUtcPlusEightAndTransitionsWithoutReloadingEveryMinute()
    {
        using var dir = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(Respond);
        var clock = new Clock();
        var vm = new EventCalendarViewModel(new(transport, dir.DataRoot), new LocalizationService(), clock);
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.Equal(["Current", "Later"], vm.Rows.Select(r => r.Title));
        Assert.Equal(50, vm.Rows[0].Progress);
        Assert.False(vm.Rows[1].Active);
        var before = vm.Rows[0].Countdown;
        clock.Now = clock.Now.AddMinutes(1);
        vm.Tick();
        Assert.NotEqual(before, vm.Rows[0].Countdown);
        Assert.Equal(1, EventRequests(transport));
        clock.Now = clock.Now.AddMinutes(59);
        vm.Tick();
        Assert.True(Assert.Single(vm.Rows).Active);
        Assert.Equal("Later", vm.Rows[0].Title);
        await vm.RefreshCommand.ExecutionTask!;
        vm.Close();
        clock.Now = clock.Now.AddHours(1);
        vm.Tick();
        Assert.Equal(2, EventRequests(transport));
    }

    [Fact]
    public async Task Open_ReusesDiskCacheAndRetainsLastGoodResponseOnFailure()
    {
        using var dir = TestDirectory.Create();
        var clock = new Clock();
        var transport = new StubRemoteHttpTransport(Respond);
        var service = new EventCalendarService(transport, dir.DataRoot);
        await service.FetchAsync(clock.Now, CancellationToken.None);
        transport.Responder = _ => new System.Net.Http.HttpRequestException();
        var vm = new EventCalendarViewModel(service, new LocalizationService(), clock);
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.Equal(1, EventRequests(transport));
        Assert.Equal(2, vm.Rows.Count);
        var status = vm.Status;
        vm.Close();
        clock.Now = clock.Now.AddMinutes(31);
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.Equal(2, EventRequests(transport));
        Assert.NotEqual(status, vm.Status);
        Assert.Equal(2, vm.Rows.Count);
        transport.Responder = _ => """{"activities":[{}]}""";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(3, (await service.ReadCacheAsync(CancellationToken.None))!.Events.Length);
        vm.Close();
    }

    [Fact]
    public async Task Refresh_RecoversFromInvalidCacheAndOfflineFirstOpen()
    {
        using var dir = TestDirectory.Create();
        await File.WriteAllTextAsync(Path.Combine(dir, "sra-ba-jp.json"), "{broken");
        var transport = new StubRemoteHttpTransport(_ => new System.Net.Http.HttpRequestException());
        var vm = new EventCalendarViewModel(new(transport, dir.DataRoot), new LocalizationService(), new Clock());
        await vm.OpenCommand.ExecuteAsync(null);
        Assert.False(vm.IsEmpty);
        Assert.NotEmpty(vm.Status);
        transport.Responder = _ => """{"activities":[]}""";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.IsEmpty);
        vm.Close();
    }

    [Fact]
    public async Task Calendar_HighlightsActiveEventDaysAndShowsEventCounts()
    {
        using var dir = TestDirectory.Create();
        var clock = new Clock();
        var text = new LocalizationService();
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(Respond), dir.DataRoot),
            text, clock);
        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(42, vm.Days.Count);
        var today = vm.Days.Single(day => day.Date == new DateOnly(2027, 1, 1));
        Assert.True(today.IsToday);
        Assert.True(today.HasEvents);
        Assert.Equal(2, today.EventCount);
        Assert.Equal(text.F(LocalizationKeys.EventCalendarDayEventCount, 2), today.Tooltip);
        Assert.Contains(today.Tooltip, today.AutomationName);
        Assert.All(vm.Days.Where(day => day.Date != today.Date), day =>
        {
            Assert.False(day.HasEvents);
            Assert.Equal(text.T(LocalizationKeys.EventCalendarDayEmpty), day.Tooltip);
        });
        Assert.Equal(["Current", "Later"], vm.Rows.Select(row => row.Title));
        vm.Close();
    }

    [Fact]
    public async Task Calendar_HighlightsEveryCoveredDayButNotMidnightEndDay()
    {
        const string multiDayFeed = """
            {"activities":[{"name":"Spanning","startTime":"2027-01-01T20:00:00","endTime":"2027-01-03T00:00:00"}]}
            """;
        using var dir = TestDirectory.Create();
        var clock = new Clock();
        var text = new LocalizationService();
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(uri =>
            uri.Host == "starrailassistant.top" ? multiDayFeed : MaintenanceFeed), dir.DataRoot), text, clock);
        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal([new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 2)],
            vm.Days.Where(day => day.HasEvents).Select(day => day.Date));
        Assert.Equal(text.F(LocalizationKeys.EventCalendarDayEventCount, 1),
            vm.Days.Single(day => day.Date == new DateOnly(2027, 1, 2)).Tooltip);
        vm.Close();
    }

    [Fact]
    public async Task Calendar_NavigationMovesMonthsAndTodayReturnsToCurrentMonth()
    {
        using var dir = TestDirectory.Create();
        var clock = new Clock();
        var text = new LocalizationService();
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(Respond), dir.DataRoot),
            text, clock);
        await vm.OpenCommand.ExecuteAsync(null);
        var january = vm.MonthLabel;
        var januaryDays = vm.Days;

        vm.NextMonthCommand.Execute(null);
        Assert.NotEqual(january, vm.MonthLabel);
        Assert.NotSame(januaryDays, vm.Days);
        Assert.Contains(vm.Days, day => day.Date == new DateOnly(2027, 2, 1));
        Assert.DoesNotContain(vm.Days, day => day.HasEvents);

        vm.PreviousMonthCommand.Execute(null);
        Assert.Equal(january, vm.MonthLabel);
        vm.NextMonthCommand.Execute(null);
        vm.TodayCommand.Execute(null);
        Assert.Equal(january, vm.MonthLabel);
        Assert.Contains(vm.Days, day => day.Date == new DateOnly(2027, 1, 1) && day.IsToday);
        vm.Close();
    }

    [Fact]
    public async Task Maintenance_ParsesOfficialAnnouncementAndCachesWindow()
    {
        using var dir = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(uri => uri.Host == "api-web.bluearchive.jp"
            ? MaintenanceFeed : throw new InvalidOperationException(uri.ToString()));
        var service = new EventCalendarService(transport, dir.DataRoot);
        var now = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var snapshot = await service.FetchMaintenanceAsync(now, CancellationToken.None);

        var window = Assert.IsType<MaintenanceWindow>(snapshot.Window);
        Assert.Equal(new DateTimeOffset(2027, 1, 6, 2, 0, 0, TimeSpan.Zero), window.Start);
        Assert.Equal(new DateTimeOffset(2027, 1, 6, 10, 0, 0, TimeSpan.Zero), window.End);
        Assert.Equal(snapshot, await service.ReadMaintenanceCacheAsync(CancellationToken.None));
        Assert.Contains(transport.RequestedUris, uri => uri.Host == "api-web.bluearchive.jp"
            && uri.Query.Contains("typeId=3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Maintenance_UpcomingAndActiveCountdownsUpdateWithTick()
    {
        using var dir = TestDirectory.Create();
        var clock = new Clock();
        var text = new LocalizationService();
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(Respond), dir.DataRoot), text, clock);
        await vm.OpenCommand.ExecuteAsync(null);

        Assert.False(vm.IsMaintenanceActive);
        Assert.Equal(text.F(LocalizationKeys.EventCalendarMaintenanceNext, "01/06 10:00"), vm.MaintenanceTitle);
        Assert.Equal(text.F(LocalizationKeys.EventCalendarStarts, 5, 2, 0), vm.MaintenanceCountdown);

        clock.Now = new DateTimeOffset(2027, 1, 6, 3, 0, 0, TimeSpan.Zero);
        vm.Tick();
        await vm.RefreshCommand.ExecutionTask!;
        Assert.True(vm.IsMaintenanceActive);
        Assert.Equal(text.T(LocalizationKeys.EventCalendarMaintenanceActive), vm.MaintenanceTitle);
        Assert.Equal(text.F(LocalizationKeys.EventCalendarEnds, 0, 7, 0), vm.MaintenanceCountdown);

        clock.Now = new DateTimeOffset(2027, 1, 6, 10, 0, 0, TimeSpan.Zero);
        vm.Tick();
        await vm.RefreshCommand.ExecutionTask!;
        Assert.False(vm.IsMaintenanceActive);
        Assert.Equal(text.T(LocalizationKeys.EventCalendarMaintenanceTitle), vm.MaintenanceTitle);
        Assert.Equal(text.T(LocalizationKeys.EventCalendarMaintenanceUnavailable), vm.MaintenanceCountdown);
        vm.Close();
    }

    [Fact]
    public async Task Maintenance_FailureKeepsEventListAndShowsFailure()
    {
        using var dir = TestDirectory.Create();
        var text = new LocalizationService();
        var transport = new StubRemoteHttpTransport(uri => uri.Host == "starrailassistant.top"
            ? Feed : new System.Net.Http.HttpRequestException());
        var vm = new EventCalendarViewModel(new(transport, dir.DataRoot), text, new Clock());

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(["Current", "Later"], vm.Rows.Select(row => row.Title));
        Assert.Equal(text.T(LocalizationKeys.EventCalendarMaintenanceFailed), vm.MaintenanceCountdown);
        Assert.False(vm.IsMaintenanceActive);
        vm.Close();
    }

    [Fact]
    public async Task Maintenance_NoUpcomingAnnouncementShowsUnavailable()
    {
        using var dir = TestDirectory.Create();
        var text = new LocalizationService();
        var transport = new StubRemoteHttpTransport(uri => uri.Host == "starrailassistant.top"
            ? Feed : MaintenancePastFeed);
        var vm = new EventCalendarViewModel(new(transport, dir.DataRoot), text, new Clock());

        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal(text.T(LocalizationKeys.EventCalendarMaintenanceUnavailable), vm.MaintenanceCountdown);
        Assert.False(vm.IsMaintenanceActive);
        vm.Close();
    }

    [Fact]
    public async Task Calendar_UsesBeijingTimeRegardlessOfSystemTimeZone()
    {
        using var dir = TestDirectory.Create();
        var clock = new Clock { LocalZone = TimeZoneInfo.Utc };
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(Respond), dir.DataRoot),
            new LocalizationService(), clock);
        await vm.OpenCommand.ExecuteAsync(null);

        Assert.Equal([new DateOnly(2027, 1, 1)], vm.Days.Where(day => day.HasEvents).Select(day => day.Date));
        Assert.Equal("01/01 07:00 – 01/01 09:00", vm.Rows.Single(row => row.Title == "Current").Period);
        vm.Close();
    }

    [Fact]
    public async Task OpenSra_OpensStarRailAssistantSite()
    {
        using var dir = TestDirectory.Create();
        string? opened = null;
        var vm = new EventCalendarViewModel(new(new StubRemoteHttpTransport(Respond), dir.DataRoot),
            new LocalizationService(), new Clock(), url => opened = url);
        await vm.OpenCommand.ExecuteAsync(null);

        vm.OpenSraCommand.Execute(null);

        Assert.Equal("https://starrailassistant.top/", opened);
        vm.Close();
    }
}
