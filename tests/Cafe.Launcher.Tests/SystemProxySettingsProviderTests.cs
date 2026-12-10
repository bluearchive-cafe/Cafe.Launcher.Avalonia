using System.Collections.Generic;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class SystemProxySettingsProviderTests
{
    [Theory]
    [InlineData("'manual'", "manual")]
    [InlineData("@s ''", "")]
    [InlineData("''", "")]
    [InlineData("'http://127.0.0.1'", "http://127.0.0.1")]
    [InlineData("  'none'  ", "none")]
    [InlineData("none", "none")]
    public void ParseGSettingsString_WithProbeOutput_UnquotesValue(string output, string expected)
    {
        Assert.Equal(expected, SystemProxySettingsProvider.ParseGSettingsString(output));
    }

    [Theory]
    [InlineData("uint32 8080", 8080)]
    [InlineData("8080", 8080)]
    [InlineData("@u 1080", 1080)]
    [InlineData("uint32 0", 0)]
    public void TryParseGSettingsPort_WithProbeOutput_ParsesPort(string output, int expected)
    {
        Assert.True(SystemProxySettingsProvider.TryParseGSettingsPort(output, out var port));
        Assert.Equal(expected, port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("uint32")]
    [InlineData("not-a-number")]
    public void TryParseGSettingsPort_WithUnparsableOutput_ReturnsFalse(string output)
    {
        Assert.False(SystemProxySettingsProvider.TryParseGSettingsPort(output, out var port));
        Assert.Equal(0, port);
    }

    [Theory]
    [InlineData("@as []")]
    [InlineData("[]")]
    [InlineData("")]
    [InlineData("garbage")]
    public void ParseGSettingsStringArray_WithoutEntries_ReturnsEmpty(string output)
    {
        Assert.Empty(SystemProxySettingsProvider.ParseGSettingsStringArray(output));
    }

    [Fact]
    public void ParseGSettingsStringArray_WithQuotedEntries_SplitsAndUnquotes()
    {
        IReadOnlyList<string> expected = ["localhost", "127.0.0.0/8", "::1", ".example.com"];

        Assert.Equal(
            expected,
            SystemProxySettingsProvider.ParseGSettingsStringArray(
                "['localhost', '127.0.0.0/8', '::1', '.example.com']"));
    }

    [Fact]
    public void ParseGSettingsStringArray_WithBlankEntries_DropsThem()
    {
        IReadOnlyList<string> expected = ["localhost"];

        Assert.Equal(
            expected,
            SystemProxySettingsProvider.ParseGSettingsStringArray("['localhost', , '']"));
    }

    [Theory]
    [InlineData("'", "'")]
    [InlineData("'unclosed", "'unclosed")]
    [InlineData("@s 'proxy.local'", "proxy.local")]
    public void ParseGSettingsString_WithEdgeQuotesAndPrefix_HandlesGracefully(string output, string expected)
    {
        Assert.Equal(expected, SystemProxySettingsProvider.ParseGSettingsString(output));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("int32 -80")]
    public void TryParseGSettingsPort_WithNegativePort_ReturnsFalse(string output)
    {
        Assert.False(SystemProxySettingsProvider.TryParseGSettingsPort(output, out _));
    }

    [Fact]
    public void ParseGSettingsStringArray_WithUnquotedAndMalformedBrackets_HandlesGracefully()
    {
        Assert.Equal(
            ["localhost", "::1"],
            SystemProxySettingsProvider.ParseGSettingsStringArray("[localhost, ::1]"));
        Assert.Empty(SystemProxySettingsProvider.ParseGSettingsStringArray("[unclosed"));
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData(0, "127.0.0.1:7890", null, null)]
    [InlineData(1, "", "", null)]
    [InlineData(1, "   ", "   ", "*.local")]
    public void BuildWindowsSettings_WhenNeitherManualNorPacConfigured_ReturnsNull(
        int? proxyEnable,
        string? proxyServer,
        string? autoConfigUrl,
        string? proxyOverride)
    {
        Assert.Null(SystemProxySettingsProvider.BuildWindowsSettings(
            proxyEnable, proxyServer, autoConfigUrl, proxyOverride));
    }

    [Fact]
    public void BuildWindowsSettings_WithManualProxyAndOverrides_SplitsOverridesAndAppendsLoopback()
    {
        var result = SystemProxySettingsProvider.BuildWindowsSettings(
            proxyEnable: 1,
            proxyServer: "127.0.0.1:7890",
            autoConfigUrl: null,
            proxyOverride: "*.local;;10.0.0.0/8;<local>");

        Assert.NotNull(result);
        Assert.Equal("127.0.0.1:7890", result.ProxyUrl);
        Assert.Null(result.AutoConfigUrl);
        Assert.Equal(
            ["*.local", "10.0.0.0/8", "<local>", "localhost", "127.0.0.1", "::1"],
            result.NoProxy);
    }

    [Fact]
    public void BuildWindowsSettings_WithPacOnly_ReturnsEmptyProxyUrlWithAutoConfigUrlAndDefaultLoopback()
    {
        var result = SystemProxySettingsProvider.BuildWindowsSettings(
            proxyEnable: 0,
            proxyServer: "127.0.0.1:7890",
            autoConfigUrl: "http://wpad.example.invalid/proxy.pac",
            proxyOverride: "   ");

        Assert.NotNull(result);
        Assert.Equal(string.Empty, result.ProxyUrl);
        Assert.Equal("http://wpad.example.invalid/proxy.pac", result.AutoConfigUrl);
        Assert.Equal(["localhost", "127.0.0.1", "::1"], result.NoProxy);
    }

    [Fact]
    public void BuildWindowsSettings_WithBothManualAndPac_PreservesBoth()
    {
        var result = SystemProxySettingsProvider.BuildWindowsSettings(
            proxyEnable: 1,
            proxyServer: "socks=127.0.0.1:1080",
            autoConfigUrl: "http://wpad.example.invalid/proxy.pac",
            proxyOverride: null);

        Assert.NotNull(result);
        Assert.Equal("socks=127.0.0.1:1080", result.ProxyUrl);
        Assert.Equal("http://wpad.example.invalid/proxy.pac", result.AutoConfigUrl);
        Assert.Equal(["localhost", "127.0.0.1", "::1"], result.NoProxy);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("'none'")]
    [InlineData("'unknown'")]
    public void RunGnomeProbe_WhenModeIsNotAutoOrManual_ReturnsNull(string? modeOutput)
    {
        var result = SystemProxySettingsProvider.RunGnomeProbe((schema, key) =>
            schema == "org.gnome.system.proxy" && key == "mode" ? modeOutput : null);

        Assert.Null(result);
    }

    [Fact]
    public void RunGnomeProbe_WhenModeIsAutoWithUrl_ReturnsPacOnlySnapshot()
    {
        var values = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'auto'",
            [("org.gnome.system.proxy", "autoconfig-url")] = "'http://pac.example.invalid/proxy.pac'"
        };

        var result = SystemProxySettingsProvider.RunGnomeProbe((s, k) => values.GetValueOrDefault((s, k)));

        Assert.NotNull(result);
        Assert.Equal(string.Empty, result.ProxyUrl);
        Assert.Empty(result.NoProxy);
        Assert.Equal("http://pac.example.invalid/proxy.pac", result.AutoConfigUrl);
    }

    [Fact]
    public void RunGnomeProbe_WhenModeIsAutoWithoutUrl_ReturnsNull()
    {
        var values = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'auto'",
            [("org.gnome.system.proxy", "autoconfig-url")] = "@s ''"
        };

        var result = SystemProxySettingsProvider.RunGnomeProbe((s, k) => values.GetValueOrDefault((s, k)));

        Assert.Null(result);
    }

    [Fact]
    public void RunGnomeProbe_WhenModeIsManual_PrefersHttpsThenHttpThenSocks()
    {
        var httpsValues = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'manual'",
            [("org.gnome.system.proxy.https", "host")] = "'https-proxy.invalid'",
            [("org.gnome.system.proxy.https", "port")] = "8443",
            [("org.gnome.system.proxy.http", "host")] = "'http-proxy.invalid'",
            [("org.gnome.system.proxy.http", "port")] = "8080",
            [("org.gnome.system.proxy", "ignore-hosts")] = "['localhost', '127.0.0.0/8']"
        };

        var httpsResult = SystemProxySettingsProvider.RunGnomeProbe((s, k) => httpsValues.GetValueOrDefault((s, k)));

        Assert.NotNull(httpsResult);
        Assert.Equal("http://https-proxy.invalid:8443", httpsResult.ProxyUrl);
        Assert.Equal(["localhost", "127.0.0.0/8"], httpsResult.NoProxy);
        Assert.Null(httpsResult.AutoConfigUrl);

        var httpValues = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'manual'",
            [("org.gnome.system.proxy.https", "host")] = "''",
            [("org.gnome.system.proxy.http", "host")] = "'http-proxy.invalid'",
            [("org.gnome.system.proxy.http", "port")] = "0",
            [("org.gnome.system.proxy", "ignore-hosts")] = "@as []"
        };

        var httpResult = SystemProxySettingsProvider.RunGnomeProbe((s, k) => httpValues.GetValueOrDefault((s, k)));

        Assert.NotNull(httpResult);
        Assert.Equal("http://http-proxy.invalid", httpResult.ProxyUrl);
        Assert.Empty(httpResult.NoProxy);

        var socksValues = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'manual'",
            [("org.gnome.system.proxy.socks", "host")] = "'socks.invalid'",
            [("org.gnome.system.proxy.socks", "port")] = "uint32 1080",
            [("org.gnome.system.proxy", "ignore-hosts")] = null
        };

        var socksResult = SystemProxySettingsProvider.RunGnomeProbe((s, k) => socksValues.GetValueOrDefault((s, k)));

        Assert.NotNull(socksResult);
        Assert.Equal("socks5://socks.invalid:1080", socksResult.ProxyUrl);
        Assert.Empty(socksResult.NoProxy);
    }

    [Fact]
    public void RunGnomeProbe_WhenModeIsManualWithNoHostsConfigured_ReturnsNull()
    {
        var values = new Dictionary<(string Schema, string Key), string?>
        {
            [("org.gnome.system.proxy", "mode")] = "'manual'",
            [("org.gnome.system.proxy.https", "host")] = "''",
            [("org.gnome.system.proxy.http", "host")] = "''",
            [("org.gnome.system.proxy.socks", "host")] = "''"
        };

        var result = SystemProxySettingsProvider.RunGnomeProbe((s, k) => values.GetValueOrDefault((s, k)));

        Assert.Null(result);
    }
}
