using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services;
internal sealed partial class RemoteHttpTransport
{
    /// <summary>
    /// Upper bound for buffered JSON responses. Manifests and API envelopes are
    /// small metadata payloads (a manifest with tens of thousands of entries
    /// stays in the low-megabyte range), so this limit is generous while still
    /// preventing an errant remote payload — a CDN error page or a large binary
    /// blob served with a 200 status — from exhausting memory during startup.
    /// </summary>
    internal const int MaxBufferedJsonBytes = 64 * 1024 * 1024;

    /// <summary>
    /// Buffers a remote HTTP response body and deserializes it as JSON. When
    /// the body is not valid JSON (a CDN error page, compressed bytes served
    /// with a 200 status and no <c>Content-Encoding</c>, or a binary blob),
    /// throws a <see cref="JsonException"/> carrying the request URL, status
    /// code, content type and a hex/ASCII preview of the first bytes so the
    /// failure is actionable in logs. This replaces the opaque
    /// <c>ExpectedStartOfValueNotFound, 0x8B</c> message that the strict
    /// <see cref="Utf8JsonReader"/> emits on the first invalid byte, which
    /// carries no request context. Manifests and API envelopes are small
    /// metadata payloads, so buffering into memory is safe.
    /// </summary>
    internal static Task<T?> DeserializeJsonAsync<T>(
        HttpResponseMessage response,
        Uri? requestUri,
        JsonTypeInfo<T> jsonTypeInfo,
        CancellationToken cancellationToken) =>
        DeserializeJsonAsync<T>(response, requestUri, jsonTypeInfo, MaxBufferedJsonBytes, cancellationToken);

