using System;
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
    /// <summary>响应和连接租约一起移交，关闭正文后才能释放租约。</summary>
    private readonly struct LeasedResponse(HttpClientLease lease, HttpResponseMessage message) : IDisposable
    {
        public HttpResponseMessage Message { get; } = message;

        public void Dispose()
        {
            using (lease)
            {
                Message.Dispose();
            }
        }
    }

    private Task<T> ExecuteWithRetryAsync<T>(
        RemoteRequestOptions policy,
        Func<CancellationToken, Task<T>> attempt,
        CancellationToken cancellationToken) =>
        RetryPolicy.ExecuteWithRetryAsync(
            attempt,
            policy.MaxAttempts,
            i => policy.Backoff!(i),
            cancellationToken,
            ex => IsRetryable(policy.RetryScope, ex),
            delayAsync);

    private async Task<T?> SendJsonOnceAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions policy,
        CancellationToken cancellationToken)
    {
        using var response = await SendOnceAsync(uri, policy, cancellationToken).ConfigureAwait(false);
        return await DeserializeJsonAsync(
            response.Message,
            uri,
            jsonTypeInfo,
            MaxBufferedJsonBytes,
            cancellationToken,
            idleReadTimeout,
            policy.TotalBodyTimeout ?? defaultTotalBodyTimeout).ConfigureAwait(false);
    }

    // 两种请求都在成功取得响应头后转交所有权。JSON 在重试范围内读完正文，
    // 流式请求只重试到响应头，后续由调用方持有流。
    private async Task<LeasedResponse> SendOnceAsync(
        Uri uri,
        RemoteRequestOptions policy,
        CancellationToken cancellationToken)
    {
        var lease = await createLeaseAsync(
            policy.ProxyMode ?? resolveProxyMode(), policy.Timeout, cancellationToken).ConfigureAwait(false);
        HttpResponseMessage? response = null;
        try
        {
            response = await RemoteHttpRequestService.SendAsync(
                lease.Client,
                uri,
                current => BuildRequest(current, policy),
                urlValidator,
                cancellationToken,
                connectionProxy: lease.ConnectionProxy).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return new LeasedResponse(lease, response);
        }
        catch
        {
            using (lease)
            {
                response?.Dispose();
            }
            throw;
        }
    }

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
}
