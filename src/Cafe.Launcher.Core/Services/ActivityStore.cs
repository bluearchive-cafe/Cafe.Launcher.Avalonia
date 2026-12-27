using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// <c>activity.json</c> 的串行化存储实现：后台线程上的会话/任务事件均进入同一单调队列，
/// 避免并发读写互相覆盖，并保持 30 天区间窗口。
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
                    var type = CoreStrictStorageJsonContext.Default.ActivityData;
                    var data = !reset && File.Exists(root.ActivityPath)
                        ? await AtomicJsonFileStore.ReadAsync(root.ActivityPath, type).ConfigureAwait(false)
                        : new ActivityData();
                    if (data?.Recent is null || data.Recent.Any(item => item is null))
                    {
                        return null;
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
                        await AtomicJsonFileStore.WriteAsync(root.ActivityPath, data, type).ConfigureAwait(false);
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
}
