using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

internal sealed record CalendarRow(string Title, string Category, string Period, string Countdown, double Progress, bool Active);

internal sealed record CalendarDay(DateOnly Date, string DayLabel, bool HasEvents, int EventCount, bool IsToday, bool IsInMonth,
    string AutomationName, string Tooltip);

internal sealed partial class EventCalendarViewModel(
    EventCalendarService service, LocalizationService text, TimeProvider clock,
    Action<string?>? openExternalUrl = null, Action<MaintenanceWindow?>? maintenanceChanged = null)
    : ObservableObject, IModalContentViewModel
{
    private const string SraUrl = "https://starrailassistant.top/";
    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);
    private readonly Action<string?> openExternalUrl = openExternalUrl ?? ExternalLinkService.Open;

    private sealed record CalendarOccurrence(CalendarEvent Event, DateOnly FirstDay, DateOnly LastDay)
    {
        public bool Covers(DateOnly day) => day >= FirstDay && day <= LastDay;
    }

    private CalendarSnapshot? snapshot;
    private MaintenanceSnapshot? maintenanceSnapshot;
    private CancellationTokenSource? request;
    private DateTimeOffset nextRefresh;
    private bool failed;
    private bool maintenanceFailed;
    private CalendarOccurrence[] occurrences = [];
    private CalendarSnapshot? renderedSnapshot;
    private DateOnly renderedMonth;
    private DateOnly renderedToday;
    private string? renderedCulture;
    private DateOnly calendarMonth;
    private DateOnly calendarToday;
    private bool calendarInitialized;

    [ObservableProperty] private bool isVisible;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private IReadOnlyList<CalendarRow> rows = [];
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string monthLabel = "";
    [ObservableProperty] private IReadOnlyList<string> weekdays = [];
    [ObservableProperty] private IReadOnlyList<CalendarDay> days = [];
    [ObservableProperty] private string maintenanceTitle = "";
    [ObservableProperty] private string maintenanceCountdown = "";
    [ObservableProperty] private bool isMaintenanceActive;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task OpenAsync()
    {
        if (IsVisible) return;
        IsVisible = true;
        await LoadAsync(false);
    }

    [RelayCommand]
    internal void Close()
    {
        IsVisible = false;
        request?.Cancel();
        request = null;
        IsLoading = false;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(true);

    [RelayCommand]
    private void OpenSra() => openExternalUrl(SraUrl);

    [RelayCommand]
    private void PreviousMonth() => ShowMonth(calendarMonth.AddMonths(-1));

    [RelayCommand]
    private void NextMonth() => ShowMonth(calendarMonth.AddMonths(1));

    [RelayCommand]
    private void Today()
    {
        if (!calendarInitialized) return;
        var today = DateOnly.FromDateTime(BeijingNow().DateTime);
        calendarMonth = new(today.Year, today.Month, 1);
        Render();
    }

    internal void Tick()
    {
        if (!IsVisible) return;
        Render();
        if (!IsLoading && clock.GetUtcNow() >= nextRefresh) RefreshCommand.Execute(null);
    }

    private async Task LoadAsync(bool force)
    {
        if (!IsVisible || IsLoading) return;
        using var current = new CancellationTokenSource();
        request = current;
        IsLoading = true;
        failed = false;
        maintenanceFailed = false;
        Render();
        try
        {
            var cached = snapshot ?? await service.ReadCacheAsync(current.Token);
            current.Token.ThrowIfCancellationRequested();
            snapshot = cached;
            var cachedMaintenance = maintenanceSnapshot ?? await service.ReadMaintenanceCacheAsync(current.Token);
            current.Token.ThrowIfCancellationRequested();
            maintenanceSnapshot = cachedMaintenance;
            maintenanceChanged?.Invoke(cachedMaintenance?.Window);
            var now = clock.GetUtcNow();
            var eventsFresh = cached is not null && cached.Updated <= now && now - cached.Updated < EventCalendarService.Lifetime;
            var maintenanceFresh = cachedMaintenance is not null && cachedMaintenance.Updated <= now
                && now - cachedMaintenance.Updated < EventCalendarService.Lifetime;
            if (!force && eventsFresh && maintenanceFresh)
            {
                nextRefresh = NextExpiry(cached!, cachedMaintenance!);
                return;
            }

            Render();
            if (force || !eventsFresh)
            {
                try
                {
                    var fresh = await service.FetchAsync(now, current.Token);
                    current.Token.ThrowIfCancellationRequested();
                    snapshot = fresh;
                }
                catch (OperationCanceledException) when (current.IsCancellationRequested) { throw; }
                catch (Exception) when (!current.IsCancellationRequested)
                {
                    failed = true;
                }
            }
            if (force || !maintenanceFresh)
            {
                try
                {
                    var fresh = await service.FetchMaintenanceAsync(now, current.Token);
                    current.Token.ThrowIfCancellationRequested();
                    maintenanceSnapshot = fresh;
                    maintenanceChanged?.Invoke(fresh.Window);
                }
                catch (OperationCanceledException) when (current.IsCancellationRequested) { throw; }
                catch (Exception) when (!current.IsCancellationRequested)
                {
                    maintenanceFailed = true;
                }
            }
            var eventExpiry = failed || snapshot is null
                ? now + EventCalendarService.Lifetime : snapshot.Updated + EventCalendarService.Lifetime;
            var maintenanceExpiry = maintenanceFailed || maintenanceSnapshot is null
                ? now + EventCalendarService.Lifetime : maintenanceSnapshot.Updated + EventCalendarService.Lifetime;
            nextRefresh = eventExpiry <= maintenanceExpiry ? eventExpiry : maintenanceExpiry;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception) when (current.IsCancellationRequested) { }
        catch (Exception)
        {
            failed = true;
            nextRefresh = clock.GetUtcNow() + EventCalendarService.Lifetime;
        }
        finally
        {
            if (request == current)
            {
                request = null;
                IsLoading = false;
                Render();
            }
        }
    }

    private static DateTimeOffset NextExpiry(CalendarSnapshot events, MaintenanceSnapshot maintenance)
    {
        var eventExpiry = events.Updated + EventCalendarService.Lifetime;
        var maintenanceExpiry = maintenance.Updated + EventCalendarService.Lifetime;
        return eventExpiry <= maintenanceExpiry ? eventExpiry : maintenanceExpiry;
    }

    private void Render()
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(BeijingNow().DateTime);
        var culture = CultureInfo.CurrentCulture;
        Status = IsLoading ? text.T(LocalizationKeys.EventCalendarLoading)
            : snapshot is null ? text.T(LocalizationKeys.EventCalendarError)
            : text.F(failed ? LocalizationKeys.EventCalendarOffline : LocalizationKeys.EventCalendarUpdated,
                BeijingTime(snapshot.Updated).ToString("MM/dd HH:mm", CultureInfo.CurrentCulture));
        RenderMaintenance(now);
        var active = new List<CalendarOccurrence>();
        foreach (var item in snapshot?.Events ?? [])
        {
            if (item.End <= now) continue;
            var start = BeijingTime(item.Start);
            var end = BeijingTime(item.End);
            var firstDay = DateOnly.FromDateTime(start.DateTime);
            var lastDay = DateOnly.FromDateTime(end.DateTime);
            if (end.TimeOfDay == TimeSpan.Zero) lastDay = lastDay.AddDays(-1);
            if (lastDay >= firstDay) active.Add(new(item, firstDay, lastDay));
        }
        occurrences = [.. active];
        Rows = active.Select(o => o.Event).OrderBy(e => e.Start > now).ThenBy(e => e.Start > now ? e.Start : e.End)
            .Select(e => MakeRow(e, now)).ToArray();
        IsEmpty = !IsLoading && snapshot is not null && Rows.Count == 0;

        if (!calendarInitialized)
        {
            calendarMonth = new(today.Year, today.Month, 1);
            calendarInitialized = true;
        }
        calendarToday = today;
        if (renderedSnapshot != snapshot || renderedToday != today || renderedMonth != calendarMonth
            || !string.Equals(renderedCulture, culture.Name, StringComparison.Ordinal))
        {
            renderedSnapshot = snapshot;
            renderedToday = today;
            renderedMonth = calendarMonth;
            renderedCulture = culture.Name;
            BuildCalendar();
        }
    }

    private void RenderMaintenance(DateTimeOffset now)
    {
        if (maintenanceSnapshot?.Window is { } window && window.End > now)
        {
            if (window.Start <= now)
            {
                MaintenanceTitle = text.T(LocalizationKeys.EventCalendarMaintenanceActive);
                MaintenanceCountdown = FormatCountdown(window.End, now, LocalizationKeys.EventCalendarEnds);
                IsMaintenanceActive = true;
            }
            else
            {
                var start = BeijingTime(window.Start);
                MaintenanceTitle = text.F(LocalizationKeys.EventCalendarMaintenanceNext,
                    start.ToString("MM/dd HH:mm", CultureInfo.CurrentCulture));
                MaintenanceCountdown = FormatCountdown(window.Start, now, LocalizationKeys.EventCalendarStarts);
                IsMaintenanceActive = false;
            }
            return;
        }

        MaintenanceTitle = text.T(LocalizationKeys.EventCalendarMaintenanceTitle);
        MaintenanceCountdown = text.T(IsLoading && maintenanceSnapshot is null
            ? LocalizationKeys.EventCalendarMaintenanceLoading
            : maintenanceFailed ? LocalizationKeys.EventCalendarMaintenanceFailed : LocalizationKeys.EventCalendarMaintenanceUnavailable);
        IsMaintenanceActive = false;
    }

    private void BuildCalendar()
    {
        var culture = CultureInfo.CurrentCulture;
        var format = culture.DateTimeFormat;
        var firstDayOfWeek = format.FirstDayOfWeek;
        Weekdays = Enumerable.Range(0, 7)
            .Select(i => format.AbbreviatedDayNames[((int)firstDayOfWeek + i) % 7]).ToArray();
        MonthLabel = calendarMonth.ToDateTime(TimeOnly.MinValue).ToString("Y", culture);
        var offset = ((int)calendarMonth.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        var gridStart = calendarMonth.AddDays(-offset);
        var days = new List<CalendarDay>(42);
        for (var i = 0; i < 42; i++)
        {
            var date = gridStart.AddDays(i);
            var eventCount = occurrences.Count(o => o.Covers(date));
            var dateText = date.ToDateTime(TimeOnly.MinValue).ToString("D", culture);
            var countText = eventCount > 0
                ? text.F(LocalizationKeys.EventCalendarDayEventCount, eventCount)
                : text.T(LocalizationKeys.EventCalendarDayEmpty);
            days.Add(new(date, date.Day.ToString(culture), eventCount > 0, eventCount, date == calendarToday,
                date.Year == calendarMonth.Year && date.Month == calendarMonth.Month,
                $"{dateText} {countText}", countText));
        }
        Days = days;
    }

    private void ShowMonth(DateOnly month)
    {
        if (!calendarInitialized) return;
        calendarMonth = new(month.Year, month.Month, 1);
        Render();
    }

    private DateTimeOffset BeijingNow() => clock.GetUtcNow().ToOffset(BeijingOffset);

    private static DateTimeOffset BeijingTime(DateTimeOffset value) => value.ToOffset(BeijingOffset);

    private string FormatCountdown(DateTimeOffset target, DateTimeOffset now, LocalizationKeys key)
    {
        var minutes = (long)Math.Ceiling((target - now).TotalMinutes);
        return text.F(key, minutes / 1440, minutes / 60 % 24, minutes % 60);
    }

    private CalendarRow MakeRow(CalendarEvent item, DateTimeOffset now)
    {
        var active = item.Start <= now;
        var countdown = FormatCountdown(active ? item.End : item.Start, now,
            active ? LocalizationKeys.EventCalendarEnds : LocalizationKeys.EventCalendarStarts);
        var start = BeijingTime(item.Start);
        var end = BeijingTime(item.End);
        var period = $"{start:MM/dd HH:mm} – {end:MM/dd HH:mm}";
        var progress = active ? (now - item.Start) / (item.End - item.Start) * 100 : 0;
        return new(item.Name, item.Kind, period, countdown, progress, active);
    }
}
