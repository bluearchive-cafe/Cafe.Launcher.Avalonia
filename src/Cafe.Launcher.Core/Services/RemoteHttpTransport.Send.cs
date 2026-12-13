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

}
