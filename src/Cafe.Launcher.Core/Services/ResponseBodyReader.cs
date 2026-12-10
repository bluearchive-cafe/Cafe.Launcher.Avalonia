using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// Bounds each streaming response-body read so a silently stalled connection
/// (headers received, then no bytes and no TCP reset) surfaces as an
/// <see cref="HttpRequestException"/> instead of hanging the caller forever.
/// Under <see cref="HttpCompletionOption.ResponseHeadersRead"/>, HttpClient.Timeout
/// only covers the time until headers arrive; the body read is otherwise unbounded.
/// The budget is idle-per-read — every successful read resets it by construction,
/// so slow-but-progressing transfers are never aborted, and a timeout converts to
/// <see cref="HttpRequestException"/> so existing retry/resume paths take over.
/// </summary>
internal static class ResponseBodyReader
{
    /// <summary>
    /// Idle budget applied to each body read. Generous enough for saturated links
    /// and CDN hiccups; a healthy connection delivers bytes far more often.
    /// </summary>
    public static readonly TimeSpan DefaultIdleReadTimeout = TimeSpan.FromSeconds(60);

    public static async Task<int> ReadAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken,
        TimeSpan? idleReadTimeout = null)
    {
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        return await ReadAsync(stream, buffer, idleCts, cancellationToken, idleReadTimeout)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 使用调用方复用的 linked <see cref="CancellationTokenSource"/> 执行单次带空闲超时的读取，
    /// 避免在流式读取热路径中按块反复分配和释放 CTS。每次读前重置计时，读后立刻解除计时。
    /// </summary>
    public static async ValueTask<int> ReadAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationTokenSource linkedCts,
        CancellationToken callerCancellationToken,
        TimeSpan? idleReadTimeout = null)
    {
        var timeout = idleReadTimeout ?? DefaultIdleReadTimeout;
        linkedCts.CancelAfter(timeout);
        try
        {
            return await stream.ReadAsync(buffer, linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!callerCancellationToken.IsCancellationRequested)
        {
            // The linked token fired while the caller's token is still live, so no
            // bytes arrived within budget: report a stall, not a cancellation.
            throw new HttpRequestException(
                $"Remote response body stalled: no bytes within {FormatTimeout(timeout)}.");
        }
        finally
        {
            linkedCts.CancelAfter(Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// 防御极小竞态窗口：若上一次读取刚成功返回、在解除计时前空闲计时器恰好触发，
    /// 则在下一轮读取前重建 linked CTS，避免误把下一块判成停滞。
    /// </summary>
    public static void EnsureLinkedCtsLive(
        ref CancellationTokenSource linkedCts,
        CancellationToken callerCancellationToken)
    {
        if (linkedCts.IsCancellationRequested && !callerCancellationToken.IsCancellationRequested)
        {
            linkedCts.Dispose();
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callerCancellationToken);
        }
    }

    internal static string FormatTimeout(TimeSpan timeout) =>
        timeout.TotalSeconds >= 1
            ? $"{timeout.TotalSeconds:F0}s"
            : $"{timeout.TotalMilliseconds:F0}ms";
}
