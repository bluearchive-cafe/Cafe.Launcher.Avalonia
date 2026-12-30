using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Services;

/// <summary>
/// 在后台任务中轮询跨进程信号端点（命名事件或本地套接字），并在消费到信号时触发注入的回调。
/// 将 250 ms 轮询间隔、自动复位及尽力而为清理的轮询契约封装在此模块中，与窗口启动逻辑解耦。
/// </summary>
internal sealed class CrossProcessPollingListener : IDisposable
{
    /// <summary>轮询间隔；关闭收尾的等待窗口由测试据此推导。</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly CancellationTokenSource cancellationTokenSource = new();
    private readonly Task listenerTask;
    private readonly Func<TimeSpan, bool> waitForSignal;
    private readonly Action onSignalRaised;
    private volatile bool stopRequested;
    private bool disposed;

    /// <summary>初始化监听器并启动后台轮询循环。</summary>
    public CrossProcessPollingListener(Func<TimeSpan, bool> waitForSignal, Action onSignalRaised)
    {
        this.waitForSignal = waitForSignal;
        this.onSignalRaised = onSignalRaised;
        listenerTask = Task.Run(Listen, cancellationTokenSource.Token);
    }

    /// <summary>获取监听器是否已请求停止；派发方应丢弃此后到达的迟到信号。</summary>
    public bool IsCancellationRequested => stopRequested;

    /// <summary>
    /// 后台轮询循环任务。<see cref="Dispose"/> 仅在该任务结束后才释放取消令牌源，
    /// 测试可据此确认清理前轮询循环已真正终止。
    /// </summary>
    internal Task PollingLoopCompletion => listenerTask;

    /// <summary>
    /// 只停止轮询，不等待也不释放资源的关闭请求阶段入口：先让转发信号不再派发，
    /// 退出时的资源收尾留给 <see cref="Dispose"/>。
    /// </summary>
    public void StopListening()
    {
        if (stopRequested)
        {
            return;
        }

        stopRequested = true;
        cancellationTokenSource.Cancel();
    }

    private void Listen()
    {
        try
        {
            while (!cancellationTokenSource.IsCancellationRequested)
            {
                if (!waitForSignal(PollInterval))
                {
                    continue;
                }

                if (cancellationTokenSource.IsCancellationRequested)
                {
                    return;
                }

                onSignalRaised();
            }
        }
        catch (Exception ex)
        {
            // 监听器已停止，属非关键路径。
            LauncherLog.LogSync(LogEntrySeverity.Warn, "CrossProcess", "listener loop exited: " + ex.Message);
        }
    }

    /// <summary>
    /// 停止并释放。退出清理运行在 UI 线程上，因此此处绝不同步等待轮询循环：
    /// 取消后循环至多再走完一个轮询间隔，收尾转到线程池执行，待任务结束后才释放令牌源，
    /// 避免迟到的续体注册到已释放的源。
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        StopListening();

        if (listenerTask.IsCompleted)
        {
            ReleaseCancellationSource();
            return;
        }

        _ = FinishThenReleaseAsync();
    }

    private async Task FinishThenReleaseAsync()
    {
        try
        {
            await listenerTask.ConfigureAwait(false);
        }
        catch
        {
            // 循环体自己吞掉异常；这里只保证释放前任务已经终结。
        }

        ReleaseCancellationSource();
    }

    private void ReleaseCancellationSource()
    {
        try
        {
            cancellationTokenSource.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 并发释放按幂等处理。
        }
    }
}