    /// <summary>
    /// Buffers and deserializes a JSON body under two budgets: the per-read idle
    /// budget (<paramref name="idleReadTimeout"/>) and, when set, a total
    /// wall-clock budget for the body (<paramref name="totalReadTimeout"/>). The
    /// idle budget alone cannot bound a body that keeps arriving one byte at a
    /// time; the total budget converts that into a retryable
    /// <see cref="HttpRequestException"/>, mirroring the stall path (AUD-NET-002).
    /// </summary>
    internal static async Task<T?> DeserializeJsonAsync<T>(
        HttpResponseMessage response,
        Uri? requestUri,
        JsonTypeInfo<T> jsonTypeInfo,
        int maxBytes,
        CancellationToken cancellationToken,
        TimeSpan? idleReadTimeout = null,
        TimeSpan? totalReadTimeout = null)
    {
        if (totalReadTimeout is not { } total)
        {
            return await ReadJsonBodyAsync<T>(
                    response, requestUri, jsonTypeInfo, maxBytes, idleReadTimeout, cancellationToken)
                .ConfigureAwait(false);
        }

        using var budget = new CancellationTokenSource(total);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        try
        {
            return await ReadJsonBodyAsync<T>(
                    response, requestUri, jsonTypeInfo, maxBytes, idleReadTimeout, linked.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 总预算触发时调用方令牌仍然有效：报「超过总时长」而不是取消，
            // 让既有重试/提示路径接手（与逐次停顿预算的归因一致）。
            throw new HttpRequestException(
                $"Remote response body exceeded the total read budget of {ResponseBodyReader.FormatTimeout(total)}.");
        }
    }

    private static async Task<T?> ReadJsonBodyAsync<T>(
        HttpResponseMessage response,
        Uri? requestUri,
        JsonTypeInfo<T> jsonTypeInfo,
        int maxBytes,
        TimeSpan? idleReadTimeout,
        CancellationToken cancellationToken)
    {
        Stream networkStream;
        try
        {
            networkStream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsBodyReadTransportFailure(ex))
        {
            throw WrapBodyReadFailure(ex);
        }

        await using (networkStream)
        {
            MemoryStream buffer;
            var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            try
            {
                buffer = await RemoteBodyReader.ReadAllAsync(
                    (chunk, ct) =>
                    {
                        ResponseBodyReader.EnsureLinkedCtsLive(ref idleCts, ct);
                        return ResponseBodyReader.ReadAsync(networkStream, chunk, idleCts, ct, idleReadTimeout).AsTask();
                    },
                    maxBytes,
                    response.Content.Headers.ContentLength,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (RemoteBodyTooLargeException tooLarge)
            {
                // 声明长度可判时两个字段都是声明值，流式越界时长度为零、声明为空——与分块读取
                // 尚未拿到 Content-Length 的事实一致。
                throw BuildResponseTooLargeException(
                    requestUri,
                    response,
                    tooLarge.ActualBytes,
                    tooLarge.DeclaredBytes);
            }
            catch (Exception ex) when (IsBodyReadTransportFailure(ex))
            {
                throw WrapBodyReadFailure(ex);
            }
            finally
            {
                idleCts.Dispose();
            }

            using (buffer)
            {
                buffer.Position = 0;

                try
                {
                    return await JsonSerializer
                        .DeserializeAsync<T>(buffer, jsonTypeInfo, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (JsonException ex)
                {
                    throw BuildRemoteJsonException(requestUri, response, buffer, ex);
                }
            }
        }
    }

    /// <summary>
    /// 流式读取远端响应体时，.NET 在 <see cref="HttpCompletionOption.ResponseHeadersRead"/>
    /// 下不会再把正文阶段的传输异常包装为 <see cref="HttpRequestException"/>：HTTP/2 PING 超时
    /// 与协议中止会以 <see cref="HttpProtocolException"/>（继承自 <see cref="HttpIOException"/>
    /// 与 <see cref="IOException"/>）浮出，连接重置与提前 EOF 以 <see cref="IOException"/> 浮出，
    /// 损坏的压缩流由 <c>BrotliStream</c>/<c>GZipStream</c> 以 <see cref="InvalidDataException"/> 浮出。
    /// 在传输边界统一收敛为 <see cref="HttpRequestException"/>（保留原始异常为
    /// <see cref="Exception.InnerException"/>），维持 <see cref="IRemoteHttpTransport"/>
    /// 的错误模式契约并让重试与代理→GitHub 回退正常接手。
    /// </summary>
    private static bool IsBodyReadTransportFailure(Exception exception) =>
        exception is IOException or InvalidDataException;

    private static HttpRequestException WrapBodyReadFailure(Exception exception) =>
        new($"Remote response body read failed: {exception.Message}", exception);

    /// <summary>
    /// Renders a request URI for a diagnostic message without its query string. Query values can
    /// carry credentials the endpoint accepts on their own — the resource panel's <c>uid</c> is one —
    /// and diagnostics are written to the log that the export feature always bundles, so the
    /// redaction happens here rather than at each call site.
    /// </summary>
    private static string DescribeUri(Uri? requestUri) =>
        requestUri?.GetLeftPart(UriPartial.Path) ?? "(unknown)";

    private static HttpRequestException BuildResponseTooLargeException(
        Uri? requestUri,
        HttpResponseMessage response,
        long actualBytes,
        long? declaredBytes)
    {
        var invariant = CultureInfo.InvariantCulture;
        var declared = declaredBytes.HasValue
            ? declaredBytes.Value.ToString(invariant)
            : "unknown";
        // The oversized body is a deterministic answer for this URI: mark it so the retry
        // predicate does not treat it as a transient connection failure (AUD-NET-001).
        return RemoteHttpRequestService.CreateDeterministicFailure(
            $"Remote response exceeds the {MaxBufferedJsonBytes.ToString(invariant)}-byte limit "
            + $"(declared: {declared}, buffered: {actualBytes.ToString(invariant)}). "
            + $"url: {DescribeUri(requestUri)} | "
            + $"status: {((int)response.StatusCode).ToString(invariant)} {response.ReasonPhrase} | "
            + $"content-type: {response.Content.Headers.ContentType?.ToString() ?? "(none)"}");
    }

    private static JsonException BuildRemoteJsonException(
        Uri? requestUri,
        HttpResponseMessage response,
        MemoryStream buffer,
        JsonException inner)
    {
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "(none)";
        var contentLength = response.Content.Headers.ContentLength;
        var snapshotLength = (int)Math.Min(buffer.Length, 16);
        var hex = snapshotLength > 0
            ? Convert.ToHexString(buffer.GetBuffer(), 0, snapshotLength)
            : "(empty)";
        var preview = BuildAsciiPreview(new ReadOnlySpan<byte>(buffer.GetBuffer(), 0, snapshotLength));
        var encodingHint = DetectCompression(new ReadOnlySpan<byte>(buffer.GetBuffer(), 0, snapshotLength));
        var invariant = CultureInfo.InvariantCulture;

        var message =
            $"Remote response is not valid JSON ({inner.Message}). "
            + $"url: {DescribeUri(requestUri)} | "
            + $"status: {((int)response.StatusCode).ToString(invariant)} {response.ReasonPhrase} | "
            + $"content-type: {contentType} | "
            + $"content-length: {(contentLength.HasValue ? contentLength.Value.ToString(invariant) : "unknown")} | "
            + $"actual-bytes: {buffer.Length.ToString(invariant)} | "
            + $"first-bytes: {hex} | "
            + $"preview: {preview}{encodingHint}";

        return new JsonException(message, inner);
    }

    private static string BuildAsciiPreview(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0)
        {
            return "(empty)";
        }

        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            chars[i] = b >= 0x20 && b < 0x7F ? (char)b : '.';
        }

        return new string(chars);
    }

    private static string DetectCompression(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            return " [looks gzip-compressed; Content-Encoding was not decompressed]";
        }

        if (bytes.Length >= 2 && bytes[0] == 0x78 && (bytes[1] == 0x9C || bytes[1] == 0x01 || bytes[1] == 0xDA))
        {
            return " [looks zlib/deflate-compressed]";
        }

        if (bytes.Length >= 4 && bytes[0] == 0x28 && bytes[1] == 0xB5 && bytes[2] == 0x2F && bytes[3] == 0xFD)
        {
            return " [looks zstd-compressed]";
        }

        if (bytes.Length >= 3 && bytes[0] == 0x42 && bytes[1] == 0x5A && bytes[2] == 0x68)
        {
            return " [looks bzip2-compressed]";
        }

        return "";
    }
    /// <summary>
    /// A response body stream that routes every read through the idle-read stall
    /// budget and releases the response message and its lease when disposed.
    /// When a total budget is supplied, it runs from hand-off to disposal and
    /// caps a body that keeps trickling bytes inside the idle budget
    /// (AUD-NET-002); downloads leave it unset because they are sized by content,
    /// not by metadata expectations. Synchronous reads are rejected — pooled
    /// HTTP content streams disallow them anyway, and the budgets are only
    /// defined for async reads.
    /// </summary>
    private sealed class OwnedRemoteResponseBodyStream : Stream
    {
        private readonly Stream content;
        private readonly HttpResponseMessage response;
        private readonly HttpClientLease lease;
        private readonly TimeSpan? idleReadTimeout;
        private readonly TimeSpan? totalBodyTimeout;
        private readonly CancellationTokenSource? totalBudget;
        private CancellationTokenSource? reusableReadCts;
        private CancellationToken reusableCallerToken;

        public OwnedRemoteResponseBodyStream(
            Stream content,
            HttpResponseMessage response,
            HttpClientLease lease,
            TimeSpan? idleReadTimeout,
            TimeSpan? totalBodyTimeout)
        {
            this.content = content;
            this.response = response;
            this.lease = lease;
            this.idleReadTimeout = idleReadTimeout;
            this.totalBodyTimeout = totalBodyTimeout;
            if (totalBodyTimeout is { } total)
            {
                totalBudget = new CancellationTokenSource(total);
            }
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var timeout = idleReadTimeout ?? ResponseBodyReader.DefaultIdleReadTimeout;
            var linked = EnsureReusableReadCts(cancellationToken);
            linked.CancelAfter(timeout);
            try
            {
                return await content.ReadAsync(buffer, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (totalBudget?.IsCancellationRequested == true)
                {
                    throw new HttpRequestException(
                        "Remote response body exceeded the total read budget of "
                        + $"{ResponseBodyReader.FormatTimeout(totalBodyTimeout!.Value)}.");
                }

                throw new HttpRequestException(
                    $"Remote response body stalled: no bytes within {ResponseBodyReader.FormatTimeout(timeout)}.");
            }
            catch (Exception ex) when (IsBodyReadTransportFailure(ex))
            {
                throw WrapBodyReadFailure(ex);
            }
            finally
            {
                linked.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }

        private CancellationTokenSource EnsureReusableReadCts(CancellationToken cancellationToken)
        {
            var canReuse = reusableReadCts is not null
                && reusableCallerToken == cancellationToken
                && (!reusableReadCts.IsCancellationRequested
                    || cancellationToken.IsCancellationRequested
                    || totalBudget?.IsCancellationRequested == true);
            if (!canReuse)
            {
                reusableReadCts?.Dispose();
                reusableCallerToken = cancellationToken;
                reusableReadCts = totalBudget is null
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, totalBudget.Token);
            }

            return reusableReadCts!;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("Remote response bodies support asynchronous reads only.");

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                reusableReadCts?.Dispose();
                totalBudget?.Dispose();
                content.Dispose();
                response.Dispose();
                lease.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            reusableReadCts?.Dispose();
            totalBudget?.Dispose();
            await content.DisposeAsync().ConfigureAwait(false);
            response.Dispose();
            lease.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }

}
