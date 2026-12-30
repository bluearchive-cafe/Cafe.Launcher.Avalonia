using System.Net.Sockets;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class RemoteHttpUrlValidatorTests
{
    public static TheoryData<string> InvalidShapeUrls => new()
    {
        "file", "/relative/path", "ftp://example.test/file", "file:///C:/temp/file.bin",
        "https://user:pass@example.test/file", "http://example.test:81/file", "https://example.test:444/file"
    };

    [Theory]
    [MemberData(nameof(InvalidShapeUrls))]
    public async Task ValidateAsync_WhenUrlShapeIsInvalid_ThrowsWithoutBlockedAddressMarker(string url)
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RemoteHttpUrlValidator.CreateForTesting().ValidateAsync(url));
        Assert.False(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
    }

    public static TheoryData<string> LocalOrPrivateUrls => new()
    {
        "http://localhost/file", "http://localhost./file", "https://service.localhost/file", "https://service.localhost./file",
        "http://127.0.0.1/file", "http://10.0.0.1/file", "http://169.254.1.1/file", "http://172.16.0.1/file",
        "http://192.0.0.1/file", "http://192.168.1.1/file", "http://224.0.0.1/file",
        "http://[::1]/file", "http://[::]/file", "http://[fe80::1]/file", "http://[fc00::1]/file",
        "http://[2001:db8::1]/file", "http://[2002:7f00:1::]/file",
        "http://[2001:0:4136:e378:8000:63bf:3fff:fdd2]/file", "http://[64:ff9b::808:808]/file", "http://[::ffff:127.0.0.1]/file"
    };

    [Theory]
    [MemberData(nameof(LocalOrPrivateUrls))]
    public async Task ValidateAsync_WhenTargetIsLocalOrPrivate_ThrowsBlockedAddress(string url)
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RemoteHttpUrlValidator.CreateForTesting().ValidateAsync(url));
        Assert.True(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
    }

    public static TheoryData<string, bool> Ipv6PublicCases => new()
    {
        { "2606:4700:4700::1111", true }, { "2001:db8::1", false }, { "2002:7f00:1::1", false },
        { "2001:0:4136:e378:8000:63bf:3fff:fdd2", false }, { "64:ff9b::808:808", false },
        { "fe80::1", false }, { "fd00::1", false }, { "::1", false }, { "::", false }
    };

    [Theory]
    [MemberData(nameof(Ipv6PublicCases))]
    public void IsPublicAddress_ClassifiesIpv6LiteralsByTheGlobalUnicastRule(string addressText, bool expected) =>
        Assert.Equal(expected, RemoteHttpUrlValidator.IsPublicAddress(IPAddress.Parse(addressText)));

    public static TheoryData<string, string[]> BlockedDnsAnswers => new()
    {
        { "https://example.test/image.png", ["93.184.216.34", "192.168.1.1"] },
        { "https://example.test/image.png", ["93.184.216.34", "0.0.0.0"] },
        { "https://example.test/image.png", [] },
        { "https://github.com/file", ["127.0.0.1"] },
        { "https://example.test/file", ["fc00::1", "192.168.1.1"] }
    };

    [Theory]
    [MemberData(nameof(BlockedDnsAnswers))]
    public async Task ValidateAsync_WhenDnsResolvesToBlockedOrEmptyAddresses_ThrowsBlockedAddress(string url, string[] ips)
    {
        var validator = ValidatorFor(ips);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync(url));
        Assert.True(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
        Assert.False(validator.IsFakeIpResolution(new Uri(url).Host));
    }

    [Fact]
    public async Task ValidateAsync_WhenBlockedNetworkAddressesSettingChanges_FollowsLatestValue()
    {
        var allow = false;
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            allowBlockedNetworkAddresses: () => allow);

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync("https://github.com/file"));

        allow = true;
        Assert.Equal("github.com", (await validator.ValidateAsync("https://github.com/file")).Host);
    }

    [Theory]
    [InlineData("ftp://example.test/file"), InlineData("https://user:pass@example.test/file")]
    [InlineData("http://example.test:8080/file"), InlineData("https://service.localhost/file")]
    [InlineData("http://127.0.0.1/file"), InlineData("http://10.0.0.1/file")]
    public async Task ValidateAsync_WhenBlockedNetworkAddressesAreAllowed_KeepsShapeAndLiteralChecks(string url)
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."),
            allowBlockedNetworkAddresses: static () => true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("93.184.216.34"), InlineData("100.64.0.1"), InlineData("198.18.0.1")]
    public async Task ValidateAsync_WhenLiteralAddressIsAllowed_ReturnsUriWithoutDnsOrFakeIpMarker(string ip)
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."));

        var uri = await validator.ValidateAsync($"https://{ip}/file");
        Assert.Equal(ip, uri.Host);
        Assert.False(validator.IsFakeIpResolution(ip));
    }

    public static TheoryData<string[], bool> FakeIpDnsCases => new()
    {
        { ["198.18.0.7"], true },
        { ["fdfe:dcba:9876::1"], true },
        { ["fc00::1", "93.184.216.34"], false }
    };

    [Theory]
    [MemberData(nameof(FakeIpDnsCases))]
    public async Task ValidateAsync_WhenDnsAnswerIncludesFakeIpRange_AcceptsAndTracksPureFakeIp(string[] ips, bool expectedFakeIp)
    {
        var validator = ValidatorFor(ips);
        var uri = await validator.ValidateAsync("https://example.test/file");
        Assert.Equal("example.test", uri.Host);
        Assert.Equal(expectedFakeIp, validator.IsFakeIpResolution("example.test"));
    }

    [Fact]
    public async Task IsFakeIpResolution_WhenCacheLifetimeExpires_ReturnsFalse()
    {
        var now = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult(new[] { IPAddress.Parse("198.18.0.7") }),
            cacheLifetime: RemoteHttpUrlValidator.DefaultCacheLifetime,
            utcNow: () => now);

        await validator.ValidateAsync("https://example.test/file");
        Assert.True(validator.IsFakeIpResolution("example.test"));

        now += RemoteHttpUrlValidator.DefaultCacheLifetime;
        Assert.False(validator.IsFakeIpResolution("example.test"));
    }

    public static TheoryData<string, bool> FakeIpRangeCases => new()
    {
        { "198.18.0.1", true }, { "198.19.255.255", true }, { "::ffff:198.18.0.1", true }, { "fc00::1", true }, { "fdfe:dcba:9876::1", true },
        { "93.184.216.34", false }, { "100.64.0.1", false }, { "192.168.1.1", false }, { "2001:db8::1", false }, { "fe80::1", false }
    };

    [Theory]
    [MemberData(nameof(FakeIpRangeCases))]
    public void IsFakeIpRange_MatchesOnlyTheFakeIpAnswerBands(string addressText, bool expected) =>
        Assert.Equal(expected, RemoteHttpUrlValidator.IsFakeIpRange(IPAddress.Parse(addressText)));

    [Fact]
    public async Task ValidateAsync_CachesSuccessfulResolutionUntilLifetimeExpires()
    {
        var resolvedHosts = new List<string>();
        var now = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
        var validator = new RemoteHttpUrlValidator(
            (host, _) => { resolvedHosts.Add(host); return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }); },
            cacheLifetime: RemoteHttpUrlValidator.DefaultCacheLifetime,
            utcNow: () => now);

        for (var i = 0; i < 3; i++)
        {
            await validator.ValidateAsync("https://example.test/file");
        }
        now += RemoteHttpUrlValidator.DefaultCacheLifetime - TimeSpan.FromSeconds(1);
        await validator.ValidateAsync("https://example.test/file");
        Assert.Equal(["example.test"], resolvedHosts);

        now += TimeSpan.FromSeconds(1);
        await validator.ValidateAsync("https://example.test/file");
        Assert.Equal(["example.test", "example.test"], resolvedHosts);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task ValidateAsync_WhenResolutionFailsOrResolvesPrivate_DoesNotCache(bool throwOnFirstCall)
    {
        var calls = 0;
        var validator = new RemoteHttpUrlValidator((_, _) =>
        {
            if (++calls == 1)
            {
                return throwOnFirstCall
                    ? throw new InvalidOperationException("transient resolver failure")
                    : Task.FromResult(new[] { IPAddress.Parse("192.168.1.1") });
            }
            return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync("https://example.test/file"));
        var uri = await validator.ValidateAsync("https://example.test/file");
        Assert.Equal(2, calls);
        Assert.Equal("example.test", uri.Host);
    }

    [Theory]
    [InlineData(SocketError.NoData), InlineData(SocketError.HostNotFound), InlineData(SocketError.TryAgain)]
    public async Task ValidateAsync_WhenDnsFails_ThrowsHttpRequestExceptionAndDoesNotCache(SocketError error)
    {
        var failure = new SocketException((int)error);
        var resolveCount = 0;
        var validator = new RemoteHttpUrlValidator((_, _) =>
            ++resolveCount == 1
                ? Task.FromException<IPAddress[]>(failure)
                : Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => validator.ValidateAsync("https://example.test/file?secret=not-for-diagnostics"));

        Assert.Equal(HttpRequestError.NameResolutionError, exception.HttpRequestError);
        Assert.Same(failure, exception.InnerException);
        Assert.Null(exception.StatusCode);
        Assert.Contains("example.test", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("not-for-diagnostics", exception.Message, StringComparison.Ordinal);

        await validator.ValidateAsync("https://example.test/file");
        Assert.Equal(2, resolveCount);
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsIsCanceled_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var validator = new RemoteHttpUrlValidator((_, token) => Task.FromCanceled<IPAddress[]>(token));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync("https://example.test/file", cts.Token));
        Assert.Equal(cts.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task ValidateAsync_WhenConnectionUsesProxy_BypassesLocalDnsResolution()
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("Local DNS must not be resolved through a proxy."));

        var uri = await validator.ValidateAsync(new Uri("https://api-launcher-jp.yo-star.com/path"), connectionUsesProxy: true);
        Assert.Equal("api-launcher-jp.yo-star.com", uri.Host);
    }

    [Theory]
    [InlineData("http://127.0.0.1/file"), InlineData("http://10.0.0.1/file")]
    [InlineData("http://192.168.1.1/file"), InlineData("http://localhost/file")]
    public async Task ValidateAsync_WhenConnectionUsesProxyAndHostIsLiteralLocalOrPrivate_StillThrows(string url)
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync(new Uri(url), connectionUsesProxy: true));
    }

    private static RemoteHttpUrlValidator ValidatorFor(params string[] ips) =>
        new((_, _) => Task.FromResult(ips.Select(IPAddress.Parse).ToArray()));
}
