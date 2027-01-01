using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Services;

internal sealed record CalendarFeed(CalendarItem?[]? Activities);
internal sealed record CalendarItem(string? Name, string? Kind, string? StartTime, string? EndTime);
internal sealed record CalendarEvent(string Name, string Kind, DateTimeOffset Start, DateTimeOffset End);
internal sealed record CalendarSnapshot(DateTimeOffset Updated, CalendarEvent[] Events);
internal sealed record MaintenanceNewsFeed(MaintenanceNewsMeta? Meta, MaintenanceNewsData? Data);
internal sealed record MaintenanceNewsMeta(bool Ok);
internal sealed record MaintenanceNewsData(MaintenanceNewsRow[]? Rows);
internal sealed record MaintenanceNewsRow(string? Summary, long PublishTime);
internal sealed record MaintenanceWindow(DateTimeOffset Start, DateTimeOffset End);
internal sealed record MaintenanceSnapshot(DateTimeOffset Updated, MaintenanceWindow? Window);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CalendarFeed))]
[JsonSerializable(typeof(CalendarSnapshot))]
[JsonSerializable(typeof(MaintenanceNewsFeed))]
[JsonSerializable(typeof(MaintenanceSnapshot))]
internal sealed partial class CalendarJsonContext : JsonSerializerContext;

