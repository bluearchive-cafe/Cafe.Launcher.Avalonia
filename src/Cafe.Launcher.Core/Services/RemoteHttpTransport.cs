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

/// <summary>
/// The outbound remote-HTTP module for remote JSON/stream fetches — the API,
/// update, resource-panel and image-cache clients: one lease, one validation
/// pass, one redirect loop, one status enforcement, one buffering/streaming
/// guarantee per call. Callers describe <em>what</em> to fetch (a URI plus
/// optional per-call policy); the transport owns <em>how</em> it is fetched
/// safely — proxy-aware leasing, SSRF validation with per-URI egress
/// resolution, manual redirects, non-2xx rejection, the buffered-JSON size cap
/// with contextual parse errors, and the idle-read stall budget.
/// </summary>
/// <remarks>
/// <para>Interface contract (everything a caller must know):</para>
/// <para><b>Error modes.</b> Calls throw <see cref="HttpRequestException"/> for
/// DNS resolution failures, non-2xx answers, exceeded redirect limits, HTTPS→HTTP downgrade attempts, and
/// stalled, budget-exceeded or oversized bodies; <see cref="JsonException"/> for bodies that are
/// not valid JSON (the message carries the request URL, status, content type and
/// a byte preview, without the query string); <see cref="TaskCanceledException"/>
/// when the caller cancels or the lease timeout elapses; and
/// <see cref="InvalidOperationException"/> when the URL validator rejects a
/// target (scheme, port, userinfo, localhost, private address). There are no
/// other failure modes; there is deliberately no separate exception type.</para>
/// <para><b>Retries.</b> Each attempt re-leases a connection, so a retry never
/// reuses a failed connection. <see cref="RemoteRequestOptions.RetryScope"/>
/// selects which failures are retryable; <see cref="RemoteRequestOptions.MaxAttempts"/>
/// bounds the total attempts (1 = no retry), and backoff waits are injected so
/// tests never sleep. Envelope business codes are a caller concern and never
/// retried here.</para>
/// <para><b>Streams.</b> <see cref="GetStreamAsync"/> returns once headers are
/// validated; the returned <see cref="RemoteBody.Content"/> owns the response
/// and its lease and must be disposed by the caller. Every read passes through
/// the stall budget, so a silently stalled body surfaces as an
/// <see cref="HttpRequestException"/> instead of hanging forever.</para>
/// <para><b>Scope — there are two deliberate exits.</b> This module serves the
/// JSON/stream fetches listed above. The game-file download channel is the
/// second exit: a batch-scoped
/// <see cref="IDownloadTransportSource"/>/<see cref="IDownloadTransport"/>
/// wrapping one long-timeout lease from the same handler pool, sharing only the
/// per-hop send core (<see cref="RemoteHttpRequestService.SendAsync"/>) and
/// owning its own status and buffering discipline. The boundary is deliberate
/// (ADR-022): a guarantee stated here is not claimed by the download exit, and
/// the two exits are not to be merged without re-adjudicating.</para>
/// </remarks>
public interface IRemoteHttpTransport
{
    Task<T?> GetJsonAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<RemoteBody> GetStreamAsync(
        Uri uri,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Which failures a retried call may legitimately hit again. The scopes mirror
/// the disciplines the launcher's callers actually use; transient-status
/// classification (408/429/5xx) matches <c>LauncherApiClient.IsRetryableRequestFailure</c>.
/// Both scopes exclude deterministic no-answer failures — redirect limit, missing
/// Location, HTTPS→HTTP downgrade and oversized bodies — because retrying the same
/// target cannot change the outcome.
/// </summary>
public enum RemoteRetryScope
{
    /// <summary>Never retry. <see cref="RemoteRequestOptions.MaxAttempts"/> must be 1.</summary>
    None = 0,

    /// <summary>
    /// Retry only when no answer was produced at all: a connection-level
    /// <see cref="HttpRequestException"/> (status null) or an HttpClient timeout
    /// (<see cref="TaskCanceledException"/>). This is the resource panel's
    /// discipline, whose status enforcement sat outside its retry loop.
    /// </summary>
    Network,

    /// <summary>
    /// <see cref="Network"/> plus bodies that failed to parse as JSON and transient
    /// status answers (408, 429, 5xx).
    /// This is the manifest/envelope fetch discipline: a server that answered
    /// "try again shortly" is asked again, while 404-style authoritative answers
    /// are surfaced immediately.
    /// </summary>
    Transient
}

/// <summary>Per-call policy for <see cref="IRemoteHttpTransport"/>. Every field defaults, so a caller that wants plain defaults passes nothing.</summary>
public sealed record RemoteRequestOptions
{
    /// <summary>
    /// Overrides the proxy mode resolved from launcher settings for this call.
    /// The image cache pins <see cref="ProxyModes.Direct"/> this way; download
    /// sessions will use it for per-session policies.
    /// </summary>
    public string? ProxyMode { get; init; }

    /// <summary>Total attempts including the first. Must be 1 when <see cref="RetryScope"/> is <see cref="RemoteRetryScope.None"/>.</summary>
    public int MaxAttempts { get; init; } = 1;

    /// <summary>
    /// Wait before retry <paramref name="i"/> (0-based). Required whenever
    /// <see cref="MaxAttempts"/> exceeds 1; there is no silent default policy.
    /// </summary>
    public Func<int, TimeSpan>? Backoff { get; init; }

    /// <summary>Which failures are retryable. Only consulted when <see cref="MaxAttempts"/> exceeds 1.</summary>
    public RemoteRetryScope RetryScope { get; init; } = RemoteRetryScope.Network;

    /// <summary>
    /// Configures each request before it is sent. Invoked once per attempt and
    /// once per redirect hop, so time-signed headers (the API authorization
    /// header embeds the current Unix time) are recomputed instead of replayed.
    /// </summary>
    public Action<HttpRequestMessage>? ConfigureRequest { get; init; }

    /// <summary>
    /// Lease timeout for this call (covers the request until headers arrive
    /// under response-headers-read streaming). Null leaves the factory default.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Total wall-clock budget for reading the response body, on top of the
    /// per-read idle budget. For <see cref="IRemoteHttpTransport.GetJsonAsync{T}"/>
    /// a null value applies <see cref="RemoteHttpTransport.DefaultTotalBodyTimeout"/>
    /// because buffered JSON is bounded metadata; for
    /// <see cref="IRemoteHttpTransport.GetStreamAsync"/> a null value means no
    /// total cap, because the body may be an arbitrarily large download and the
    /// caller owns pacing it. Image fetches set it explicitly.
    /// </summary>
    public TimeSpan? TotalBodyTimeout { get; init; }
}

/// <summary>
/// A validated streaming response body. <see cref="Content"/> owns the response
/// message and its lease; disposing it releases everything the call held.
/// </summary>
public readonly record struct RemoteBody(Stream Content, long? DeclaredContentLength);

/// <summary>
/// Executes validated, proxy-aware remote HTTP requests and owns redirect,
/// retry, response-lifetime, buffering, and body-stall policies.
/// </summary>
internal sealed class RemoteHttpTransport : IRemoteHttpTransport
{
    private readonly Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync;
    private readonly IRemoteHttpUrlValidator urlValidator;
    private readonly Func<string> resolveProxyMode;
    private readonly Func<TimeSpan, CancellationToken, Task>? delayAsync;
    private readonly TimeSpan? idleReadTimeout;
    private readonly TimeSpan defaultTotalBodyTimeout;

    /// <summary>
    /// Default total body budget for buffered JSON calls (AUD-NET-002). The idle
    /// budget alone only bounds a stalled read; a server dripping bytes can keep
    /// resetting it and stretch a 64 MiB-capped body to hours. Metadata payloads
    /// arrive in seconds on any usable link, so two minutes is generous while
    /// still bounding a whole attempt.
    /// </summary>
    internal static readonly TimeSpan DefaultTotalBodyTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Production constructor — resolves proxy modes from launcher settings and leases from the shared factory.</summary>
    public RemoteHttpTransport(
        IRemoteHttpClientLeaseSource leaseSource,
        IRemoteHttpUrlValidator urlValidator,
        Func<string> resolveProxyMode)
        : this(
            (proxyMode, timeout, cancellationToken) =>
                leaseSource.CreateLeaseAsync(proxyMode, baseAddress: null, timeout, cancellationToken),
            urlValidator,
            resolveProxyMode,
            delayAsync: null,
            idleReadTimeout: null,
            totalBodyTimeout: null)
    {
    }

    /// <summary>
    /// Injectable constructor — accepts a lease factory and a fixed proxy mode
    /// for testability; tests hand back pre-configured clients (optionally with
    /// a connection proxy) instead of dialing real sockets. The backoff wait,
    /// idle-read and total-body budgets are injectable so tests never sleep
    /// real time.
    /// </summary>
    internal RemoteHttpTransport(
        Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync,
        IRemoteHttpUrlValidator urlValidator,
        string fixedProxyMode,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeSpan? idleReadTimeout = null,
        TimeSpan? totalBodyTimeout = null)
        : this(
            createLeaseAsync,
            urlValidator,
            () => fixedProxyMode,
            delayAsync,
            idleReadTimeout,
            totalBodyTimeout)
    {
    }

    private RemoteHttpTransport(
        Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync,
        IRemoteHttpUrlValidator urlValidator,
        Func<string> resolveProxyMode,
        Func<TimeSpan, CancellationToken, Task>? delayAsync,
        TimeSpan? idleReadTimeout,
        TimeSpan? totalBodyTimeout)
    {
        this.createLeaseAsync = createLeaseAsync;
        this.urlValidator = urlValidator;
        this.resolveProxyMode = resolveProxyMode;
        this.delayAsync = delayAsync;
        this.idleReadTimeout = idleReadTimeout;
        defaultTotalBodyTimeout = totalBodyTimeout ?? DefaultTotalBodyTimeout;
    }

    /// <inheritdoc />
    public async Task<T?> GetJsonAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var policy = Normalize(uri, options);
        return await RetryPolicy.ExecuteWithRetryAsync(
            async ct => await SendJsonOnceAsync(uri, jsonTypeInfo, policy, ct).ConfigureAwait(false),
            policy.MaxAttempts,
            i => policy.Backoff!(i),
            cancellationToken,
            ex => IsRetryable(policy.RetryScope, ex),
            delayAsync).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RemoteBody> GetStreamAsync(
        Uri uri,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var policy = Normalize(uri, options);
        var (lease, response) = await RetryPolicy.ExecuteWithRetryAsync(
            async ct => await SendStreamAttemptAsync(uri, policy, ct).ConfigureAwait(false),
            policy.MaxAttempts,
            i => policy.Backoff!(i),
            cancellationToken,
            ex => IsRetryable(policy.RetryScope, ex),
            delayAsync).ConfigureAwait(false);
        Stream content;
        try
        {
            content = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            response.Dispose();
            lease.Dispose();
            throw;
        }
        return new RemoteBody(
            new OwnedRemoteResponseBodyStream(
                content,
                response,
                lease,
                idleReadTimeout,
                policy.TotalBodyTimeout),
            response.Content.Headers.ContentLength);
    }

    private async Task<T?> SendJsonOnceAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions policy,
        CancellationToken cancellationToken)
    {
        using var lease = await LeaseAsync(policy, cancellationToken).ConfigureAwait(false);
        using var response = await SendAsync(uri, policy, lease, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await DeserializeJsonAsync<T>(
                response,
                uri,
                jsonTypeInfo,
                MaxBufferedJsonBytes,
                cancellationToken,
                idleReadTimeout,
                policy.TotalBodyTimeout ?? defaultTotalBodyTimeout).ConfigureAwait(false);
    }

    private async Task<(HttpClientLease Lease, HttpResponseMessage Response)> SendStreamAttemptAsync(
        Uri uri,
        RemoteRequestOptions policy,
        CancellationToken cancellationToken)
    {
        var lease = await LeaseAsync(policy, cancellationToken).ConfigureAwait(false);
        HttpResponseMessage? response = null;
        try
        {
            response = await SendAsync(uri, policy, lease, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }
        catch
        {
            response?.Dispose();
            lease.Dispose();
            throw;
        }

        return (lease, response);
    }

    private Task<HttpClientLease> LeaseAsync(RemoteRequestOptions policy, CancellationToken cancellationToken) =>
        createLeaseAsync(policy.ProxyMode ?? resolveProxyMode(), policy.Timeout, cancellationToken);

    private async Task<HttpResponseMessage> SendAsync(
        Uri uri,
        RemoteRequestOptions policy,
        HttpClientLease lease,
        CancellationToken cancellationToken) =>
        await RemoteHttpRequestService.SendAsync(
            lease.Client,
            uri,
            current => BuildRequest(current, policy),
            urlValidator,
            cancellationToken,
            connectionProxy: lease.ConnectionProxy).ConfigureAwait(false);

    private static HttpRequestMessage BuildRequest(Uri uri, RemoteRequestOptions policy)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        policy.ConfigureRequest?.Invoke(request);
        return request;
    }

    private static RemoteRequestOptions Normalize(Uri uri, RemoteRequestOptions? options)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var policy = options ?? new RemoteRequestOptions();
        if (policy.MaxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxAttempts must be at least 1.");
        }

        // A single attempt has no retry decision to make; accept any scope.
        if (policy.MaxAttempts == 1)
        {
            return policy;
        }
        if (policy.RetryScope == RemoteRetryScope.None)
        {
            throw new ArgumentException(
                "RetryScope None allows a single attempt; set MaxAttempts to 1 or pick a scope.",
                nameof(options));
        }

        if (policy.Backoff is null)
        {
            throw new ArgumentException(
                "Backoff is required when MaxAttempts exceeds 1; there is no silent default policy.",
                nameof(options));
        }

        return policy;
    }

    private static bool IsRetryable(RemoteRetryScope scope, Exception exception)
    {
        // Deterministic failures (redirect limit, missing Location, HTTPS→HTTP downgrade,
        // oversized body) look like "no response" connection failures by exception type and
        // status, but asking the same target again cannot change the answer — only
        // transient failures (timeouts, connection failures, 408/429/5xx) are retried.
        if (RemoteHttpRequestService.IsDeterministicFailure(exception))
        {
            return false;
        }

        return scope switch
        {
            RemoteRetryScope.Network => ProducedNoResponse(exception),
            RemoteRetryScope.Transient => exception is HttpRequestException { StatusCode: { } statusCode }
                ? statusCode == HttpStatusCode.RequestTimeout
                    || statusCode == HttpStatusCode.TooManyRequests
                    || (int)statusCode >= 500
                : exception is HttpRequestException or TaskCanceledException or JsonException,
            _ => false
        };
    }

    private static bool ProducedNoResponse(Exception exception) =>
        exception is HttpRequestException { StatusCode: null } or TaskCanceledException;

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
        await using var networkStream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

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
