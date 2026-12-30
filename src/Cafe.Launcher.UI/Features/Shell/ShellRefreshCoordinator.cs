using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 基于共享的 <see cref="ActivityLifetime"/> 管理壳层刷新串行化与加载后收尾握手：
/// 同一时刻仅允许一次核心刷新、支持生命周期取消及停机排空。宿主状态加载、补充后台延续与
/// 加载后任务均以回调注入，使并发控制规则集中在一个小型模块中，而不散落在壳层协调器内。
/// </summary>
internal sealed class ShellRefreshCoordinator : IDisposable
{
    private readonly ActivityLifetime lifetime = new();
    private readonly object afterLoadLock = new();
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private readonly Func<CancellationToken, Task<bool>> loadHostStateAsync;
    private readonly Func<bool, CancellationToken, Task<Task>> afterLoadAsync;
    private readonly Func<CancellationToken, Task>? loadBackgroundContinuationAsync;

    private readonly List<Task> pendingAfterLoadTasks = [];
    private CancellationTokenSource? supplementalCts;
    private bool disposed;

    /// <summary>使用宿主状态加载、加载后收尾及可选的补充后台延续回调初始化协调器。</summary>
    public ShellRefreshCoordinator(
        Func<CancellationToken, Task<bool>> loadHostStateAsync,
        Func<bool, CancellationToken, Task<Task>> afterLoadAsync,
        Func<CancellationToken, Task>? loadBackgroundContinuationAsync = null)
    {
        this.loadHostStateAsync = loadHostStateAsync;
        this.afterLoadAsync = afterLoadAsync;
        this.loadBackgroundContinuationAsync = loadBackgroundContinuationAsync;
    }

    /// <summary>获取停机期间需要等待完成的加载后任务（如启动更新检查、补充状态加载）。</summary>
    internal Task PendingAfterLoadWork
    {
        get
        {
            lock (afterLoadLock)
            {
                pendingAfterLoadTasks.RemoveAll(static task => task.IsCompleted);
                return pendingAfterLoadTasks.Count switch
                {
                    0 => Task.CompletedTask,
                    1 => pendingAfterLoadTasks[0],
                    _ => Task.WhenAll(pendingAfterLoadTasks.ToArray())
                };
            }
        }
    }

    /// <summary>获取当前生命周期内所有刷新工作共享的取消令牌。</summary>
    public CancellationToken LifetimeToken => lifetime.LifetimeToken;

    /// <summary>
    /// 通过串行门重新加载宿主状态；加载成功后执行加载后任务（启动更新检查、持久化下载恢复）并保留
    /// 未完成任务供停机协调等待。补充后台任务在关键状态就绪后于串行门外启动，避免阻塞后续刷新或启动按钮。
    /// </summary>
    public async Task RefreshAsync(
        bool resumePersistedDownload,
        CancellationToken cancellationToken = default)
    {
        using var lease = lifetime.TryBegin();
        if (lease is null)
        {
            return;
        }

        using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetime.LifetimeToken);
        var refreshToken = refreshCts.Token;
        var loaded = false;
        var gateEntered = false;
        try
        {
            try
            {
                CancelPendingSupplemental();
                await refreshGate.WaitAsync(refreshToken);
                gateEntered = true;
                loaded = await loadHostStateAsync(refreshToken);
            }
            finally
            {
                if (gateEntered)
                {
                    refreshGate.Release();
                }
            }

            if (loaded)
            {
                // 即使刷新令牌恰在此刻取消也照常启动：补充加载入口的 finally 会负责结束远端卡片加载态。
                StartBackgroundContinuation();
            }

            if (!loaded || refreshToken.IsCancellationRequested)
            {
                return;
            }

            var pending = await afterLoadAsync(resumePersistedDownload, refreshToken);
            TrackPendingAfterLoad(pending);
        }
        catch (OperationCanceledException) when (refreshToken.IsCancellationRequested)
        {
        }
    }

    private void StartBackgroundContinuation()
    {
        if (loadBackgroundContinuationAsync is null)
        {
            return;
        }

        var lease = lifetime.TryBegin();
        if (lease is null)
        {
            return;
        }

        CancellationTokenSource? linkedCts = null;
        CancellationTokenSource? previous = null;
        Task run;
        try
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.LifetimeToken);
            lock (afterLoadLock)
            {
                previous = supplementalCts;
                supplementalCts = linkedCts;
            }

            CancelTokenSourceSafely(previous);
            run = RunBackgroundContinuationAsync(loadBackgroundContinuationAsync, linkedCts, lease);
        }
        catch
        {
            if (linkedCts is not null)
            {
                lock (afterLoadLock)
                {
                    if (ReferenceEquals(supplementalCts, linkedCts))
                    {
                        supplementalCts = null;
                    }
                }

                linkedCts.Dispose();
            }

            lease.Dispose();
            throw;
        }

        TrackPendingAfterLoad(run);
    }

    private async Task RunBackgroundContinuationAsync(
        Func<CancellationToken, Task> work,
        CancellationTokenSource linkedCts,
        IDisposable lease)
    {
        using (lease)
        using (linkedCts)
        {
            try
            {
                await work(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
            {
            }
            finally
            {
                lock (afterLoadLock)
                {
                    if (ReferenceEquals(supplementalCts, linkedCts))
                    {
                        supplementalCts = null;
                    }
                }
            }
        }
    }

    private void CancelPendingSupplemental()
    {
        CancellationTokenSource? previous;
        lock (afterLoadLock)
        {
            previous = supplementalCts;
            supplementalCts = null;
        }

        CancelTokenSourceSafely(previous);
    }

    private static void CancelTokenSourceSafely(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 延续任务已完成并释放了其取消令牌源。
        }
    }

    private void TrackPendingAfterLoad(Task pending)
    {
        if (pending.IsCompleted)
        {
            // 观察同步失败任务的异常，避免 TaskScheduler 触发 UnobservedTaskException。
            _ = pending.Exception;
            return;
        }

        lock (afterLoadLock)
        {
            pendingAfterLoadTasks.RemoveAll(static task => task.IsCompleted);
            pendingAfterLoadTasks.Add(pending);
        }
    }

    /// <summary>
    /// 标记生命周期进入停机状态，并返回在所有在途刷新完成后结束的任务。
    /// </summary>
    public Task BeginShutdown() => lifetime.BeginShutdown();

    /// <summary>取消生命周期令牌（及在途补充加载），使当前刷新工作尽快退出。</summary>
    public void CancelLifetime()
    {
        CancelPendingSupplemental();
        lifetime.Cancel();
    }

    /// <summary>等待在途刷新及尚未完成的加载后任务全部结束。</summary>
    public async Task WaitForShutdownWorkAsync(Task pendingRefreshes)
    {
        await pendingRefreshes;
        await PendingAfterLoadWork;
    }

    public void Dispose()
    {
        lock (afterLoadLock)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
        }

        lifetime.Dispose();
        refreshGate.Dispose();
    }
}
