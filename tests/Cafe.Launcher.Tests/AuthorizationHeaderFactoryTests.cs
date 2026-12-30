using System.Security.Cryptography;
using System.Text.Json;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 锁定授权请求头与官方启动器算法一致：签名头为按声明顺序排列的
/// <c>{ game_tag, time, version }</c>，签名计算方式为
/// <c>sign = hex(MD5(headJson + data + salt))</c>。官方启动器会用自身运行版本填充
/// <c>version</c>；本项目将其固定为 <c>LauncherProfiles.BlueArchiveJapan.AuthorizationVersion</c>，
/// 因此修改该版本号属于通信协议变更而非纯展示调整。
/// </summary>
public sealed class AuthorizationHeaderFactoryTests
{
    /// <summary>固定时钟，确保参与签名的 <c>time</c> 字段结果可复现。</summary>
    private const long FixedUnixTimeSeconds = 1757600000;

    private static readonly DateTimeOffset FixedNow =
        DateTimeOffset.FromUnixTimeSeconds(FixedUnixTimeSeconds);

    [Fact]
    public void Create_WhenAnyRequestIsSigned_MatchIndependentlyComputedOfficialSignature()
    {
        // 期望值由本实现之外的工具（openssl/Python hashlib）根据官方输入独立计算，
        // 用于锁定算法行为而非重复实现逻辑。
        var factory = new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan, new FixedTimeProvider());

        var header = factory.Create("", LauncherProfiles.BlueArchiveJapan.AuthorizationVersion);

        Assert.Equal(
            "8a7d2fffaeb1799e29cc3401a6b7c9f0",
            ReadSign(header));
        Assert.Equal(
            """{"game_tag":"BlueArchive_JP","time":1757600000,"version":"1.7.2"}""",
            ReadHeadJson(header));
    }

    [Fact]
    public void Create_WhenABodyIsSigned_AppendsDataBetweenHeadAndSalt()
    {
        var factory = new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan, new FixedTimeProvider());

        var header = factory.Create("""{"game_tag":"BlueArchive_JP"}""", LauncherProfiles.BlueArchiveJapan.AuthorizationVersion);

        Assert.Equal(
            "f01780eb5b92c010599d7e0ab8c3aed2",
            ReadSign(header));
    }

    [Fact]
    public void Create_WhenHeaderIsBuilt_WritesOfficialHeadKeyOrderAndGameTag()
    {
        // 官方客户端按 { game_tag, time, version } 顺序序列化，服务端基于该精确文本
        // 重新计算签名，因此属性顺序属于协议契约。
        var factory = new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan, new FixedTimeProvider());

        using var document = JsonDocument.Parse(factory.Create("", LauncherProfiles.BlueArchiveJapan.AuthorizationVersion));
        var head = document.RootElement.GetProperty("head");

        Assert.Equal(
            new[] { "game_tag", "time", "version" },
            head.EnumerateObject().Select(property => property.Name));
        Assert.Equal(LauncherProfiles.BlueArchiveJapan.Tag, head.GetProperty("game_tag").GetString());
        Assert.Equal(FixedUnixTimeSeconds, head.GetProperty("time").GetInt64());
        Assert.Equal(
            new[] { "head", "sign" },
            document.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Fact]
    public void Create_WhenOnlyTheVersionChanges_ChangesTheSignedHeadAndSignature()
    {
        // version 参与签名计算，因此调整固定版本常量会产生服务端可感知的协议变化。
        // 时钟已固定，两次调用之间仅有版本号这一项输入不同。
        var factory = new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan, new FixedTimeProvider());

        var pinned = factory.Create("", LauncherProfiles.BlueArchiveJapan.AuthorizationVersion);
        var bumped = factory.Create("", "1.7.3");

        Assert.Equal(LauncherProfiles.BlueArchiveJapan.AuthorizationVersion, ReadVersion(pinned));
        Assert.Equal("1.7.3", ReadVersion(bumped));
        Assert.NotEqual(ReadSign(pinned), ReadSign(bumped));
        Assert.Equal("e639271e4466c89a79de4d83895a4dd1", ReadSign(bumped));
    }

    [Fact]
    public void Create_WhenTheVersionFieldIsTamperedWith_InvalidatesTheSignature()
    {
        // 从验签侧验证同一耦合关系：篡改已签名 head 中的 version 字段后，
        // 重新计算得到的签名将不再匹配。
        var factory = new AuthorizationHeaderFactory(LauncherProfiles.BlueArchiveJapan, new FixedTimeProvider());
        var header = factory.Create("", LauncherProfiles.BlueArchiveJapan.AuthorizationVersion);
        var headJson = ReadHeadJson(header);

        var tamperedHead = headJson.Replace(
            LauncherProfiles.BlueArchiveJapan.AuthorizationVersion,
            "1.7.3",
            StringComparison.Ordinal);
        var tamperedSign = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(
            $"{tamperedHead}{LauncherProfiles.BlueArchiveJapan.AuthorizationSalt}"))).ToLowerInvariant();

        Assert.NotEqual(ReadSign(header), tamperedSign);
    }

    private static string ReadHeadJson(string header)
    {
        using var document = JsonDocument.Parse(header);
        return document.RootElement.GetProperty("head").GetRawText();
    }

    private static string ReadSign(string header)
    {
        using var document = JsonDocument.Parse(header);
        return document.RootElement.GetProperty("sign").GetString()!;
    }

    private static string? ReadVersion(string header)
    {
        using var document = JsonDocument.Parse(header);
        return document.RootElement.GetProperty("head").GetProperty("version").GetString();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => FixedNow;
    }
}
