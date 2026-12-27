using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed partial class RemoteHttpTransportTests
{
    private static readonly Uri StartUri = new("https://example.test/start");
    private static readonly Uri DataUri = new("https://example.test/data");
    private static readonly Uri ImageUri = new("https://example.test/image.png");
    private static readonly Uri ManifestUri = new("https://example.test/manifest");

    // ---- Redirect / proxy / Fake-IP semantics ----

    [Fact]
    public async Task GetStreamAsync_WhenRedirectTargetsLocalhost_BlocksBeforeSecondRequest()
    {
        var handler = ScriptedHandler.RedirectTo(new Uri("http://localhost/private"));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateTransport(handler).GetStreamAsync(new Uri("http://example.test/start")));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetStreamAsync_WhenConnectionRoutesThroughProxy_SkipsLocalDnsResolution()
    {
        var validator = new RemoteHttpUrlValidator(static (_, _) => throw new InvalidOperationException("DNS must not be resolved."));
        var transport = CreateTransport(ScriptedHandler.AlwaysOk(), validator: validator, connectionProxy: StubProxy.Routing);
        using var body = (await transport.GetStreamAsync(StartUri)).Content;
        Assert.True(body.CanRead);
    }

    [Fact]
    public async Task GetStreamAsync_WhenConnectionProxyBypassesUri_RunsLocalDnsValidation()
    {
        var resolvedHosts = new List<string>();
        var validator = new RemoteHttpUrlValidator((host, _) =>
        {
            resolvedHosts.Add(host);
            return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });
        var transport = CreateTransport(ScriptedHandler.AlwaysOk(), validator: validator, connectionProxy: StubProxy.Bypassing);
        using var body = (await transport.GetStreamAsync(StartUri)).Content;
        Assert.Equal(["example.test"], resolvedHosts);
    }

    [Theory]
    [InlineData("198.18.0.7", null, "connection refused", true)]
    [InlineData("fc00::1", "bypass", "host unreachable", true)]
    [InlineData("198.18.0.7", "routing", "proxy unreachable", false)]
    public async Task GetStreamAsync_WhenFailingOverFakeIpDns_AnnotatesOnlyDirectFailures(
        string resolvedIp, string? proxyKind, string errorMessage, bool expectedMarker)
    {
        IWebProxy? proxy = proxyKind switch
        {
            "bypass" => StubProxy.Bypassing,
            "routing" => StubProxy.Routing,
            _ => null
        };
        var transport = CreateTransport(
            new ScriptedHandler(ScriptedHandler.Fail(new HttpRequestException(errorMessage))),
            validator: ValidatorFor(resolvedIp),
            connectionProxy: proxy);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => transport.GetStreamAsync(StartUri));
        Assert.Equal(expectedMarker, RemoteHttpRequestService.HasFakeIpDnsMarker(exception));
    }

    [Fact]
    public async Task GetStreamAsync_WhenDirectConnectionSucceedsOverFakeIpDns_DoesNotThrow()
    {
        var transport = CreateTransport(ScriptedHandler.AlwaysOk(), validator: ValidatorFor("198.18.0.7"));
        using var body = (await transport.GetStreamAsync(StartUri)).Content;
        Assert.True(body.CanRead);
    }

    [Fact]
    public async Task GetStreamAsync_WhenCallerCancelsOverFakeIpDns_DoesNotAnnotate()
    {
        var transport = CreateTransport(new ScriptedHandler(ScriptedHandler.Cancel()), validator: ValidatorFor("198.18.0.7"));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => transport.GetStreamAsync(StartUri, cancellationToken: cts.Token));
        Assert.False(RemoteHttpRequestService.HasFakeIpDnsMarker(exception));
    }

    [Fact]
    public async Task GetStreamAsync_WhenResponseIsNotRedirect_ReturnsFirstResponse()
    {
        var handler = ScriptedHandler.AlwaysOk();
        using var body = (await CreateTransport(handler).GetStreamAsync(StartUri)).Content;
        Assert.Equal(0, await body.ReadAsync(new Memory<byte>(new byte[16])));
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetStreamAsync_WhenClientPrefersHttp2_AppliesPreferenceToManualRequest()
    {
        var handler = ScriptedHandler.AlwaysOk();
        var transport = CreateTransport(handler, configureClient: client =>
        {
            client.DefaultRequestVersion = HttpVersion.Version20;
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        });

        using var body = (await transport.GetStreamAsync(StartUri)).Content;
        Assert.Equal(HttpVersion.Version20, handler.RequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, handler.RequestVersionPolicy);
    }

    [Theory]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.Moved)]
    [InlineData(HttpStatusCode.RedirectMethod)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task GetStreamAsync_WhenRedirectUsesSupportedStatusCode_FollowsRelativeRedirect(HttpStatusCode statusCode)
    {
        var handler = ScriptedHandler.RedirectTo(new Uri("/final", UriKind.Relative), statusCode, thenOk: true);
        using var body = (await CreateTransport(handler).GetStreamAsync(StartUri)).Content;
        Assert.Equal(["https://example.test/start", "https://example.test/final"], handler.RequestUris);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStreamAsync_WhenRedirectHasNoLocationOrDowngradesScheme_Throws(bool downgradeScheme)
    {
        var handler = downgradeScheme
            ? ScriptedHandler.RedirectTo(new Uri("http://example.test/final"))
            : new ScriptedHandler(ScriptedHandler.Status(HttpStatusCode.Redirect));

        await Assert.ThrowsAsync<HttpRequestException>(() => CreateTransport(handler).GetStreamAsync(StartUri));
    }

    [Fact]
    public async Task GetStreamAsync_WhenRedirectLimitIsExceeded_ThrowsAfterSixRequests()
    {
        var handler = ScriptedHandler.EndlessRedirect();
        await Assert.ThrowsAsync<HttpRequestException>(() => CreateTransport(handler).GetStreamAsync(StartUri));
        Assert.Equal(6, handler.RequestCount);
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData("https://example.test/start", true, false)]
    [InlineData("https://example.test/start", false, false)]
    [InlineData("http://proxy.example.invalid:8080", false, true)]
    public void EgressesThroughProxy_ClassifiesProxyRouting(string? viaUri, bool bypassed, bool expected)
    {
        IWebProxy? proxy = viaUri is null ? null : new StubProxy(bypassed, new Uri(viaUri));
        Assert.Equal(expected, RemoteHttpRequestService.EgressesThroughProxy(proxy, StartUri));
    }

    // ---- JSON & header / proxy-mode contract ----

    [Theory]
    [InlineData("""{"Name":"hello"}""", "hello")]
    [InlineData("null", null)]
    public async Task GetJsonAsync_WhenBodyIsValidOrJsonNull_ReturnsExpectedPayload(string body, string? expectedName)
    {
        var payload = await GetJsonAsync(CreateTransport(new ScriptedHandler(ScriptedHandler.Ok(body))));
        Assert.Equal(expectedName, payload?.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>not json</html>")]
    public async Task GetJsonAsync_WhenBodyIsEmptyOrMalformed_ThrowsJsonException(string body)
    {
        var transport = CreateTransport(new ScriptedHandler(ScriptedHandler.Ok(body)));
        await Assert.ThrowsAsync<JsonException>(() => GetJsonAsync(transport));
    }

    [Theory]
    [InlineData(ProxyModes.Direct, ProxyModes.Direct)]
    [InlineData(null, ProxyModes.Auto)]
    public async Task GetStreamAsync_UsesProxyModeOverrideWhenProvided(string? overrideMode, string expectedMode)
    {
        var leaseSource = new StubLeaseSource(ScriptedHandler.AlwaysOk());
        var transport = new RemoteHttpTransport(
            leaseSource.CreateLeaseFactory(),
            RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Auto);
        var options = overrideMode is null ? null : new RemoteRequestOptions { ProxyMode = overrideMode };

        using var body = (await transport.GetStreamAsync(StartUri, options)).Content;
        Assert.Equal([expectedMode], leaseSource.RequestedProxyModes);
    }

    [Fact]
    public async Task GetJsonAsync_WhenSystemProxyConfigured_DialsTheProxyAndReadsItsAnswer()
    {
        using var proxy = new LoopbackHttpProxy("""{"Name":"through-proxy"}""");
        var proxySettings = new ProxySettingsService(() => new SystemProxySettings($"http://127.0.0.1:{proxy.Port}", []));
        using var clientFactory = new HttpClientFactory(proxySettings);
        var transport = new RemoteHttpTransport(clientFactory, new RemoteHttpUrlValidator(), () => ProxyModes.System);

        var payload = await transport
            .GetJsonAsync(
                new Uri("http://api.bluearchive.cafe/status/list"),
                SampleJsonContext.Default.SamplePayload,
                new RemoteRequestOptions { Timeout = TimeSpan.FromSeconds(5) })
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("through-proxy", payload?.Name);
        Assert.StartsWith("GET http://api.bluearchive.cafe/status/list HTTP/1.1", Assert.Single(proxy.RequestLines));
    }

    [Fact]
    public async Task GetJsonAsync_WhenConfigureRequestIsSet_AppliesHeadersOnEveryAttempt()
    {
        var attempt = 0;
        var handler = new ScriptedHandler(
            ScriptedHandler.Fail(new HttpRequestException("connection lost")),
            ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var options = RetryOptions(
            RemoteRetryScope.Network,
            configureRequest: req => req.Headers.TryAddWithoutValidation(
                "X-Test-Header",
                Interlocked.Increment(ref attempt).ToString(CultureInfo.InvariantCulture)));

        var payload = await GetJsonAsync(CreateTransport(handler), options: options);
        Assert.Equal("hello", payload?.Name);
        Assert.Equal(["1", "2"], handler.TestHeaderValues);
    }

    [Theory]
    [InlineData("https://other.example/final", false, "https://other.example/final", null)]
    [InlineData("/final", true, "https://example.test/final", "AW test-signature")]
    public async Task GetStreamAsync_WhenRedirecting_StripsAuthorizationOnlyAcrossHosts(
        string location, bool isRelative, string expectedSecondUri, string? expectedSecondAuth)
    {
        var handler = ScriptedHandler.RedirectTo(
            new Uri(location, isRelative ? UriKind.Relative : UriKind.Absolute),
            thenOk: true);
        var options = new RemoteRequestOptions
        {
            ConfigureRequest = req => req.Headers.TryAddWithoutValidation("Authorization", "AW test-signature")
        };

        using var body = (await CreateTransport(handler).GetStreamAsync(StartUri, options)).Content;
        Assert.Equal(["https://example.test/start", expectedSecondUri], handler.RequestUris);
        Assert.Equal(["AW test-signature", expectedSecondAuth], handler.AuthorizationHeaderValues);
    }

    // ---- Retry policy ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetJsonAsync_WhenRetryOptionsAreInconsistent_ThrowsArgumentException(bool scopeNoneWithBackoff)
    {
        var options = scopeNoneWithBackoff
            ? RetryOptions(RemoteRetryScope.None)
            : new RemoteRequestOptions { MaxAttempts = 2 };

        await Assert.ThrowsAsync<ArgumentException>(
            () => GetJsonAsync(CreateTransport(ScriptedHandler.AlwaysOk()), options: options));
    }

    [Fact]
    public async Task GetJsonAsync_WhenMaxAttemptsIsZero_Throws()
    {
        var transport = CreateTransport(ScriptedHandler.AlwaysOk());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => GetJsonAsync(transport, options: new RemoteRequestOptions { MaxAttempts = 0 }));
    }

    [Fact]
    public async Task GetJsonAsync_WhenNetworkErrorThenSuccess_RetriesAndReleasesPerAttempt()
    {
        var delays = new List<TimeSpan>();
        var leaseSource = new StubLeaseSource(new ScriptedHandler(
            ScriptedHandler.Fail(new HttpRequestException("connection lost")),
            ScriptedHandler.Ok("""{"Name":"hello"}""")));
        var transport = new RemoteHttpTransport(
            leaseSource.CreateLeaseFactory(),
            RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Direct,
            delayAsync: RecordDelays(delays));
        var options = RetryOptions(RemoteRetryScope.Network, backoff: i => TimeSpan.FromMilliseconds(50 * (i + 1)));

        var payload = await GetJsonAsync(transport, options: options);
        Assert.Equal("hello", payload?.Name);
        Assert.Equal([TimeSpan.FromMilliseconds(50)], delays);
        Assert.Equal(2, leaseSource.LeaseCount);
    }

    [Theory]
    [InlineData(RemoteRetryScope.Network, HttpStatusCode.InternalServerError, 2)]
    [InlineData(RemoteRetryScope.Network, HttpStatusCode.BadRequest, 3)]
    [InlineData(RemoteRetryScope.Network, HttpStatusCode.NotFound, 3)]
    [InlineData(RemoteRetryScope.Transient, HttpStatusCode.BadRequest, 3)]
    [InlineData(RemoteRetryScope.Transient, HttpStatusCode.NotFound, 3)]
    public async Task GetJsonAsync_WhenStatusIsNonRetryableForScope_DoesNotRetry(
        RemoteRetryScope scope, HttpStatusCode statusCode, int maxAttempts)
    {
        var handler = new ScriptedHandler(ScriptedHandler.Status(statusCode));
        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => GetJsonAsync(CreateTransport(handler), options: RetryOptions(scope, maxAttempts)));

        Assert.Equal(statusCode, exception.StatusCode);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetJsonAsync_WhenScopeIsTransientAndServerRecovers_RetriesUntilSuccess()
    {
        var delays = new List<TimeSpan>();
        var handler = new ScriptedHandler(
            ScriptedHandler.Status(HttpStatusCode.InternalServerError),
            ScriptedHandler.Status(HttpStatusCode.ServiceUnavailable),
            ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var transport = CreateTransport(handler, delayAsync: RecordDelays(delays));

        var payload = await GetJsonAsync(transport, options: RetryOptions(RemoteRetryScope.Transient, maxAttempts: 3));
        Assert.Equal("hello", payload?.Name);
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal(2, delays.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task GetJsonAsync_WhenScopeIsTransientAndStatusIsTransient_RetriesUntilSuccess(HttpStatusCode statusCode)
    {
        var handler = new ScriptedHandler(ScriptedHandler.Status(statusCode), ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var payload = await GetJsonAsync(CreateTransport(handler), options: RetryOptions(RemoteRetryScope.Transient));
        Assert.Equal("hello", payload?.Name);
        Assert.Equal(2, handler.RequestCount);
    }

    [Theory]
    [InlineData(RemoteRetryScope.Network, false)]
    [InlineData(RemoteRetryScope.Transient, true)]
    public async Task GetJsonAsync_WhenBodyIsMalformed_RetriesOnlyUnderTransientScope(RemoteRetryScope scope, bool expectRecovery)
    {
        var handler = new ScriptedHandler(
            ScriptedHandler.Ok("<html>cdn error page</html>"),
            ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var transport = CreateTransport(handler);

        if (expectRecovery)
        {
            var payload = await GetJsonAsync(transport, options: RetryOptions(scope));
            Assert.Equal("hello", payload?.Name);
            Assert.Equal(2, handler.RequestCount);
        }
        else
        {
            await Assert.ThrowsAsync<JsonException>(() => GetJsonAsync(transport, options: RetryOptions(scope)));
            Assert.Equal(1, handler.RequestCount);
        }
    }

    [Fact]
    public async Task GetJsonAsync_WhenHttpClientTimesOut_RetriesUnderNetworkScope()
    {
        var handler = new ScriptedHandler(ScriptedHandler.Cancel(), ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var payload = await GetJsonAsync(CreateTransport(handler), options: RetryOptions(RemoteRetryScope.Network));
        Assert.Equal("hello", payload?.Name);
        Assert.Equal(2, handler.RequestCount);
    }

    [Theory]
    [InlineData(RemoteRetryScope.Network)]
    [InlineData(RemoteRetryScope.Transient)]
    public async Task GetJsonAsync_WhenDnsFails_RetriesResolutionBeforeSending(RemoteRetryScope scope)
    {
        var resolveCount = 0;
        var validator = new RemoteHttpUrlValidator((_, _) =>
            ++resolveCount == 1
                ? Task.FromException<IPAddress[]>(new SocketException((int)SocketError.NoData))
                : Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));
        var handler = new ScriptedHandler(ScriptedHandler.Ok("""{"Name":"hello"}"""));
        var options = RetryOptions(scope, backoff: _ => TimeSpan.Zero);

        var payload = await GetJsonAsync(CreateTransport(handler, validator: validator), options: options);
        Assert.Equal("hello", payload?.Name);
        Assert.Equal(2, resolveCount);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task GetJsonAsync_WhenCallerIsAlreadyCancelled_DoesNotRetry()
    {
        var handler = new ScriptedHandler(ScriptedHandler.Ok("""{"Name":"hello"}"""));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => GetJsonAsync(CreateTransport(handler), cancellationToken: cts.Token));
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData(RemoteRetryScope.Network, false)]
    [InlineData(RemoteRetryScope.Transient, true)]
    public async Task GetStreamAsync_WhenRetryableFailurePrecedesSuccess_RetriesUntilHeaders(RemoteRetryScope scope, bool serverError)
    {
        var first = serverError
            ? ScriptedHandler.Status(HttpStatusCode.InternalServerError)
            : ScriptedHandler.Fail(new HttpRequestException("connection lost"));
        var handler = new ScriptedHandler(first, ScriptedHandler.Ok(""));

        using var body = (await CreateTransport(handler).GetStreamAsync(StartUri, RetryOptions(scope))).Content;
        Assert.Equal(2, handler.RequestCount);
    }

    [Theory]
    [InlineData(true, RemoteRetryScope.Network, 6)]
    [InlineData(false, RemoteRetryScope.Transient, 1)]
    public async Task WhenDeterministicRedirectFailureOccursWithRetries_DoesNotRetry(
        bool endlessRedirect, RemoteRetryScope scope, int expectedRequests)
    {
        var handler = endlessRedirect
            ? ScriptedHandler.EndlessRedirect()
            : ScriptedHandler.RedirectTo(new Uri("http://example.test/final"));
        var backoffs = new List<TimeSpan>();
        var transport = CreateTransport(handler, delayAsync: RecordDelays(backoffs));
        var options = RetryOptions(scope, maxAttempts: 3);

        await Assert.ThrowsAsync<HttpRequestException>(() => endlessRedirect
            ? (Task)transport.GetStreamAsync(StartUri, options)
            : GetJsonAsync(transport, StartUri, options));

        Assert.Equal(expectedRequests, handler.RequestCount);
        Assert.Empty(backoffs);
    }

    [Theory]
    [InlineData(true, "4096")]
    [InlineData(false, "unknown")]
    public async Task DeserializeJsonAsync_WhenBodyExceedsLimit_ReportsLimitWithoutQuery(
        bool declaresLength, string expectedDeclaration)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new SyntheticReadStream(4096, (byte)'A', declaresLength))
        };
        if (declaresLength)
        {
            response.Content.Headers.ContentLength = 4096;
        }

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            RemoteHttpTransport.DeserializeJsonAsync(
                response,
                new Uri("https://example.test/config/get?uid=UID-SECRET-VALUE"),
                SampleJsonContext.Default.SamplePayload,
                maxBytes: 1024,
                CancellationToken.None));

        Assert.Contains("exceeds the 1024-byte limit", error.Message, StringComparison.Ordinal);
        Assert.Contains($"declared: {expectedDeclaration}, buffered: 4096", error.Message, StringComparison.Ordinal);
        Assert.Contains("https://example.test/config/get", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("UID-SECRET-VALUE", error.Message, StringComparison.Ordinal);
        Assert.True(RemoteHttpRequestService.IsDeterministicFailure(error));
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyIsNotJson_ReportsTheUrlWithoutItsQuery()
    {
        var transport = CreateTransport(new ScriptedHandler(ScriptedHandler.Ok("<html>captive portal</html>")));
        var uri = new Uri("https://example.test/config/get?uid=UID-SECRET-VALUE");

        var error = await Assert.ThrowsAsync<JsonException>(() => GetJsonAsync(transport, uri));

        Assert.Contains("https://example.test/config/get", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("UID-SECRET-VALUE", error.Message, StringComparison.Ordinal);
    }

    // ---- Stream contract ----

    [Fact]
    public async Task GetStreamAsync_WhenContentLengthIsDeclared_ExposesDeclaredContentLength()
    {
        var remote = await CreateTransport(new ScriptedHandler(ScriptedHandler.Ok("hello"))).GetStreamAsync(ImageUri);
        using var body = remote.Content;
        var buffer = new Memory<byte>(new byte[16]);
        var read = await body.ReadAsync(buffer);

        Assert.Equal(5, remote.DeclaredContentLength);
        Assert.Equal("hello", Encoding.UTF8.GetString(buffer.Span[..read]));
    }

    [Fact]
    public async Task GetStreamAsync_WhenReadAsyncByteArrayOverloadIsUsed_ReadsIntoRequestedSlice()
    {
        var remote = await CreateTransport(new ScriptedHandler(ScriptedHandler.Ok("hello"))).GetStreamAsync(ImageUri);
        using var body = remote.Content;
        var buffer = new byte[10];
#pragma warning disable CA1835 // Regression test intentionally exercises the byte[] overload.
        var read = await body.ReadAsync(buffer, 2, 5, CancellationToken.None);
#pragma warning restore CA1835

        Assert.Equal(5, read);
        Assert.Equal("hello", Encoding.UTF8.GetString(buffer, 2, read));
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyReadThrowsHttpProtocolException_WrapsAsHttpRequestException()
    {
        var protocolError = new HttpProtocolException(
            1,
            "net_ping_request_timed_out, PROTOCOL_ERROR, 1 (HttpProtocolError)",
            innerException: null);
        var transport = CreateTransport(
            ScriptedHandler.WithStream(() => ScriptedReadStream.ThrowingAfter("{\"Name\":"u8.ToArray(), deliveredBytes: 4, protocolError)));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => GetJsonAsync(transport, ManifestUri));

        Assert.Same(protocolError, exception.InnerException);
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyReadThrowsHttpProtocolException_RetriesUnderNetworkScope()
    {
        var protocolError = new HttpProtocolException(
            1,
            "net_ping_request_timed_out, PROTOCOL_ERROR, 1 (HttpProtocolError)",
            innerException: null);
        var handler = new ScriptedHandler(
            () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(ScriptedReadStream.ThrowingAfter("{\"Name\":"u8.ToArray(), deliveredBytes: 4, protocolError))
            },
            ScriptedHandler.Ok("""{"Name":"recovered"}"""));
        var delays = new List<TimeSpan>();
        var transport = CreateTransport(handler, delayAsync: RecordDelays(delays));

        var payload = await GetJsonAsync(transport, ManifestUri, RetryOptions(RemoteRetryScope.Network, maxAttempts: 2));

        Assert.Equal("recovered", payload?.Name);
        Assert.Equal(2, handler.RequestCount);
        Assert.Single(delays);
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyReadThrowsInvalidDataException_WrapsAsHttpRequestException()
    {
        var corruption = new InvalidDataException("Corrupt brotli payload.");
        var transport = CreateTransport(
            ScriptedHandler.WithStream(() => ScriptedReadStream.ThrowingAfter("{\"Name\":"u8.ToArray(), deliveredBytes: 2, corruption)));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => GetJsonAsync(transport, ManifestUri));

        Assert.Same(corruption, exception.InnerException);
    }

    [Fact]
    public async Task GetStreamAsync_WhenBodyReadThrowsHttpProtocolException_WrapsAsHttpRequestException()
    {
        var protocolError = new HttpProtocolException(
            1,
            "net_ping_request_timed_out, PROTOCOL_ERROR, 1 (HttpProtocolError)",
            innerException: null);
        var transport = CreateTransport(
            ScriptedHandler.WithStream(() => ScriptedReadStream.ThrowingAfter("hello"u8.ToArray(), deliveredBytes: 0, protocolError)));
        using var body = (await transport.GetStreamAsync(ImageUri)).Content;

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => body.ReadAsync(new Memory<byte>(new byte[16])).AsTask());

        Assert.Same(protocolError, exception.InnerException);
    }

    [Fact]
    public async Task GetStreamAsync_WhenReadTokenChanges_OnlyCurrentTokenCanCancelTheRead()
    {
        var transport = CreateTransport(ScriptedHandler.WithStream(
            () => ScriptedReadStream.StallingAfter("abc"u8.ToArray(), deliveredBytes: 2)));
        await using var body = (await transport.GetStreamAsync(ImageUri)).Content;
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var buffer = new byte[1];

        Assert.Equal(1, await body.ReadAsync(buffer, first.Token));
        first.Cancel();
        Assert.Equal(1, await body.ReadAsync(buffer, second.Token));
        var pending = body.ReadAsync(buffer, second.Token).AsTask();
        second.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenBodyAsync_WhenStreamCreationFails_WrapsErrorAndReleasesResponse(bool json)
    {
        var failure = new IOException("Connection closed before the first read.");
        var content = new FailingContent(failure);
        var transport = CreateTransport(new ScriptedHandler(
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));

        var error = json
            ? await Assert.ThrowsAsync<HttpRequestException>(() => GetJsonAsync(transport))
            : await Assert.ThrowsAsync<HttpRequestException>(() => transport.GetStreamAsync(ImageUri));

        Assert.Same(failure, error.InnerException);
        Assert.True(content.Disposed);
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyStallsBeforeTotalTimeout_ReportsIdleTimeout()
    {
        var transport = CreateTransport(
            ScriptedHandler.WithStream(ScriptedReadStream.Stalled),
            idleReadTimeout: TimeSpan.FromMilliseconds(50));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => GetJsonAsync(transport));

        Assert.Contains("stalled", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStreamAsync_WhenBodyStalls_ThrowsInsteadOfHanging()
    {
        var transport = CreateTransport(
            ScriptedHandler.WithStream(ScriptedReadStream.Stalled),
            idleReadTimeout: TimeSpan.FromMilliseconds(50));
        using var body = (await transport.GetStreamAsync(ImageUri)).Content;

        await Assert.ThrowsAsync<HttpRequestException>(() => body.ReadAsync(new Memory<byte>(new byte[16])).AsTask());
    }

    [Fact]
    public async Task GetJsonAsync_WhenBodyDripsPastTheTotalBudget_ThrowsInsteadOfReadingForever()
    {
        var transport = CreateTransport(
            ScriptedHandler.WithStream(() => new DripStream(TimeSpan.FromMilliseconds(5))),
            totalBodyTimeout: TimeSpan.FromMilliseconds(120));

        var started = Stopwatch.StartNew();
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => GetJsonAsync(transport, ManifestUri));

        Assert.Contains("total read budget", exception.Message, StringComparison.Ordinal);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(30), $"Elapsed {started.Elapsed}.");
    }

    [Fact]
    public async Task GetJsonAsync_WhenLargeResponseCompletes_IsNotCutByTheTotalBudget()
    {
        var json = "{\"Name\":\"" + new string('a', 1024 * 1024) + "\"}";
        var transport = CreateTransport(new ScriptedHandler(ScriptedHandler.Ok(json)), totalBodyTimeout: TimeSpan.FromSeconds(5));
        var payload = await GetJsonAsync(transport, ManifestUri);
        Assert.Equal(1024 * 1024, payload!.Name.Length);
    }

    [Fact]
    public async Task GetStreamAsync_WhenBodyDripsPastThePerCallTotalBudget_ThrowsInsteadOfReadingForever()
    {
        var transport = CreateTransport(ScriptedHandler.WithStream(() => new DripStream(TimeSpan.FromMilliseconds(5))));
        var options = new RemoteRequestOptions { TotalBodyTimeout = TimeSpan.FromMilliseconds(120) };
        using var body = (await transport.GetStreamAsync(ImageUri, options)).Content;

        var exception = await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            var buffer = new byte[8];
            while (await body.ReadAsync(buffer) > 0)
            {
            }
        });
        Assert.Contains("total read budget", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStreamAsync_WhenDisposedAsync_SubsequentReadThrows()
    {
        var body = (await CreateTransport(new ScriptedHandler(ScriptedHandler.Ok("hello"))).GetStreamAsync(ImageUri)).Content;
        await body.DisposeAsync();
        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => body.ReadAsync(new Memory<byte>(new byte[16])).AsTask());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStreamAsync_WhenBodyFailsAfterHandoff_ReleasesLeaseOnDisposalWithoutRetry(bool disposeAsync)
    {
        var failure = new IOException("Connection closed during read.");
        var handler = ScriptedHandler.WithStream(() => ScriptedReadStream.ThrowingAfter([], 0, failure));
        using var client = new HttpClient(handler);
        var transport = new RemoteHttpTransport(
            (_, _, _) => Task.FromResult(new HttpClientLease(client, ownsClient: true)),
            RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Direct);
        var body = (await transport.GetStreamAsync(ImageUri, RetryOptions(RemoteRetryScope.Network))).Content;

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => body.ReadAsync(new byte[1]).AsTask());
        Assert.Same(failure, error.InnerException);
        Assert.Equal(1, handler.RequestCount);
        client.CancelPendingRequests();

        if (disposeAsync)
        {
            await body.DisposeAsync();
        }
        else
        {
            body.Dispose();
        }

        Assert.Throws<ObjectDisposedException>(client.CancelPendingRequests);
    }

    [Fact]
    public async Task GetStreamAsync_WhenUnsupportedStreamMembersAreUsed_Throws()
    {
        using var body = (await CreateTransport(new ScriptedHandler(ScriptedHandler.Ok("hello"))).GetStreamAsync(ImageUri)).Content;

        Assert.False(body.CanSeek);
        Assert.Throws<NotSupportedException>(() => body.Read(new byte[16], 0, 16));
        Assert.Throws<NotSupportedException>(() => body.Length);
        Assert.Throws<NotSupportedException>(() => body.Position);
        Assert.Throws<NotSupportedException>(() => body.Position = 0);
        Assert.Throws<NotSupportedException>(() => body.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => body.SetLength(0));
        Assert.Throws<NotSupportedException>(() => body.Write(new byte[1], 0, 1));
    }

    // ---- Helpers, fakes and stubs ----

    private static Task<SamplePayload?> GetJsonAsync(
        RemoteHttpTransport transport,
        Uri? uri = null,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default) =>
        transport.GetJsonAsync(uri ?? DataUri, SampleJsonContext.Default.SamplePayload, options, cancellationToken);

    private static RemoteHttpUrlValidator ValidatorFor(params string[] ips) =>
        new((_, _) => Task.FromResult(ips.Select(IPAddress.Parse).ToArray()));

    private static RemoteRequestOptions RetryOptions(
        RemoteRetryScope scope,
        int maxAttempts = 2,
        Func<int, TimeSpan>? backoff = null,
        Action<HttpRequestMessage>? configureRequest = null) => new()
        {
            MaxAttempts = maxAttempts,
            Backoff = backoff ?? (_ => TimeSpan.FromMilliseconds(1)),
            RetryScope = scope,
            ConfigureRequest = configureRequest
        };

    private static Func<TimeSpan, CancellationToken, Task> RecordDelays(List<TimeSpan> recorded) =>
        (delay, _) => { recorded.Add(delay); return Task.CompletedTask; };

    private static RemoteHttpTransport CreateTransport(
        HttpMessageHandler handler,
        RemoteHttpUrlValidator? validator = null,
        IWebProxy? connectionProxy = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeSpan? idleReadTimeout = null,
        TimeSpan? totalBodyTimeout = null,
        Action<HttpClient>? configureClient = null) =>
        new(
            new StubLeaseSource(handler, connectionProxy, configureClient).CreateLeaseFactory(),
            validator ?? RemoteHttpUrlValidator.CreateForTesting(),
            ProxyModes.Direct,
            delayAsync,
            idleReadTimeout,
            totalBodyTimeout);

    private sealed record SamplePayload(string Name);

    [JsonSerializable(typeof(SamplePayload))]
    private sealed partial class SampleJsonContext : JsonSerializerContext;

    private sealed class LoopbackHttpProxy : IDisposable
    {
        private const int MaxRequestHeadBytes = 64 * 1024;
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly string body;

        public LoopbackHttpProxy(string body)
        {
            this.body = body;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = ServeOnceAsync();
        }

        public int Port { get; }
        public List<string> RequestLines { get; } = [];

        private async Task ServeOnceAsync()
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var head = await ReadRequestHeadAsync(stream);
            RequestLines.Add(head.Split("\r\n")[0]);
            var payload = Encoding.UTF8.GetBytes(body);
            var headers = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers);
            await stream.WriteAsync(payload);
            await stream.FlushAsync();
        }

        private static async Task<string> ReadRequestHeadAsync(Stream stream)
        {
            var buffer = new byte[1];
            var head = new StringBuilder();
            while (head.Length <= MaxRequestHeadBytes && await stream.ReadAsync(buffer) > 0)
            {
                head.Append((char)buffer[0]);
                if (head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    break;
                }
            }
            return head.ToString();
        }

        public void Dispose() => listener.Stop();
    }

    private sealed class StubLeaseSource(
        HttpMessageHandler handler,
        IWebProxy? connectionProxy = null,
        Action<HttpClient>? configureClient = null)
    {
        private readonly HttpClient client = CreateClient(handler, configureClient);

        public List<string> RequestedProxyModes { get; } = [];
        public int LeaseCount { get; private set; }

        public Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> CreateLeaseFactory() =>
            (proxyMode, _, _) =>
            {
                RequestedProxyModes.Add(proxyMode);
                LeaseCount++;
                return Task.FromResult(new HttpClientLease(client) { ConnectionProxy = connectionProxy });
            };

        private static HttpClient CreateClient(HttpMessageHandler handler, Action<HttpClient>? configureClient)
        {
            var client = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
            configureClient?.Invoke(client);
            return client;
        }
    }

    private sealed class ScriptedHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public ScriptedHandler(params Func<HttpResponseMessage>[] steps)
            : this(call => steps[Math.Min(call - 1, steps.Length - 1)]()) { }

        public int RequestCount { get; private set; }
        public Version? RequestVersion { get; private set; }
        public HttpVersionPolicy? RequestVersionPolicy { get; private set; }
        public List<string> RequestUris { get; } = [];
        public List<string?> TestHeaderValues { get; } = [];
        public List<string?> AuthorizationHeaderValues { get; } = [];

        public static ScriptedHandler AlwaysOk() => new(Status(HttpStatusCode.OK));

        public static ScriptedHandler RedirectTo(Uri location, HttpStatusCode status = HttpStatusCode.Redirect, bool thenOk = false) =>
            new(call => thenOk && call > 1
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(status) { Headers = { Location = location } });

        public static ScriptedHandler EndlessRedirect() =>
            new(call => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri($"/redirect-{call}", UriKind.Relative) } });

        public static ScriptedHandler WithStream(Func<Stream> createStream) =>
            new(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(createStream()) });

        public static Func<HttpResponseMessage> Ok(string json) =>
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        public static Func<HttpResponseMessage> Status(HttpStatusCode statusCode) => () => new HttpResponseMessage(statusCode);
        public static Func<HttpResponseMessage> Fail(HttpRequestException reason) => () => throw reason;
        public static Func<HttpResponseMessage> Cancel() => () => throw new TaskCanceledException();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            RequestVersion = request.Version;
            RequestVersionPolicy = request.VersionPolicy;
            RequestUris.Add(request.RequestUri?.AbsoluteUri ?? "");
            TestHeaderValues.Add(ReadHeader(request, "X-Test-Header"));
            AuthorizationHeaderValues.Add(ReadHeader(request, "Authorization"));
            return Task.FromResult(respond(RequestCount));
        }

        private static string? ReadHeader(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
    }

    private sealed class FailingContent(IOException failure) : HttpContent
    {
        public bool Disposed { get; private set; }

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromException<Stream>(failure);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed |= disposing;
            base.Dispose(disposing);
        }
    }

    private sealed class DripStream(TimeSpan interval) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(interval, cancellationToken);
            if (buffer.IsEmpty)
            {
                return 0;
            }
            buffer.Span[0] = (byte)'a';
            return 1;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Async only.");
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed record StubProxy(bool IsBypassed, Uri? Via) : IWebProxy
    {
        public static StubProxy Routing { get; } = new(false, new Uri("http://proxy.example.invalid:8080"));
        public static StubProxy Bypassing { get; } = new(true, null);

        public ICredentials? Credentials { get; set; }
        Uri? IWebProxy.GetProxy(Uri destination) => Via ?? destination;
        bool IWebProxy.IsBypassed(Uri host) => IsBypassed;
    }
}
