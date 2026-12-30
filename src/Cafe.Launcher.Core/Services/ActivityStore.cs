using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// <c>games/&lt;gameId&gt;/activity.json</c> 的串行化存储实现：后台线程上的会话/任务事件均进入同一单调队列，
/// 避免并发读写互相覆盖，保持 30 天区间窗口，并以 <c>camelCase</c> + <c>schemaVersion: 1</c> +
/// ISO 8601 UTC 时间戳落盘。
/// </summary>
internal sealed class ActivityStore : IActivityStore
{
    private readonly LauncherDataRoot root;
    private readonly Lock gate = new();
    private Task pending = Task.CompletedTask;

    public ActivityStore(LauncherDataRoot root)
    {
        ArgumentNullException.ThrowIfNull(root);
        this.root = root;
    }

    public Task<ActivityData?> ReadAsync(DateTime localNow) =>
        Enqueue(localNow, change: null, reset: false);

    public Task<ActivityData?> UpdateAsync(DateTime localNow, Func<ActivityData, ActivityData> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return Enqueue(localNow, change, reset: false);
    }

    public Task<ActivityData?> ResetAsync(DateTime localNow) =>
        Enqueue(localNow, _ => new ActivityData(), reset: true);

    public Task FlushAsync()
    {
        lock (gate)
        {
            return pending;
        }
    }

    private Task<ActivityData?> Enqueue(DateTime localNow, Func<ActivityData, ActivityData>? change, bool reset)
    {
        var cutoff = PlayInterval.Timestamp(localNow.Date.AddDays(-29));
        lock (gate)
        {
            var previous = pending;
            var task = Task.Run(async () =>
            {
                // 队列只负责串行顺序，不让前驱操作的失败或取消毒化后续操作；
                // 前驱调用方仍通过自己的 Task 收到该次结果或异常。
                try
                {
                    await previous.ConfigureAwait(false);
                }
                catch
                {
                }

                try
                {
                    var type = CoreStrictStorageJsonContext.Default.ActivityDocument;
                    ActivityData? data;
                    if (!reset && File.Exists(root.ActivityPath))
                    {
                        var document = await AtomicJsonFileStore.ReadAsync(root.ActivityPath, type).ConfigureAwait(false);
                        if (document is null || !TryToDomain(document, out data))
                        {
                            return null;
                        }
                    }
                    else
                    {
                        data = new ActivityData();
                    }

                    if (change is not null)
                    {
                        data = change(data);
                    }

                    if (change is not null || data.Intervals.Any(item => item.Start < cutoff))
                    {
                        data = data with
                        {
                            Intervals = data.Intervals
                                .Where(item => item.End > cutoff && item.End > item.Start)
                                .Select(item => item with { Start = Math.Max(cutoff, item.Start) })
                                .ToArray()
                        };
                        await AtomicJsonFileStore.WriteAsync(root.ActivityPath, ToDocument(data), type).ConfigureAwait(false);
                    }

                    return data;
                }
                catch (Exception ex) when (StorageFailure.IsRecoverableOrInvalidJson(ex))
                {
                    return null;
                }
            });
            pending = task;
            return task;
        }
    }

    private static ActivityDocument ToDocument(ActivityData data) => new(
        ActivityDocument.CurrentSchemaVersion,
        data.Seconds,
        data.Sessions,
        data.Intervals
            .Select(i => new PlayIntervalDocument(
                DateTimeOffset.FromUnixTimeSeconds(i.Start).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                DateTimeOffset.FromUnixTimeSeconds(i.End).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)))
            .ToArray(),
        data.Recent
            .Select(e => new ActivityEntryDocument(
                ToUtcIsoString(e.At),
                e.Repair,
                e.Success,
                e.Stopped))
            .ToArray());

    private static bool TryToDomain(ActivityDocument document, out ActivityData data)
    {
        data = new ActivityData();
        if (document.SchemaVersion != ActivityDocument.CurrentSchemaVersion
            || document.Recent is null
            || document.Intervals is null)
        {
            return false;
        }

        var intervals = new PlayInterval[document.Intervals.Length];
        for (var i = 0; i < document.Intervals.Length; i++)
        {
            var entry = document.Intervals[i];
            if (entry is null
                || !TryParseTimestamp(entry.Start, out var start)
                || !TryParseTimestamp(entry.End, out var end))
            {
                return false;
            }

            intervals[i] = new PlayInterval(start.ToUnixTimeSeconds(), end.ToUnixTimeSeconds());
        }

        var recent = new ActivityEntry[document.Recent.Length];
        for (var i = 0; i < document.Recent.Length; i++)
        {
            var entry = document.Recent[i];
            if (entry is null || !TryParseTimestamp(entry.At, out var at))
            {
                return false;
            }

            recent[i] = new ActivityEntry(at.ToLocalTime().DateTime, entry.Repair, entry.Success, entry.Stopped);
        }

        data = new ActivityData
        {
            Seconds = document.Seconds,
            Sessions = document.Sessions,
            Intervals = intervals,
            Recent = recent
        };
        return true;
    }

    private static string ToUtcIsoString(DateTime value)
    {
        var offset = value.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(value, TimeSpan.Zero)
            : new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Local));
        return offset.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private static bool TryParseTimestamp(string? text, out DateTimeOffset timestamp) =>
        DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind | DateTimeStyles.AssumeUniversal,
            out timestamp);

    internal sealed record ActivityDocument(
        int SchemaVersion,
        long Seconds,
        int Sessions,
        PlayIntervalDocument[] Intervals,
        ActivityEntryDocument[] Recent)
    {
        public const int CurrentSchemaVersion = 1;
    }

    internal sealed record PlayIntervalDocument(string Start, string End);

    internal sealed record ActivityEntryDocument(string At, bool Repair, bool Success, bool Stopped);
}
