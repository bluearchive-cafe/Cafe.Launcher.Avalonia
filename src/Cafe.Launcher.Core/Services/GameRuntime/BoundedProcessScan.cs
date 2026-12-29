using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 在后台线程上执行有时限的游戏进程查询，供文件操作、进程管理和会话看护共用。
/// </summary>
public static class BoundedProcessScan
{
    /// <summary>
    /// 闸门等扫描回答的时限。正常一次全系统进程枚举远不到一秒；限时只拦「枚举本身没有
    /// 答案」的那一档——游戏运行时反作弊内核组件在场，快照查询可能长期不返回，而扫描
    /// 正文是同步枚举、令牌拦不住它，不设限时会话就停在首个进度之前（界面停在
    /// 「正在生成文件列表」，取消也无人观察）。
    /// </summary>
    public static readonly TimeSpan DefaultScanTimeout = TimeSpan.FromSeconds(5);

    /// <summary>仅在允许继续时返回 null。扫描超时不能当作没有进程。</summary>
    public static async Task<GameProcessBlock?> FindBlockAsync(
        IGameProcessTracker gameProcessTracker,
        RunningGameQuery query,
        CancellationToken cancellationToken,
        TimeSpan? scanTimeout = null)
    {
        if (query.KnownExeNames.Count == 0)
        {
            return null;
        }

        var runningNames = await RunAsync(
            token => gameProcessTracker.FindRunningGameProcessesAsync(query, token),
            scanTimeout ?? DefaultScanTimeout,
            cancellationToken).ConfigureAwait(false);
        if (runningNames is null)
        {
            // 与「枚举抛异常按没在跑放行」（ADR-032 决策 6）相反：枚举**没有答案**时拒绝。
            // 异常是确定的读取失败、与游戏是否在跑无关；答不出来偏偏与游戏在跑相关——
            // 正是反作弊在场才挂得住枚举。闸门防的是在跑时改文件，「可能还在跑」时按
            // 拒绝处理是安全分支，而「请关闭游戏后重试」在两个世界里都是可动作的指引。
            return new GameProcessBlock.ScanUnavailable();
        }

        return runningNames.Count == 0 ? null : new GameProcessBlock.Running(runningNames);
    }

    /// <summary>
    /// 返回枚举结果；限时内没有答案时返回 <c>null</c>（未知，调用方不得据此判定进程缺席）。
    /// 取消优先于超时展开，按 <see cref="OperationCanceledException"/> 抛出。被落下的扫描
    /// 接一个观察续体，迟到的失败不会变成未观察异常。
    /// </summary>
    public static Task<IReadOnlyList<string>?> RunAsync(
        Func<CancellationToken, Task<IReadOnlyList<string>>> scan,
        TimeSpan timeout,
        CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<string>>(scan, timeout, cancellationToken);

    public static async Task<T?> RunAsync<T>(
        Func<CancellationToken, Task<T>> scan,
        TimeSpan timeout,
        CancellationToken cancellationToken)
        where T : class
    {
        var scanTask = Task.Run(() => scan(cancellationToken), CancellationToken.None);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeoutTask = Task.Delay(timeout, timeoutCts.Token);
        if (ReferenceEquals(await Task.WhenAny(scanTask, timeoutTask).ConfigureAwait(false), scanTask))
        {
            timeoutCts.Cancel();
            return await scanTask.ConfigureAwait(false);
        }

        _ = scanTask.ContinueWith(
            static abandoned => _ = abandoned.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }
}