internal sealed partial class EventCalendarService(IRemoteHttpTransport transport, LauncherDataRoot root)
{
    private static readonly Uri Endpoint = new("https://starrailassistant.top/api/v1/activity/ba-jp.json");
    private static readonly Uri MaintenanceEndpoint = new("https://api-web.bluearchive.jp/api/news/list?typeId=3&pageNum=8&pageIndex=1");
    private static readonly TimeSpan JstOffset = TimeSpan.FromHours(9);
    private readonly string cachePath = Path.Combine(root.Root, "sra-ba-jp.json");
    private readonly string maintenanceCachePath = Path.Combine(root.Root, "ba-jp-maintenance.json");
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    internal async Task<CalendarSnapshot?> ReadCacheAsync(CancellationToken token)
    {
        try
        {
            var cache = await ReadJsonAsync(cachePath, CalendarJsonContext.Default.CalendarSnapshot, token)
                .ConfigureAwait(false);
            return cache is { Events: not null } && cache.Updated != default
                && cache.Events.All(e => e is not null && !string.IsNullOrWhiteSpace(e.Name) && e.End > e.Start)
                ? cache : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal async Task<CalendarSnapshot> FetchAsync(DateTimeOffset now, CancellationToken token)
    {
        var feed = await transport.GetJsonAsync(Endpoint, CalendarJsonContext.Default.CalendarFeed,
            new RemoteRequestOptions { Timeout = TimeSpan.FromSeconds(10), TotalBodyTimeout = TimeSpan.FromSeconds(15) },
            token).ConfigureAwait(false);
        if (feed?.Activities is null) throw new InvalidDataException();
        var events = new List<CalendarEvent>();
        foreach (var item in feed.Activities)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Name)
                || !TryTime(item.StartTime, out var start) || !TryTime(item.EndTime, out var end) || end <= start)
                continue;
            events.Add(new(item.Name.Trim(), item.Kind?.Trim() ?? "", start, end));
        }
        if (events.Count == 0 && feed.Activities.Length > 0) throw new InvalidDataException();
        var snapshot = new CalendarSnapshot(now, events.Distinct().ToArray());
        token.ThrowIfCancellationRequested();
        await WriteCacheAsync(cachePath, snapshot, CalendarJsonContext.Default.CalendarSnapshot, token).ConfigureAwait(false);
        return snapshot;
    }

    internal async Task<MaintenanceSnapshot?> ReadMaintenanceCacheAsync(CancellationToken token)
    {
        try
        {
            var cache = await ReadJsonAsync(maintenanceCachePath,
                CalendarJsonContext.Default.MaintenanceSnapshot, token).ConfigureAwait(false);
            return cache is not null && cache.Updated != default
                && (cache.Window is null || cache.Window.End > cache.Window.Start)
                ? cache : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal async Task<MaintenanceSnapshot> FetchMaintenanceAsync(DateTimeOffset now, CancellationToken token)
    {
        var feed = await transport.GetJsonAsync(MaintenanceEndpoint, CalendarJsonContext.Default.MaintenanceNewsFeed,
            new RemoteRequestOptions { Timeout = TimeSpan.FromSeconds(10), TotalBodyTimeout = TimeSpan.FromSeconds(15) },
            token).ConfigureAwait(false);
        if (feed?.Meta is not { Ok: true } || feed.Data?.Rows is null) throw new InvalidDataException();
        var snapshot = new MaintenanceSnapshot(now, FindMaintenanceWindow(feed.Data.Rows, now));
        token.ThrowIfCancellationRequested();
        await WriteCacheAsync(maintenanceCachePath, snapshot, CalendarJsonContext.Default.MaintenanceSnapshot, token)
            .ConfigureAwait(false);
        return snapshot;
    }

    private static async Task WriteCacheAsync<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken token)
    {
        try
        {
            await WriteJsonAsync(path, value, typeInfo, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only cache directory must not hide a successful response.
        }
    }

    private static async Task<T?> ReadJsonAsync<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync(stream, typeInfo, token).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken token)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, value, typeInfo, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static MaintenanceWindow? FindMaintenanceWindow(IReadOnlyList<MaintenanceNewsRow> rows, DateTimeOffset now)
    {
        MaintenanceWindow? active = null;
        MaintenanceWindow? upcoming = null;
        foreach (var row in rows)
        {
            if (!TryParseMaintenanceWindow(row, out var window) || window.End <= now) continue;
            if (window.Start <= now)
            {
                if (active is null || window.End < active.End) active = window;
            }
            else if (upcoming is null || window.Start < upcoming.Start)
            {
                upcoming = window;
            }
        }
        return active ?? upcoming;
    }

    private static bool TryParseMaintenanceWindow(MaintenanceNewsRow row, out MaintenanceWindow window)
    {
        window = null!;
        if (row.PublishTime is <= 0 or > 253402300799999 || string.IsNullOrEmpty(row.Summary)) return false;
        var match = MaintenanceWindowPattern().Match(row.Summary);
        if (!match.Success) return false;
        var month = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var day = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var startHour = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        var startMinute = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
        var endHour = int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture);
        var endMinute = int.Parse(match.Groups[6].Value, CultureInfo.InvariantCulture);
        var published = DateTimeOffset.FromUnixTimeMilliseconds(row.PublishTime).ToOffset(JstOffset);
        MaintenanceWindow? best = null;
        var bestDistance = double.MaxValue;
        for (var yearOffset = -1; yearOffset <= 1; yearOffset++)
        {
            var year = published.Year + yearOffset;
            if (!TryMaintenanceDate(year, month, day, startHour, startMinute, out var start)
                || !TryMaintenanceDate(year, month, day, endHour, endMinute, out var end))
                continue;
            if (end <= start) end = end.AddDays(1);
            var distance = Math.Abs((start - published).TotalDays);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = new(start, end);
        }
        if (best is null) return false;
        window = best;
        return true;
    }

    private static bool TryMaintenanceDate(int year, int month, int day, int hour, int minute, out DateTimeOffset value)
    {
        value = default;
        if (month is < 1 or > 12 || hour is < 0 or > 23 || minute is < 0 or > 59) return false;
        if (day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        value = new DateTimeOffset(year, month, day, hour, minute, 0, JstOffset);
        return true;
    }

    [GeneratedRegex(@"(\d{1,2})/(\d{1,2})\s+(\d{1,2}):(\d{2})\s*[-–—~〜～]\s*(\d{1,2}):(\d{2})", RegexOptions.CultureInvariant)]
    private static partial Regex MaintenanceWindowPattern();

    private static bool TryTime(string? value, out DateTimeOffset time)
    {
        // SRA's offset-free JP feed uses China Standard Time, independent of the PC's time zone.
        if (DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local))
        {
            time = new DateTimeOffset(local, TimeSpan.FromHours(8));
            return true;
        }
        return DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out time);
    }
}
