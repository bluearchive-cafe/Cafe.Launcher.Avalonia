using Cafe.Launcher.UI.Features.Shell;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 验证 ShellRefreshCoordinator 的并发与生命周期契约：
/// 刷新在信号量下串行化、关闭时先排空进行中的刷新再放行、
/// 刷新委托抛异常后协调器状态自愈、生命周期取消让在途刷新收尾。
/// 所有等待均通过 TCS 门控或有界 WaitAsync，不依赖真实时间。
/// </summary>
public sealed class ShellRefreshCoordinatorTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task RefreshAsync_ConcurrentRefreshes_RunSerializedWithoutOverlap()
    {
        // 每次刷新都在加载回调内被独立的 TCS 门控。若协调器未串行化,
        // 第二个刷新会在第一个仍持有信号量时进入加载回调,事件顺序将交错。
        var events = new List<string>();
        var eventsLock = new object();
        int callIndex = 0;
        var firstEntered = CreateSignal();
        var secondEntered = CreateSignal();
        var firstGate = CreateSignal();
        var secondGate = CreateSignal();

        void Record(string entry)
        {
            lock (eventsLock)
            {
                events.Add(entry);
            }
        }

        async Task<bool> LoadHostStateAsync(CancellationToken cancellationToken)
        {
            var index = Interlocked.Increment(ref callIndex);
            Record($"enter-{index}");
            (index == 1 ? firstEntered : secondEntered).TrySetResult();
            await (index == 1 ? firstGate : secondGate).Task;
            Record($"exit-{index}");
            return true;
        }

        using var coordinator = new ShellRefreshCoordinator(LoadHostStateAsync, CompletedAfterLoad);

        var firstRefresh = coordinator.RefreshAsync(resumePersistedDownload: false);
        await firstEntered.Task.WaitAsync(WaitTimeout);

        var secondRefresh = coordinator.RefreshAsync(resumePersistedDownload: false);
        // 第一个刷新仍持有信号量且尚未退出,第二个刷新此刻必然没进入加载回调。
        Assert.False(secondRefresh.IsCompleted);
        Assert.DoesNotContain("enter-2", events);

        firstGate.TrySetResult();
        await firstRefresh.WaitAsync(WaitTimeout);

        await secondEntered.Task.WaitAsync(WaitTimeout);
        secondGate.TrySetResult();
        await secondRefresh.WaitAsync(WaitTimeout);

        Assert.Equal(new[] { "enter-1", "exit-1", "enter-2", "exit-2" }, events);
    }

    [Fact]
    public async Task BeginShutdown_WithoutActiveRefresh_ReturnsCompletedTaskAndIgnoresLaterRefreshes()
    {
        int loadCalls = 0;
        using var coordinator = new ShellRefreshCoordinator(
            _ =>
            {
                loadCalls++;
                return Task.FromResult(true);
            },
            CompletedAfterLoad);

        // 初始 after-load 任务是已完成任务,排空握手无需等待。
        Assert.Same(Task.CompletedTask, coordinator.PendingAfterLoadWork);

        var drain = coordinator.BeginShutdown();
        Assert.True(drain.IsCompleted);

        // 关闭后的刷新按契约被静默忽略,不再触碰任何回调。
        await coordinator.RefreshAsync(resumePersistedDownload: false);

        Assert.Equal(0, loadCalls);
    }

    [Fact]
    public async Task RefreshAsync_WhenLoadThrows_PropagatesAndKeepsCoordinatorUsable()
    {
        int loadCalls = 0;
        using var coordinator = new ShellRefreshCoordinator(
            _ =>
            {
                loadCalls++;
                if (loadCalls == 1)
                {
                    throw new InvalidOperationException("host state load failed");
                }

                return Task.FromResult(true);
            },
            CompletedAfterLoad);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => coordinator.RefreshAsync(resumePersistedDownload: false));

        // 先验证协调器仍可用:第二次刷新照常执行(信号量已释放)。
        await coordinator.RefreshAsync(resumePersistedDownload: false);
        Assert.Equal(2, loadCalls);

        // 异常路径必须已递减活跃计数,否则排空握手会永远悬空。
        Assert.True(coordinator.BeginShutdown().IsCompleted);
    }

    [Fact]
    public async Task RefreshAsync_WhenLifetimeCancels_UnwindsInFlightRefreshAndCompletesDrain()
    {
        var entered = CreateSignal();
        using var coordinator = new ShellRefreshCoordinator(
            async refreshToken =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, refreshToken);
                return true;
            },
            CompletedAfterLoad);

        var refresh = coordinator.RefreshAsync(resumePersistedDownload: false);
        await entered.Task.WaitAsync(WaitTimeout);

        var drain = coordinator.BeginShutdown();
        coordinator.CancelLifetime();

        // 生命周期取消被 RefreshAsync 吞掉:任务正常完成而非抛出,
        // 活跃计数归零后驱动排空握手完成。
        await refresh.WaitAsync(WaitTimeout);
        await drain.WaitAsync(WaitTimeout);
    }

    [Fact]
    public async Task RefreshAsync_WhenLoaded_StoresAfterLoadWorkForShutdownHandshake()
    {
        var pendingSource = CreateSignal();
        bool? receivedResumeFlag = null;
        using var coordinator = new ShellRefreshCoordinator(
            _ => Task.FromResult(true),
            (resumePersistedDownload, _) =>
            {
                receivedResumeFlag = resumePersistedDownload;
                return Task.FromResult(pendingSource.Task);
            });

        // 刷新本身不等待 after-load 任务完成,启动更新检查因此能在后台运行。
        await coordinator.RefreshAsync(resumePersistedDownload: true);

        Assert.True(receivedResumeFlag);
        Assert.Same(pendingSource.Task, coordinator.PendingAfterLoadWork);

        var drain = coordinator.BeginShutdown();
        pendingSource.TrySetResult();
        await coordinator.WaitForShutdownWorkAsync(drain);
    }

    [Fact]
    public async Task WaitForShutdownWorkAsync_WhenMultipleRefreshesSpawnAfterLoadWork_AwaitsAllInFlightTasks()
    {
        var first = CreateSignal();
        var second = CreateSignal();
        var call = 0;
        using var coordinator = new ShellRefreshCoordinator(
            _ => Task.FromResult(true),
            (_, _) => Task.FromResult(++call == 1 ? first.Task : second.Task));

        await coordinator.RefreshAsync(resumePersistedDownload: false);
        await coordinator.RefreshAsync(resumePersistedDownload: false);

        var shutdownWait = coordinator.WaitForShutdownWorkAsync(coordinator.BeginShutdown());
        second.TrySetResult();
        await TestWait.HoldsForAsync(TestWait.PollInterval * 3, () => !shutdownWait.IsCompleted, "首个 after-load 任务未结束前关窗等待不得提前完成");

        first.TrySetResult();
        await shutdownWait.WaitAsync(WaitTimeout);
    }

    [Fact]
    public async Task RefreshAsync_AfterDispose_CompletesWithoutRunningWork()
    {
        int loadCalls = 0;
        var coordinator = new ShellRefreshCoordinator(
            _ =>
            {
                loadCalls++;
                return Task.FromResult(true);
            },
            CompletedAfterLoad);
        coordinator.Dispose();

        await coordinator.RefreshAsync(resumePersistedDownload: false);

        Assert.Equal(0, loadCalls);
    }

    /// <summary>构造带 RunContinuationsAsynchronously 的信号量,避免等待续体吞掉完成信号。</summary>
    [Fact]
    public async Task RefreshAsync_WhenBackgroundContinuationStalls_RefreshReturnsImmediatelyAndNextRefreshCancelsIt()
    {
        var firstStarted = CreateSignal();
        var firstCancelled = CreateSignal();
        var releaseUncooperative = CreateSignal();

        async Task BackgroundAsync(CancellationToken token)
        {
            firstStarted.TrySetResult();
            using var registration = token.Register(() => firstCancelled.TrySetResult());
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            catch (OperationCanceledException)
            {
            }
            // Simulate a task that only unwinds after its own work finishes.
            await releaseUncooperative.Task;
        }

        using var coordinator = new ShellRefreshCoordinator(
            _ => Task.FromResult(true),
            CompletedAfterLoad,
            BackgroundAsync);

        await coordinator.RefreshAsync(resumePersistedDownload: false).WaitAsync(WaitTimeout);
        await firstStarted.Task.WaitAsync(WaitTimeout);

        // The stalled background continuation does not block the next refresh, which cancels it.
        await coordinator.RefreshAsync(resumePersistedDownload: false).WaitAsync(WaitTimeout);
        await firstCancelled.Task.WaitAsync(WaitTimeout);

        var drain = coordinator.BeginShutdown();
        var shutdownWait = coordinator.WaitForShutdownWorkAsync(drain);
        Assert.False(shutdownWait.IsCompleted);

        coordinator.CancelLifetime();
        releaseUncooperative.TrySetResult();
        await shutdownWait.WaitAsync(WaitTimeout);
    }

    [Fact]
    public async Task BackgroundContinuation_WhileInFlight_HoldsActivityLifetimeLeaseUntilCompleted()
    {
        var started = CreateSignal();
        var afterDispose = CreateSignal();
        var linkedAfterDisposeSucceeded = CreateSignal();
        Exception? observedException = null;
        ShellRefreshCoordinator? coordinator = null;

        async Task BackgroundAsync(CancellationToken token)
        {
            started.TrySetResult();
            await afterDispose.Task;
            try
            {
                // ActivityLifetime.cancellation must not have been disposed while this lease is held.
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(
                    token,
                    coordinator!.LifetimeToken);
                linkedAfterDisposeSucceeded.TrySetResult();
            }
            catch (Exception ex)
            {
                observedException = ex;
                linkedAfterDisposeSucceeded.TrySetResult();
            }
        }

        coordinator = new ShellRefreshCoordinator(
            _ => Task.FromResult(true),
            CompletedAfterLoad,
            BackgroundAsync);

        await coordinator.RefreshAsync(resumePersistedDownload: false).WaitAsync(WaitTimeout);
        await started.Task.WaitAsync(WaitTimeout);

        var drain = coordinator.BeginShutdown();
        Assert.False(drain.IsCompleted);

        coordinator.Dispose();
        afterDispose.TrySetResult();

        await linkedAfterDisposeSucceeded.Task.WaitAsync(WaitTimeout);
        Assert.Null(observedException);
        await drain.WaitAsync(WaitTimeout);
    }

    [Fact]
    public async Task RefreshAsync_WhenQueuedRefreshStartsSecondBackgroundContinuation_CancelsFirstSupplementalCts()
    {
        var loadCall = 0;
        var firstLoadEntered = CreateSignal();
        var releaseFirstLoad = CreateSignal();
        var secondLoadEntered = CreateSignal();
        var releaseSecondLoad = CreateSignal();

        var backgroundCall = 0;
        var firstBackgroundStarted = CreateSignal();
        var firstBackgroundCancelled = CreateSignal();
        var secondBackgroundStarted = CreateSignal();
        var releaseSecondBackground = CreateSignal();

        async Task<bool> LoadHostStateAsync(CancellationToken _)
        {
            var index = Interlocked.Increment(ref loadCall);
            if (index == 1)
            {
                firstLoadEntered.TrySetResult();
                await releaseFirstLoad.Task;
            }
            else
            {
                secondLoadEntered.TrySetResult();
                await releaseSecondLoad.Task;
            }

            return true;
        }

        async Task BackgroundAsync(CancellationToken token)
        {
            var index = Interlocked.Increment(ref backgroundCall);
            if (index == 1)
            {
                firstBackgroundStarted.TrySetResult();
                using var registration = token.Register(() => firstBackgroundCancelled.TrySetResult());
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            else
            {
                secondBackgroundStarted.TrySetResult();
                await releaseSecondBackground.Task;
            }
        }

        using var coordinator = new ShellRefreshCoordinator(
            LoadHostStateAsync,
            CompletedAfterLoad,
            BackgroundAsync);

        // First refresh holds the gate; second refresh queues behind it after CancelPendingSupplemental saw null.
        var firstRefresh = coordinator.RefreshAsync(resumePersistedDownload: false);
        await firstLoadEntered.Task.WaitAsync(WaitTimeout);

        var secondRefresh = coordinator.RefreshAsync(resumePersistedDownload: false);

        releaseFirstLoad.TrySetResult();
        await firstRefresh.WaitAsync(WaitTimeout);
        await firstBackgroundStarted.Task.WaitAsync(WaitTimeout);

        // Second refresh now finishes loading and starts its own supplemental continuation,
        // which must cancel the first continuation's CTS instead of orphaning it.
        await secondLoadEntered.Task.WaitAsync(WaitTimeout);
        releaseSecondLoad.TrySetResult();
        await secondRefresh.WaitAsync(WaitTimeout);

        await secondBackgroundStarted.Task.WaitAsync(WaitTimeout);
        await firstBackgroundCancelled.Task.WaitAsync(WaitTimeout);

        var drain = coordinator.BeginShutdown();
        releaseSecondBackground.TrySetResult();
        await coordinator.WaitForShutdownWorkAsync(drain).WaitAsync(WaitTimeout);
    }

    private static TaskCompletionSource CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>默认 after-load 回调:立即返回一个已完成的后台任务。</summary>
    private static Func<bool, CancellationToken, Task<Task>> CompletedAfterLoad { get; } =
        (_, _) => Task.FromResult(Task.CompletedTask);
}
