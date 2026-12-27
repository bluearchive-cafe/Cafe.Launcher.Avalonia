using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// Owns shell refresh serialization and the after-load handshake on top of the shared
/// <see cref="ActivityLifetime"/>: one refresh at a time, lifetime cancellation, and the
/// drained-completion handshake. Host-state loading, supplemental background continuation
/// and after-load work are injected callbacks, so the concurrency rules live in one small
/// module instead of inside the shell coordinator.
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

    /// <summary>Initializes the coordinator with the host-state and after-load callbacks.</summary>
    public ShellRefreshCoordinator(
        Func<CancellationToken, Task<bool>> loadHostStateAsync,
        Func<bool, CancellationToken, Task<Task>> afterLoadAsync,
        Func<CancellationToken, Task>? loadBackgroundContinuationAsync = null)
    {
        this.loadHostStateAsync = loadHostStateAsync;
        this.afterLoadAsync = afterLoadAsync;
        this.loadBackgroundContinuationAsync = loadBackgroundContinuationAsync;
    }

    /// <summary>Gets the after-load work (startup update check, supplemental state) awaited during shutdown.</summary>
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

    /// <summary>Gets the lifetime token shared by all refresh work of this lifecycle.</summary>
    public CancellationToken LifetimeToken => lifetime.LifetimeToken;

    /// <summary>
    /// Reloads host state through the gate and, when loaded, runs the after-load
    /// work (startup update check, persisted-download resume) while retaining
    /// the outstanding after-load task for shutdown coordination. Supplemental
    /// background work starts once essential state is loaded and runs outside the
    /// refresh gate so it never blocks the next refresh or the launch button.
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
            // Continuation already completed and disposed its token source.
        }
    }

    private void TrackPendingAfterLoad(Task pending)
    {
        if (pending.IsCompleted)
        {
            // Observe any synchronous fault so TaskScheduler never raises UnobservedTaskException.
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
    /// Marks the lifecycle as shutting down and returns the task that completes
    /// when every active refresh has finished.
    /// </summary>
    public Task BeginShutdown() => lifetime.BeginShutdown();

    /// <summary>Cancels the lifetime token so in-flight refresh work unwinds.</summary>
    public void CancelLifetime()
    {
        CancelPendingSupplemental();
        lifetime.Cancel();
    }

    /// <summary>Waits for refresh work and the outstanding after-load task to settle.</summary>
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
