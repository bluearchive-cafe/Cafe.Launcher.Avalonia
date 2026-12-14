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
/// interrupted, stalled, budget-exceeded or oversized bodies; <see cref="JsonException"/> for bodies that are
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
internal sealed partial class RemoteHttpTransport : IRemoteHttpTransport
{
    private readonly Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync;
    private readonly RemoteHttpUrlValidator urlValidator;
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
        HttpClientFactory leaseSource,
        RemoteHttpUrlValidator urlValidator,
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
        RemoteHttpUrlValidator urlValidator,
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
        RemoteHttpUrlValidator urlValidator,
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
        catch (Exception ex) when (IsBodyReadTransportFailure(ex))
        {
            response.Dispose();
            lease.Dispose();
            throw WrapBodyReadFailure(ex);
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
}
