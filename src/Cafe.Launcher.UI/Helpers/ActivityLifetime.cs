using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 活动生命周期：封闭新工作、给在飞工作发租约、停机时等待计数归零，并持有
/// 生命周期取消令牌。刷新协调器与游戏操作旅程各持有一个实例——共享的是这套状态机，不是
/// 状态本身；两者的停机互不牵连。刷新序列化门、加载后任务与下载停止原因的翻译都留在
/// 各自域内。
/// </summary>
internal sealed class ActivityLifetime : IDisposable
{
    private readonly object gate = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly CancellationToken token;

    private TaskCompletionSource? drained;
    private int activeCount;
    private bool shuttingDown;
    private bool disposed;
    private bool cancellationInProgress;
    private bool cancellationDisposed;

    public ActivityLifetime()
    {
        // 源释放后令牌仍可读取与传递；缓存一份，Dispose 之后访问属性不会抛。
        token = cancellation.Token;
    }

    /// <summary>获取是否已禁止新工作进入；在调用 <see cref="BeginShutdown"/> 或 <see cref="Dispose"/> 后为 <c>true</c>。</summary>
    public bool IsShuttingDown
    {
        get
        {
            lock (gate)
            {
                return shuttingDown;
            }
        }
    }

    /// <summary>获取会由 <see cref="Cancel"/> 和 <see cref="Dispose"/> 触发取消的生命周期令牌。</summary>
    public CancellationToken LifetimeToken => token;

    /// <summary>
    /// 启动一项工作并返回用于结束它的租约；若已开始停机或释放则返回 <c>null</c>。
    /// 同一租约重复释放只计数一次。
    /// </summary>
    public IDisposable? TryBegin()
    {
        lock (gate)
        {
            if (shuttingDown)
            {
                return null;
            }

            activeCount++;
            return new Lease(this);
        }
    }

    /// <summary>
    /// 停止接收新工作，并返回在所有未释放租约全部归还后完成的任务。
    /// 重复调用返回同一任务；若当前无在飞工作则直接返回已完成任务。
    /// </summary>
    public Task BeginShutdown()
    {
        lock (gate)
        {
            shuttingDown = true;
            if (activeCount == 0)
            {
                return drained?.Task ?? Task.CompletedTask;
            }

            drained ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return drained.Task;
        }
    }

    /// <summary>
    /// 取消生命周期令牌但不阻止新工作进入（例如刷新协调器先开启停机再取消在途刷新）。
    /// 该操作幂等，在释放后调用为空操作。
    /// </summary>
    public void Cancel()
    {
        lock (gate)
        {
            if (cancellationDisposed || cancellationInProgress)
            {
                return;
            }

            cancellationInProgress = true;
        }

        try
        {
            cancellation.Cancel();
        }
        finally
        {
            lock (gate)
            {
                cancellationInProgress = false;
            }

            TryDisposeCancellation();
        }
    }

    /// <summary>
    /// 禁止新工作进入、取消生命周期令牌，并在没有在飞租约时释放令牌源。
    /// 随时可安全调用，重复调用为空操作。
    /// </summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            shuttingDown = true;
        }

        Cancel();
        // Cancel 可能因另一线程正在取消而提前返回，释放检查要再走一次。
        TryDisposeCancellation();
    }

    private void Release()
    {
        TaskCompletionSource? completed;
        lock (gate)
        {
            activeCount--;
            completed = activeCount == 0 ? drained : null;
        }

        completed?.TrySetResult();
        TryDisposeCancellation();
    }

    /// <summary>
    /// 源只在「已释放、没有在飞租约、也没有正在进行的取消」时才真正 Dispose：取消是停机的
    /// 第一步，而租约由在飞工作自己收尾，两者可能并发，且
    /// <see cref="CancellationTokenSource.Dispose"/> 不能与其他成员并发调用。
    /// </summary>
    private void TryDisposeCancellation()
    {
        lock (gate)
        {
            if (!disposed || activeCount > 0 || cancellationInProgress || cancellationDisposed)
            {
                return;
            }

            cancellationDisposed = true;
        }

        cancellation.Dispose();
    }

    private sealed class Lease(ActivityLifetime owner) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                owner.Release();
            }
        }
    }
}
