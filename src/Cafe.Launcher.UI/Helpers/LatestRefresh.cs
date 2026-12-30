using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 「最新胜出」的异步刷新槽：一次 <see cref="Run"/> 让上一次在飞的工作失效——
/// 取消它的令牌——只有最新一次的工作会继续走下去。此前各调用点自持一套陈旧判定
/// （裸 CTS 换取、代数计数、版本号加不可取消的防抖），语义相同、机制各异；收拢后槽
/// 只负责三件事：换取令牌、可选的防抖等待、把在飞任务暴露给 <see cref="Pending"/>
/// 供测试与「等待落定」的调用方观察。await 之后的陈旧判定留在各工作 lambda 里
/// （只有它们知道「应用结果」还要满足什么）；异常也由 lambda 自行处理，槽不吞。
/// </summary>
/// <remarks>
/// 槽在同一条 UI 线程上调用（与迁移前各站点的 CTS 换取一致）；工作延续不脱离调用方
/// 的同步上下文——多数工作 lambda 要回到 UI 线程写可观察状态。
/// </remarks>
internal sealed class LatestRefresh
{
    private CancellationTokenSource? cancellationTokenSource;
    private Task pending = Task.CompletedTask;

    /// <summary>获取最近一次启动的刷新任务，在该次执行结束时完成。</summary>
    public Task Pending => pending;

    /// <summary>
    /// 启动新的最新刷新任务并取消上一次任务。若指定了 <paramref name="debounce"/>，
    /// 则在延迟结束后才开始执行；等待窗口内若有更新的 <see cref="Run"/> 调用，会取消正在等待的任务。
    /// </summary>
    public void Run(TimeSpan? debounce, Func<CancellationToken, Task> work)
    {
        cancellationTokenSource?.Cancel();
        cancellationTokenSource?.Dispose();
        cancellationTokenSource = new CancellationTokenSource();
        var cancellationToken = cancellationTokenSource.Token;
        pending = RunLatestAsync(debounce, work, cancellationToken);
    }

    /// <summary>取消当前在飞的刷新任务，但不启动新任务。</summary>
    public void Cancel()
    {
        cancellationTokenSource?.Cancel();
        cancellationTokenSource?.Dispose();
        cancellationTokenSource = null;
    }

    private static async Task RunLatestAsync(
        TimeSpan? debounce,
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        if (debounce is { } delay)
        {
            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }

        await work(cancellationToken);
    }
}
