using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.Auth;

/// <summary>
/// 构建官方启动器 API 所需的 MD5 签名授权头。
/// 使用 MD5 是官方协议的强制要求，而非设计选择；仅用于请求完整性签名
/// （不涉及密码存储或证书校验），服务端另通过 <c>time</c> 字段校验时效性。
/// </summary>
/// <remarks>
/// 被签名的两个游戏值（<c>game_tag</c> 与 salt）来自注入的 <see cref="YostarGameProfile"/>：
/// 它们换游戏就换，且写错不会在本地报错、只会让服务端拒绝，因此不由静态常量兜底。
/// </remarks>
internal sealed class AuthorizationHeaderFactory
{
    private readonly YostarGameProfile gameProfile;
    private readonly TimeProvider timeProvider;

    /// <summary>使用系统时钟创建工厂实例（生产路径）。</summary>
    public AuthorizationHeaderFactory(YostarGameProfile gameProfile) : this(gameProfile, TimeProvider.System)
    {
    }

    /// <summary>
    /// 使用显式时钟创建工厂实例。由于 <c>time</c> 字段参与签名，测试中通过固定时钟确保签名可复现。
    /// </summary>
    public AuthorizationHeaderFactory(YostarGameProfile gameProfile, TimeProvider timeProvider)
    {
        this.gameProfile = gameProfile;
        this.timeProvider = timeProvider;
    }

    public string Create(string data, string version)
    {
        var head = new AuthorizationHead
        {
            GameTag = gameProfile.Tag,
            Time = timeProvider.GetUtcNow().ToUnixTimeSeconds(),
            Version = version
        };

        var headJson = JsonSerializer.Serialize(head, CoreJsonContext.Default.AuthorizationHead);
        var signSource = $"{headJson}{data ?? ""}{gameProfile.AuthorizationSalt}";
        var sign = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(signSource))).ToLowerInvariant();

        return JsonSerializer.Serialize(new AuthorizationHeader
        {
            Head = head,
            Sign = sign
        }, CoreJsonContext.Default.AuthorizationHeader);
    }

    internal sealed class AuthorizationHeader
    {
        [JsonPropertyName("head")]
        public AuthorizationHead Head { get; set; } = new();

        [JsonPropertyName("sign")]
        public string Sign { get; set; } = "";
    }

    internal sealed class AuthorizationHead
    {
        [JsonPropertyName("game_tag")]
        public string GameTag { get; set; } = "";

        [JsonPropertyName("time")]
        public long Time { get; set; }

        [JsonPropertyName("version")]
        public string Version { get; set; } = "";
    }
}
