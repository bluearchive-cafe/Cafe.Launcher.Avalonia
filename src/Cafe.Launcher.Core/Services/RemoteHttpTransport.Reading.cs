using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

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
    /// Buffers and deserializes a JSON body under two budgets: the per-read idle
    /// budget (<paramref name="idleReadTimeout"/>) and a total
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
        // JSON 的总时限覆盖打开正文、读取和反序列化。流式接口则从交付流时开始计时。
        var total = totalReadTimeout ?? DefaultTotalBodyTimeout;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(total);
        var token = budget.Token;
        try
        {
            await using var stream = await OpenBodyAsync(response.Content, token).ConfigureAwait(false);
            using var reader = new ResponseBodyReader(stream, idleReadTimeout);
            using var buffer = await BufferJsonAsync(reader, response, requestUri, maxBytes, token).ConfigureAwait(false);
            try
            {
                return await JsonSerializer.DeserializeAsync(buffer, jsonTypeInfo, token).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                throw BuildRemoteJsonException(requestUri, response, buffer, ex);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw ResponseBodyReader.CreateTotalTimeoutException(total);
        }
    }

    private static async Task<Stream> OpenBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsBodyReadTransportFailure(ex))
        {
            throw WrapBodyReadFailure(ex);
        }
    }

    private static async Task<MemoryStream> BufferJsonAsync(
        ResponseBodyReader reader,
        HttpResponseMessage response,
        Uri? requestUri,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        try
        {
            return await RemoteBodyReader.ReadAllAsync(
                reader.ReadAsync, maxBytes, response.Content.Headers.ContentLength, cancellationToken).ConfigureAwait(false);
        }
        catch (RemoteBodyTooLargeException ex)
        {
            throw BuildResponseTooLargeException(requestUri, response, maxBytes, ex);
        }
        catch (Exception ex) when (IsBodyReadTransportFailure(ex))
        {
            throw WrapBodyReadFailure(ex);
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
        int maxBytes,
        RemoteBodyTooLargeException error)
    {
        var invariant = CultureInfo.InvariantCulture;
        var declared = error.DeclaredBytes.HasValue
            ? error.DeclaredBytes.Value.ToString(invariant)
            : "unknown";
        // The oversized body is a deterministic answer for this URI: mark it so the retry
        // predicate does not treat it as a transient connection failure (AUD-NET-001).
        return RemoteHttpRequestService.CreateDeterministicFailure(
            $"Remote response exceeds the {maxBytes.ToString(invariant)}-byte limit "
            + $"(declared: {declared}, buffered: {error.ActualBytes.ToString(invariant)}). "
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
        var snapshot = buffer.GetBuffer().AsSpan(0, snapshotLength);
        var preview = BuildAsciiPreview(snapshot);
        var encodingHint = DetectCompression(snapshot);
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

    /// <summary>成功交付后由调用方释放响应和租约，正文的逐次读取不重新发起请求。</summary>
    private sealed class OwnedRemoteResponseBodyStream(
        Stream content,
        LeasedResponse response,
        TimeSpan? idleReadTimeout,
        TimeSpan? totalBodyTimeout) : Stream
    {
        private readonly ResponseBodyReader reader = new(content, idleReadTimeout, totalBodyTimeout);
        private bool disposed;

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
            try
            {
                return await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBodyReadTransportFailure(ex))
            {
                throw WrapBodyReadFailure(ex);
            }
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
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
            if (disposing && !disposed)
            {
                disposed = true;
                reader.Dispose();
                // HttpContent 持有 ReadAsStreamAsync 返回的流，释放响应即释放该流。
                response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                if (!disposed)
                {
                    await content.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                await base.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
