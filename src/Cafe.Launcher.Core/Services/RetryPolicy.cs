using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 面向 HTTP 请求的共享重试策略，支持配置总尝试次数与退避时长计算。
/// </summary>
internal static class RetryPolicy
{
    /// <summary>
    /// 最多执行 <paramref name="maxAttempts"/> 次 <paramref name="action"/>。
    /// 仅在匹配的可重试网络异常发生时重试；调用方取消始终立即传播。
    /// </summary>
    /// <param name="action">要执行并可能重试的异步操作。</param>
    /// <param name="maxAttempts">总尝试次数（1 表示仅执行一次，不重试）。</param>
    /// <param name="backoff">第 <c>i</c> 次失败后的退避等待时长（从 0 开始）。</param>
    /// <param name="cancellationToken">取消令牌；触发取消时立即抛出异常。</param>
    /// <param name="onRetryableError">
    /// 可选异常过滤器，仅重试满足该谓词的异常；为 null 时默认匹配
    /// <c>ex is HttpRequestException or TaskCanceledException</c>。
    /// </param>
    /// <param name="delayAsync">
    /// 测试接缝：注入退避等待的实现，单元测试用它避免真实时间等待；
    /// 为 null 时使用 <see cref="Task.Delay(TimeSpan, CancellationToken)"/>。
    /// </param>
    public static async Task<T> ExecuteWithRetryAsync<T>(
        Func<CancellationToken, Task<T>> action,
        int maxAttempts,
        Func<int, TimeSpan> backoff,
        CancellationToken cancellationToken,
        Func<Exception, bool>? onRetryableError = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var isRetryable = onRetryableError ?? (ex => ex is HttpRequestException or TaskCanceledException);
        Func<TimeSpan, CancellationToken, Task> waitForBackoff = delayAsync ?? Task.Delay;
        Exception? lastException = null;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await action(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (isRetryable(ex))
            {
                lastException = ex;
                if (attempt >= maxAttempts - 1)
                {
                    throw;
                }

                await waitForBackoff(backoff(attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastException!;
    }
}
