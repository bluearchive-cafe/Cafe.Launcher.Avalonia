using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class LauncherApiClientTests
{
    [Fact]
    public async Task GetBaseConfigAsync_WhenBackgroundImageIsPackageRelative_ReturnsAbsoluteUrl()
    {
        const string responseJson =
            """
            {
              "code": 200,
              "data": {
                "launcher_background_img": "/prod/BlueArchive_JP/launcher_background_img/82f20f8436deddb6bcdceddfa3b1955b.jpg",
                "launcher_background_img_crc64": "3978501611865773179"
              }
            }
            """;
        var transport = new StubRemoteHttpTransport(_ => responseJson);
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        var result = await client.GetBaseConfigAsync();

        Assert.Equal(
            "https://launcher-pkg-ba-jp.yo-star.com/prod/BlueArchive_JP/launcher_background_img/82f20f8436deddb6bcdceddfa3b1955b.jpg",
            result.LauncherBackgroundImg);
    }

    [Fact]
    public void RewriteManifestUrl_WhenCafe_RewritesPackageHost()
    {
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan, new StubRemoteHttpTransport(), new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan), new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));
        var response = new ManifestUrlResponse
        {
            Url = "https://launcher-pkg-ba-jp.yo-star.com/zip_online_config_json/test.json"
        };

        var result = client.RewriteManifestUrl(response, PatchUrlGroups.Cafe);

        Assert.Equal("https://launcher-pkg-ba-jp.bluearchive.cafe/zip_online_config_json/test.json", result.Url);
    }

    [Fact]
    public void RewriteCdnConfig_WhenCafe_RewritesPrimaryAndUsesPrimaryForBackup()
    {
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan, new StubRemoteHttpTransport(), new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan), new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));
        var response = new CdnConfigResponse
        {
            PrimaryCdn = "https://launcher-pkg-ba-jp.yo-star.com",
            BackUpCdn = "https://launcher-pkg-ba-jp.yo-star.com/backup"
        };

        var result = client.RewriteCdnConfig(response, PatchUrlGroups.Cafe);

        Assert.Equal("https://launcher-pkg-ba-jp.bluearchive.cafe", result.PrimaryCdn);
        Assert.Equal(result.PrimaryCdn, result.BackUpCdn);
    }

    [Fact]
    public async Task GetBaseConfigAsync_WhenEnvelopeCodeIsNot200_FailsFastWithoutRetry()
    {
        var transport = new StubRemoteHttpTransport(
            _ => """{"code":503,"data":{"launcher_background_img":null},"message":"service under maintenance"}""");
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        var ex = await Assert.ThrowsAsync<LauncherApiEnvelopeException>(
            () => client.GetBaseConfigAsync());

        Assert.Single(transport.RequestedUris);
        Assert.Contains("service under maintenance", ex.Message);
    }

    [Fact]
    public async Task GetBaseConfigAsync_WhenEnvelopeDataIsMissing_ThrowsInvalidOperationExceptionAfterSingleRequest()
    {
        // 行为精炼：重试归传输层后，空 envelope 数据由客户端在首次请求后即以
        // InvalidOperationException 终结，不再进入客户端重试预算。
        var transport = new StubRemoteHttpTransport(_ => """{"code":200,"data":null}""");
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetBaseConfigAsync());

        Assert.Single(transport.RequestedUris);
    }

    [Fact]
    public async Task GetRemoteManifestAsync_WhenBodyIsEmpty_ReturnsEmptyManifestFallback()
    {
        var transport = new StubRemoteHttpTransport(_ => null);
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        var manifest = await client.GetRemoteManifestAsync("https://example.com/manifest.json");

        Assert.Null(manifest.Source);
        Assert.Empty(manifest.File);
    }

    [Theory]
    [InlineData("""{"size":"abc"}""")]
    [InlineData("""{"size":"-1"}""")]
    [InlineData("""{"size":"9223372036854775808"}""")]
    [InlineData("""{"size":""}""")]
    [InlineData("""{"size":null}""")]
    [InlineData("""{"path":"a.bin","hash":"0"}""")]
    [InlineData("null")]
    public async Task GetRemoteManifestAsync_WhenFileSizeIsInvalid_ThrowsInvalidDataException(string fileJson)
    {
        var transport = new StubRemoteHttpTransport(
            _ => $$"""{"source":"s","file":[{{fileJson}}]}""");
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => client.GetRemoteManifestAsync("https://example.com/manifest.json"));
    }

    [Fact]
    public async Task GetRemoteManifestAsync_WhenFileSizeIsZero_AcceptsEmptyFile()
    {
        var transport = new StubRemoteHttpTransport(
            _ => """{"source":"s","file":[{"path":"empty.bin","hash":"0","size":"0"}]}""");
        var client = new LauncherApiClient(LauncherProfiles.BlueArchiveJapan,
            transport,
            new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan),
            new PatchUrlGroupService(LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe));

        var manifest = await client.GetRemoteManifestAsync("https://example.com/manifest.json");

        var file = Assert.Single(manifest.File);
        Assert.Equal(0, file.SizeBytes);
    }
}
