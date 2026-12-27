using System.Diagnostics;
using Cafe.Launcher.Services;

namespace Cafe.Launcher.Tests;

public sealed class CrossProcessPollingListenerTests
{
    [Fact]
    public async Task Listen_WhenSignalWaitReportsSignal_RaisesCallbackOncePerSignal()
    {
        var firstWaitEntered = new ManualResetEventSlim(false);
        var callbackInvoked = new ManualResetEventSlim(false);
        var observedEmptyPolls = new ManualResetEventSlim(false);
        var releaseIdle = new ManualResetEventSlim(false);
        var callbackCount = 0;
        var emptyPollCount = 0;
        var isFirstWait = true;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                if (isFirstWait)
                {
                    isFirstWait = false;
                    firstWaitEntered.Set();
                    return true;
                }

                if (Interlocked.Increment(ref emptyPollCount) >= 3)
                {
                    observedEmptyPolls.Set();
                    releaseIdle.Wait(CrossProcessPollingListener.PollInterval);
                }

                return false;
            },
            () =>
            {
                Interlocked.Increment(ref callbackCount);
                callbackInvoked.Set();
            });

        try
        {
            Assert.True(firstWaitEntered.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");
            Assert.True(callbackInvoked.Wait(TimeSpan.FromSeconds(5)), "callback was never raised");

            // 一次信号只触发一次回调；随后的空轮询不得再触发。
            Assert.True(observedEmptyPolls.Wait(TimeSpan.FromSeconds(5)), "subsequent empty polls never ran");
            Assert.Equal(1, Volatile.Read(ref callbackCount));
            Assert.False(listener.IsCancellationRequested);
        }
        finally
        {
            releaseIdle.Set();
            listener.Dispose();
            await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Listen_WhenCancelledDuringWait_DropsLateSignalWithoutCallback()
    {
        var enteredWait = new ManualResetEventSlim(false);
        var releaseWait = new ManualResetEventSlim(false);
        var callbackCount = 0;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                enteredWait.Set();
                // 阻塞"等待"直到外部 Dispose 取消，然后上报一个"迟到"的信号。
                releaseWait.Wait(TimeSpan.FromSeconds(5));
                return true;
            },
            () => Interlocked.Increment(ref callbackCount));

        try
        {
            Assert.True(enteredWait.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");
            listener.Dispose();
            releaseWait.Set();
            await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, Volatile.Read(ref callbackCount));
        }
        finally
        {
            releaseWait.Set();
            listener.Dispose();
        }
    }

    [Fact]
    public async Task Dispose_StopsPollingLoopAndIsIdempotent()
    {
        var waitCallCount = 0;
        using var enteredWait = new ManualResetEventSlim(false);
        using var idleGate = new ManualResetEventSlim(false);
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                Interlocked.Increment(ref waitCallCount);
                enteredWait.Set();
                idleGate.Wait(TimeSpan.FromMilliseconds(5));
                return false;
            },
            () => { });

        Assert.True(enteredWait.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");

        listener.Dispose();
        idleGate.Set();
        await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));

        var countAfterDispose = Volatile.Read(ref waitCallCount);

        listener.Dispose();

        // 观察窗必须大于 1× 生产轮询间隔（250ms）：一个「忽略取消、仍按生产节奏自延时 250ms
        // 运行」的回归只有超过一个完整轮询间隔的窗口才能被抓到。
        await TestWait.HoldsForAsync(
            CrossProcessPollingListener.PollInterval + TimeSpan.FromMilliseconds(150),
            () => Volatile.Read(ref waitCallCount) == countAfterDispose,
            "polling loop kept running after disposal");
        Assert.True(listener.IsCancellationRequested);
    }

    [Fact]
    public async Task Listen_WhenSignalWaitReturnsTrueTwice_RaisesOneCallbackPerSignal()
    {
        var secondCallbackInvoked = new ManualResetEventSlim(false);
        var observedEmptyPolls = new ManualResetEventSlim(false);
        var releaseIdle = new ManualResetEventSlim(false);
        var callbackCount = 0;
        var emptyPollCount = 0;
        // 前两次“等待”报告有信号，之后恒为空轮询；每次 true 应恰好触发一次回调。
        var remainingTrues = 2;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                if (remainingTrues-- > 0)
                {
                    return true;
                }

                if (Interlocked.Increment(ref emptyPollCount) >= 3)
                {
                    observedEmptyPolls.Set();
                    releaseIdle.Wait(CrossProcessPollingListener.PollInterval);
                }

                return false;
            },
            () =>
            {
                if (Interlocked.Increment(ref callbackCount) == 2)
                {
                    secondCallbackInvoked.Set();
                }
            });

        try
        {
            Assert.True(secondCallbackInvoked.Wait(TimeSpan.FromSeconds(5)), "second callback was never raised");

            // 两次 true → 恰好两次回调；之后的空轮询不得追加。
            Assert.True(observedEmptyPolls.Wait(TimeSpan.FromSeconds(5)), "subsequent empty polls never ran");
            Assert.Equal(2, Volatile.Read(ref callbackCount));
            Assert.False(listener.IsCancellationRequested);
        }
        finally
        {
            releaseIdle.Set();
            listener.Dispose();
            await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Listen_WhenSignalWaitThrows_StopsLoopSilentlyAndRemainsDisposable()
    {
        var waitCallCount = 0;
        var callbackCount = 0;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                if (Interlocked.Increment(ref waitCallCount) == 1)
                {
                    throw new InvalidOperationException("simulated wait failure");
                }

                return false;
            },
            () => Interlocked.Increment(ref callbackCount));

        // 等待委托抛异常 → 监听循环按设计静默退出：不触发回调，Dispose 仍然安全。
        await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, Volatile.Read(ref waitCallCount));
        Assert.Equal(0, Volatile.Read(ref callbackCount));

        listener.Dispose();
        Assert.True(listener.IsCancellationRequested);
    }

    [Fact]
    public async Task Dispose_DoesNotWaitForThePollingLoopOnTheCallingThread()
    {
        // 退出清理跑在 UI 线程上：Dispose 只取消并把收尾排到线程池，绝不能等轮询循环
        // （审计 AUD-PERF-010）。这里把循环扣在一次轮询等待里，Dispose 必须在
        // 远小于该窗口的时间内返回。
        var enteredWait = new ManualResetEventSlim(false);
        var releaseWait = new ManualResetEventSlim(false);
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                enteredWait.Set();
                releaseWait.Wait(CrossProcessPollingListener.PollInterval * 4);
                return false;
            },
            () => { });

        try
        {
            Assert.True(enteredWait.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");

            var stopwatch = Stopwatch.StartNew();
            listener.Dispose();
            stopwatch.Stop();

            Assert.True(
                stopwatch.Elapsed < CrossProcessPollingListener.PollInterval,
                $"Dispose 在轮询循环上同步等待了 {stopwatch.Elapsed}。");
            // 收尾还未执行：循环仍被扣在等待里，说明 Dispose 没有等它结束。
            Assert.False(listener.PollingLoopCompletion.IsCompleted);
            Assert.True(listener.IsCancellationRequested);

            releaseWait.Set();
            await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            releaseWait.Set();
            listener.Dispose();
        }
    }

    [Fact]
    public async Task StopListening_CancelsWithoutWaiting_AndDropsTheLateSignal()
    {
        // 关闭请求阶段先停听：不等待循环，迟到信号也不再回调。
        var enteredWait = new ManualResetEventSlim(false);
        var releaseWait = new ManualResetEventSlim(false);
        var callbackCount = 0;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                enteredWait.Set();
                releaseWait.Wait(CrossProcessPollingListener.PollInterval * 4);
                return true;
            },
            () => Interlocked.Increment(ref callbackCount));

        try
        {
            Assert.True(enteredWait.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");

            listener.StopListening();

            Assert.True(listener.IsCancellationRequested);
            Assert.False(listener.PollingLoopCompletion.IsCompleted);

            releaseWait.Set();
            await listener.PollingLoopCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            // 取消之后才上报的信号必须被丢弃，而不是派发到已停听的监听器。
            Assert.Equal(0, Volatile.Read(ref callbackCount));
        }
        finally
        {
            releaseWait.Set();
            listener.Dispose();
        }
    }
}
