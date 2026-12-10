using System.Diagnostics;
using Cafe.Launcher.Services;
using Xunit;

namespace Cafe.Launcher.Tests;

public sealed class CrossProcessPollingListenerTests
{
    [Fact]
    public void Listen_WhenSignalWaitReportsSignal_RaisesCallbackOncePerSignal()
    {
        var firstWaitEntered = new ManualResetEventSlim(false);
        var callbackInvoked = new ManualResetEventSlim(false);
        var callbackCount = 0;
        var isFirstWait = true;
        using var listener = new CrossProcessPollingListener(
            _ =>
            {
                if (isFirstWait)
                {
                    isFirstWait = false;
                    firstWaitEntered.Set();
                    return true;
                }

                Thread.Sleep(5);
                return false;
            },
            () =>
            {
                Interlocked.Increment(ref callbackCount);
                callbackInvoked.Set();
            });

        Assert.True(firstWaitEntered.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");
        Assert.True(callbackInvoked.Wait(TimeSpan.FromSeconds(5)), "callback was never raised");

        // 一次信号只触发一次回调；随后的空轮询不得再触发。
        Thread.Sleep(60);
        Assert.Equal(1, Volatile.Read(ref callbackCount));
        Assert.False(listener.IsCancellationRequested);
    }

    [Fact]
    public void Listen_WhenCancelledDuringWait_DropsLateSignalWithoutCallback()
    {
        var enteredWait = new ManualResetEventSlim(false);
        var callbackCount = 0;
        CrossProcessPollingListener? listener = null;
        using var owned = new CrossProcessPollingListener(
            _ =>
            {
                if (!enteredWait.IsSet)
                {
                    enteredWait.Set();
                    // 阻塞"等待"直到外部 Dispose 取消，然后上报一个"迟到"的信号。
                    var startedAt = Stopwatch.GetTimestamp();
                    var timeout = TimeSpan.FromSeconds(5);
                    while (listener is null
                        || (!listener.IsCancellationRequested && Stopwatch.GetElapsedTime(startedAt) < timeout))
                    {
                        Thread.Sleep(5);
                    }

                    return true;
                }

                Thread.Sleep(5);
                return false;
            },
            () => Interlocked.Increment(ref callbackCount));
        listener = owned;

        Assert.True(enteredWait.Wait(TimeSpan.FromSeconds(5)), "listener never started polling");
        owned.Dispose();

        Assert.Equal(0, Volatile.Read(ref callbackCount));
    }

    [Fact]
    public void Dispose_StopsPollingLoopAndIsIdempotent()
    {
        var waitCallCount = 0;
        var listener = new CrossProcessPollingListener(
            _ =>
            {
                Interlocked.Increment(ref waitCallCount);
                Thread.Sleep(5);
                return false;
            },
            () => { });

        listener.Dispose();
        var countAfterDispose = Volatile.Read(ref waitCallCount);

        listener.Dispose();

        // 观察窗必须大于 1× 生产轮询间隔（250ms）：注入缝的假等待只睡 5ms，因此
        // 紧旋式泄漏几毫秒就能暴露；但一个「忽略取消、仍按生产节奏自延时 250ms
        // 运行」的回归只有超过一个完整轮询间隔的窗口才能被抓到。
        Thread.Sleep(400);
        Assert.True(Volatile.Read(ref waitCallCount) <= countAfterDispose + 1,
            "polling loop kept running after disposal");
        Assert.True(listener.IsCancellationRequested);
    }

    [Fact]
    public void Listen_WhenSignalWaitReturnsTrueTwice_RaisesOneCallbackPerSignal()
    {
        var secondCallbackInvoked = new ManualResetEventSlim(false);
        var callbackCount = 0;
        // 前两次“等待”报告有信号，之后恒为空轮询；每次 true 应恰好触发一次回调。
        var remainingTrues = 2;
        using var listener = new CrossProcessPollingListener(
            _ => remainingTrues-- > 0,
            () =>
            {
                if (Interlocked.Increment(ref callbackCount) == 2)
                {
                    secondCallbackInvoked.Set();
                }
            });

        Assert.True(secondCallbackInvoked.Wait(TimeSpan.FromSeconds(5)), "second callback was never raised");

        // 两次 true → 恰好两次回调；之后的空轮询不得追加。
        Thread.Sleep(60);
        Assert.Equal(2, Volatile.Read(ref callbackCount));
        Assert.False(listener.IsCancellationRequested);
    }

    [Fact]
    public void Listen_WhenSignalWaitThrows_StopsLoopSilentlyAndRemainsDisposable()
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
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref waitCallCount) >= 1, TimeSpan.FromSeconds(5)));
        Thread.Sleep(50);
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
