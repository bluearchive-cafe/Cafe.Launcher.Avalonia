using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 为同一条响应流的串行读取复用空闲计时器。只在等待网络字节时计时，
/// 不计入暂停和本地写入。可选总时限从构造时开始，跨多次读取持续生效。
/// 调用方保留流的所有权，并负责按通道区分网络异常与本地 I/O 异常。
/// </summary>
internal sealed class ResponseBodyReader(
    Stream stream,
    TimeSpan? idleReadTimeout = null,
    TimeSpan? totalReadTimeout = null) : IDisposable
{
    private readonly TimeSpan idleTimeout = idleReadTimeout ?? TimeSpan.FromSeconds(60);
    private readonly CancellationTokenSource? totalBudget = totalReadTimeout is { } total
        ? new CancellationTokenSource(total)
        : null;
    private CancellationTokenSource? readBudget;
    private CancellationToken callerToken;
    private bool disposed;

    /// <summary>调用方取消原样传播，超时转换成可重试的传输失败。</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var budget = GetReadBudget(cancellationToken);
        budget.CancelAfter(idleTimeout);
        try
        {
            return await stream.ReadAsync(buffer, budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (totalReadTimeout is { } total && totalBudget?.IsCancellationRequested == true)
            {
                throw CreateTotalTimeoutException(total);
            }

            throw new HttpRequestException(
                $"Remote response body stalled: no bytes within {FormatTimeout(idleTimeout)}.");
        }
        finally
        {
            budget.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    private CancellationTokenSource GetReadBudget(CancellationToken cancellationToken)
    {
        // 流式调用方可以逐次更换令牌。上次读取成功与解除计时之间也可能恰好触发超时，
        // 已取消的计时器不能复用，重建时仍须链接原有总时限。
        if (readBudget is null || callerToken != cancellationToken || readBudget.IsCancellationRequested)
        {
            readBudget?.Dispose();
            callerToken = cancellationToken;
            readBudget = totalBudget is null
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, totalBudget.Token);
        }

        return readBudget;
    }

    /// <summary>
    /// 打开 HTTP 响应正文流，并把打开阶段的正文传输失败交给调用方映射：
    /// 回调返回新异常时抛出该异常，返回 <see langword="null"/>（或原异常）时原样重抛。
    /// </summary>
    internal static async Task<Stream> OpenStreamAsync(
        HttpContent content,
        Func<Exception, Exception?>? translateTransportFailure,
        CancellationToken cancellationToken)
    {
        try
        {
            return await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            var translated = translateTransportFailure?.Invoke(exception);
            if (translated is not null && !ReferenceEquals(translated, exception))
            {
                throw translated;
            }

            throw;
        }
    }

    internal static HttpRequestException CreateTotalTimeoutException(TimeSpan timeout) =>
        new($"Remote response body exceeded the total read budget of {FormatTimeout(timeout)}.");

    private static string FormatTimeout(TimeSpan timeout) =>
        timeout.TotalSeconds >= 1
            ? $"{timeout.TotalSeconds:F0}s"
            : $"{timeout.TotalMilliseconds:F0}ms";

    public void Dispose()
    {
        disposed = true;
        readBudget?.Dispose();
        totalBudget?.Dispose();
    }
}
