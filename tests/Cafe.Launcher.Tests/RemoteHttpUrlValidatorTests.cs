using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class RemoteHttpUrlValidatorTests
{
    [Theory]
    [InlineData("file")]
    [InlineData("/relative/path")]
    public async Task ValidateAsync_WhenUrlIsNotAbsolute_Throws(string url)
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("ftp://example.test/file")]
    [InlineData("file:///C:/temp/file.bin")]
    public async Task ValidateAsync_WhenSchemeIsNotHttpOrHttps_Throws(string url)
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));
    }

    [Fact]
    public async Task ValidateAsync_WhenUrlContainsUserInfo_Throws()
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://user:pass@example.test/file"));
    }

    [Theory]
    [InlineData("http://example.test:81/file")]
    [InlineData("https://example.test:444/file")]
    public async Task ValidateAsync_WhenPortIsNotDefaultHttpOrHttps_Throws(string url)
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("http://localhost./file")]
    [InlineData("https://service.localhost./file")]
    public async Task ValidateAsync_WhenHostHasTrailingDotLocalhost_ThrowsBlockedAddress(string url)
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));

        Assert.True(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
    }

    [Fact]
    public async Task ValidateAsync_WhenHostEndsWithDotLocalhost_Throws()
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://service.localhost/file"));
    }

    [Theory]
    [InlineData("http://127.0.0.1/file")]
    [InlineData("http://10.0.0.1/file")]
    [InlineData("http://169.254.1.1/file")]
    [InlineData("http://172.16.0.1/file")]
    [InlineData("http://192.0.0.1/file")]
    [InlineData("http://192.168.1.1/file")]
    [InlineData("http://224.0.0.1/file")]
    [InlineData("http://[::1]/file")]
    [InlineData("http://[::]/file")]
    [InlineData("http://[fe80::1]/file")]
    [InlineData("http://[fc00::1]/file")]
    [InlineData("http://[2001:db8::1]/file")]
    [InlineData("http://[2002:7f00:1::]/file")]
    [InlineData("http://[2001:0:4136:e378:8000:63bf:3fff:fdd2]/file")]
    [InlineData("http://[64:ff9b::808:808]/file")]
    [InlineData("http://[::ffff:127.0.0.1]/file")]
    [InlineData("http://localhost/file")]
    public async Task ValidateAsync_WhenTargetIsLocalOrPrivate_Throws(string url)
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));
    }

    [Theory]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2002:7f00:1::1", false)]
    [InlineData("2001:0:4136:e378:8000:63bf:3fff:fdd2", false)]
    [InlineData("64:ff9b::808:808", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    public void IsPublicAddress_ClassifiesIpv6LiteralsByTheGlobalUnicastRule(
        string addressText,
        bool expected)
    {
        // 守卫（AUD-SEC-007）：字面量只接受全局单播 2000::/3，并额外排除 6to4
        // （2002::/16）与 Teredo（2001::/32）——这两类隧道内层可以是任意 IPv4，
        // 包括私网。
        Assert.Equal(expected, RemoteHttpUrlValidator.IsPublicAddress(IPAddress.Parse(addressText)));
    }

    [Theory]
    [InlineData("192.168.1.1")]
    [InlineData("0.0.0.0")]
    public async Task ValidateAsync_WhenDnsContainsPrivateAddress_Throws(string blockedAddress)
    {
        var validator = new RemoteHttpUrlValidator(
            (_, _) => Task.FromResult<IPAddress[]>(
                [IPAddress.Parse("93.184.216.34"), IPAddress.Parse(blockedAddress)]));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.test/image.png"));
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsReturnsNoAddresses_Throws()
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult(Array.Empty<IPAddress>()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.test/image.png"));
    }

    [Fact]
    public async Task ValidateAsync_WhenTargetResolvesToPrivateAddress_MarksTheRejectionAsBlockedAddress()
    {
        // 表现层靠这个标记把「GitHub 被解析到本机/内网」从笼统网络失败里分出来，
        // 提示用户检查 hosts 或关闭加速器；异常类型保持不变，标记只走 Exception.Data。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://github.com/file"));

        Assert.True(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
    }

    [Fact]
    public async Task ValidateAsync_WhenTheUrlShapeIsInvalid_DoesNotMarkTheRejectionAsBlockedAddress()
    {
        // 形状问题（scheme/端口/userinfo）与地址无关，不能触发 hosts 指引。
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("ftp://example.test/file"));

        Assert.False(RemoteHttpRequestService.IsBlockedAddressRejection(exception));
    }

    [Fact]
    public async Task ValidateAsync_WhenBlockedNetworkAddressesAreAllowed_SkipsThePrivateAnswerRejection()
    {
        // 设置-高级的兼容开关（ADR-060）：hosts 型加速器把 GitHub 域名指向回环地址，
        // 用户在加速器开启时显式放行该解析结果。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            allowBlockedNetworkAddresses: static () => true);

        var uri = await validator.ValidateAsync("https://github.com/file");

        Assert.Equal("github.com", uri.Host);
    }

    [Theory]
    [InlineData("ftp://example.test/file")]
    [InlineData("https://user:pass@example.test/file")]
    [InlineData("http://example.test:8080/file")]
    [InlineData("https://service.localhost/file")]
    [InlineData("http://127.0.0.1/file")]
    [InlineData("http://10.0.0.1/file")]
    public async Task ValidateAsync_WhenBlockedNetworkAddressesAreAllowed_KeepsShapeAndLiteralChecks(string url)
    {
        // 兼容开关只放宽 DNS 解析结果：scheme、userinfo、端口、localhost 名字与字面地址
        // 仍按原规则拒绝（ADR-060）。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."),
            allowBlockedNetworkAddresses: static () => true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(url));
    }

    [Fact]
    public async Task ValidateAsync_WhenTheCompatibilitySettingChanges_FollowsTheLatestValue()
    {
        // 开关按使用时机读取（ADR-028）：保存设置后下一次校验即生效，不需要重启。
        var allow = false;
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]),
            allowBlockedNetworkAddresses: () => allow);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://github.com/file"));

        allow = true;

        var uri = await validator.ValidateAsync("https://github.com/file");

        Assert.Equal("github.com", uri.Host);
    }

    [Fact]
    public async Task ValidateAsync_WhenLiteralAddressIsPublic_ReturnsUri()
    {
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        var uri = await validator.ValidateAsync("https://93.184.216.34/file");

        Assert.Equal("93.184.216.34", uri.Host);
    }

    [Fact]
    public async Task ValidateAsync_WhenLiteralAddressIsCarrierGradeNat_ReturnsUri()
    {
        // RFC 6598 100.64.0.0/10 is ISP-side Shared Address Space.
        // CDN edge nodes commonly use addresses in this range.
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        var uri = await validator.ValidateAsync("https://100.64.0.1/file");

        Assert.Equal("100.64.0.1", uri.Host);
    }

    [Fact]
    public async Task ValidateAsync_WhenLiteralAddressIsBenchmarkRange_ReturnsUri()
    {
        // 守卫（AUD-SEC-006，接受风险）：RFC 2544 基准段 198.18/15 被
        // fake-ip 模式代理软件（如 Clash）用作 DNS 应答段，直连路径的域名
        // 解析结果落在这里——拦截会弄坏真实用户的横幅/下载（5a38be9 曾为此
        // 移除拦截）。与 CGNAT 一并刻意放行；重审该让步前不得收紧。
        var validator = RemoteHttpUrlValidator.CreateForTesting();

        var uri = await validator.ValidateAsync("https://198.18.0.1/file");

        Assert.Equal("198.18.0.1", uri.Host);
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsAnswerIsEntirelyFakeIpv4Range_ReturnsUri()
    {
        // fake-ip 模式下 A 应答整体落在 198.18/15：放行（拨号能否成功由 TUN/代理决定），
        // 且解析结果带 Fake-IP 标记，供直连失败时的针对性指引使用。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult(new[] { IPAddress.Parse("198.18.0.7") }));

        var uri = await validator.ValidateAsync("https://example.test/file");

        Assert.Equal("example.test", uri.Host);
        Assert.True(validator.IsFakeIpResolution("example.test"));
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsAnswerIsEntirelyFakeIpv6Range_ReturnsUri()
    {
        // 守卫（AUD-SEC-006 的 IPv6 延伸）：双栈 fake-ip 的 AAAA 应答落在 ULA
        // （fc00::/7；mihomo fake-ip-range6 无默认、官方示例 fdfe:dcba:9876::1/64，
        // sing-box 默认 fc00::/18）——按私网整体拒绝会弄坏 IPv6 fake-ip 用户。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => Task.FromResult(new[] { IPAddress.Parse("fdfe:dcba:9876::1") }));

        var uri = await validator.ValidateAsync("https://example.test/file");

        Assert.Equal("example.test", uri.Host);
        Assert.True(validator.IsFakeIpResolution("example.test"));
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsAnswerMixesFakeIpv6WithPublicAddress_ReturnsUri()
    {
        var validator = new RemoteHttpUrlValidator(static (_, _) => Task.FromResult(
            new[] { IPAddress.Parse("fc00::1"), IPAddress.Parse("93.184.216.34") }));

        var uri = await validator.ValidateAsync("https://example.test/file");

        Assert.Equal("example.test", uri.Host);
        // 混有真实地址的应答不是纯 Fake-IP DNS 签名，不做失败标注。
        Assert.False(validator.IsFakeIpResolution("example.test"));
    }

    [Fact]
    public async Task ValidateAsync_WhenDnsAnswerMixesFakeIpv6WithPrivateAddress_Throws()
    {
        // Fake-IP 段只豁免自身：应答里混入真实私网地址仍按私网拦截。
        var validator = new RemoteHttpUrlValidator(static (_, _) => Task.FromResult(
            new[] { IPAddress.Parse("fc00::1"), IPAddress.Parse("192.168.1.1") }));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.test/file"));

        Assert.False(validator.IsFakeIpResolution("example.test"));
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

    [Fact]
    public async Task IsFakeIpResolution_WhenHostIsLiteralAddress_ReturnsFalse()
    {
        // 字面 IP 主机不经过 DNS 解析， Fake-IP 标记无从谈起。
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."));

        var uri = await validator.ValidateAsync("https://198.18.0.1/file");

        Assert.Equal("198.18.0.1", uri.Host);
        Assert.False(validator.IsFakeIpResolution("198.18.0.1"));
    }

    [Theory]
    [InlineData("198.18.0.1", true)]
    [InlineData("198.19.255.255", true)]
    [InlineData("::ffff:198.18.0.1", true)]
    [InlineData("fc00::1", true)]
    [InlineData("fdfe:dcba:9876::1", true)]
    [InlineData("93.184.216.34", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("2001:db8::1", false)]
    [InlineData("fe80::1", false)]
    public void IsFakeIpRange_MatchesOnlyTheFakeIpAnswerBands(string addressText, bool expected)
    {
        var address = IPAddress.Parse(addressText);

        Assert.Equal(expected, RemoteHttpUrlValidator.IsFakeIpRange(address));
    }

    [Fact]
    public async Task ValidateAsync_WhenSameHostValidatedRepeatedlyWithinCacheLifetime_ResolvesOnce()
    {
        var resolvedHosts = new List<string>();
        var validator = new RemoteHttpUrlValidator((host, _) =>
        {
            resolvedHosts.Add(host);
            return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });

        for (var request = 0; request < 3; request++)
        {
            await validator.ValidateAsync("https://example.test/file");
        }

        Assert.Equal(["example.test"], resolvedHosts);
    }

    [Fact]
    public async Task ValidateAsync_WhenCacheLifetimeExpires_ResolvesHostAgain()
    {
        // 守卫（DNS 缓存）：30s 生命周期内复用解析结果；到达边界后必须重新解析，
        // 保证「DNS 记录翻转为私网地址」最迟在下一个生命周期被发现。
        var resolvedHosts = new List<string>();
        var now = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero);
        var validator = new RemoteHttpUrlValidator(
            (host, _) =>
            {
                resolvedHosts.Add(host);
                return Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
            },
            cacheLifetime: RemoteHttpUrlValidator.DefaultCacheLifetime,
            utcNow: () => now);

        await validator.ValidateAsync("https://example.test/file");
        now += RemoteHttpUrlValidator.DefaultCacheLifetime - TimeSpan.FromSeconds(1);
        await validator.ValidateAsync("https://example.test/file");
        Assert.Single(resolvedHosts);

        now += TimeSpan.FromSeconds(1);
        await validator.ValidateAsync("https://example.test/file");

        Assert.Equal(2, resolvedHosts.Count);
        Assert.All(resolvedHosts, host => Assert.Equal("example.test", host));
    }

    [Fact]
    public async Task ValidateAsync_WhenHostResolvesToPrivateAddress_ResultIsNotCached()
    {
        var responses = new Queue<IPAddress[]>();
        responses.Enqueue([IPAddress.Parse("192.168.1.1")]);
        responses.Enqueue([IPAddress.Parse("93.184.216.34")]);
        var validator = new RemoteHttpUrlValidator(
            (_, _) => Task.FromResult(responses.Dequeue()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.test/file"));
        var uri = await validator.ValidateAsync("https://example.test/file");

        // 队列被清空 = 私网结果未入缓存，第二次校验真实地重新解析了主机。
        Assert.Empty(responses);
        Assert.Equal("example.test", uri.Host);
    }

    [Fact]
    public async Task ValidateAsync_WhenResolutionThrows_ResultIsNotCached()
    {
        var callCount = 0;
        var validator = new RemoteHttpUrlValidator((_, _) =>
        {
            callCount++;
            return callCount == 1
                ? throw new InvalidOperationException("transient resolver failure")
                : Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") });
        });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.test/file"));
        var uri = await validator.ValidateAsync("https://example.test/file");

        Assert.Equal(2, callCount);
        Assert.Equal("example.test", uri.Host);
    }

    [Theory]
    [InlineData(SocketError.NoData)]
    [InlineData(SocketError.HostNotFound)]
    [InlineData(SocketError.TryAgain)]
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
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var validator = new RemoteHttpUrlValidator(
            (_, token) => Task.FromCanceled<IPAddress[]>(token));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync("https://example.test/file", cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task ValidateAsync_WhenConnectionUsesProxy_BypassesLocalDnsResolution()
    {
        // Local DNS for the target host is blocked/poisoned (would resolve to a private
        // address or fail). A proxy connection must not depend on local resolution.
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException(
                "Local DNS must not be resolved when the connection egresses through a proxy."));

        var uri = await validator.ValidateAsync(
            new Uri("https://api-launcher-jp.yo-star.com/path"),
            connectionUsesProxy: true);

        Assert.Equal("api-launcher-jp.yo-star.com", uri.Host);
    }

    [Theory]
    [InlineData("http://127.0.0.1/file")]
    [InlineData("http://10.0.0.1/file")]
    [InlineData("http://192.168.1.1/file")]
    [InlineData("http://localhost/file")]
    public async Task ValidateAsync_WhenConnectionUsesProxyAndHostIsLiteralLocalOrPrivate_StillThrows(string url)
    {
        var validator = new RemoteHttpUrlValidator(
            static (_, _) => throw new InvalidOperationException("DNS must not be resolved."));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync(new Uri(url), connectionUsesProxy: true));
    }
}
