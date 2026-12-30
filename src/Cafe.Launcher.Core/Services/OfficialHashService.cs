using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 计算与官方启动器协议一致的完整性哈希。
/// 此处使用 MD5 生成本地防误损校验字段（清单与配置中的 <c>vc</c>），而非密码学认证：
/// 能够篡改清单的攻击者同样可以重算 <c>vc</c>，因此该哈希仅用于防范意外损坏，
/// 与官方启动器的校验方案保持兼容。
/// </summary>
internal static class OfficialHashService
{
    public static string GetManifestInfoHash(string name, string version, string basis)
    {
        return GetObjectHash([name, version, basis]);
    }

    public static string GetManifestFileHash(ManifestFile file)
    {
        // 字段顺序必须与官方清单的 JSON 键顺序（path、hash、size）保持一致：
        // 官方启动器对远程文件对象按 path/hash/size 顺序计算 vc = MD5(Object.values(file).join(";"))。
        // 序列化后的 ManifestFile 字段顺序（见 Models/LocalGameContracts.cs）也需同步保持一致，
        // 以确保两边启动器互通读取 manifest.json 时不会误判为损坏。
        return GetObjectHash([file.Path, file.Hash, file.Size]);
    }

    public static string GetGameConfigHash(GameLauncherConfig config)
    {
        return GetObjectHash([
            config.Tag ?? "",
            config.Name ?? "",
            string.Join(",", config.Params),
            config.Version ?? ""
        ]);
    }

    public static bool IsManifestInfoHashValid(LocalManifest manifest)
    {
        return string.Equals(
            manifest.Vc,
            GetManifestInfoHash(manifest.Name ?? "", manifest.Version ?? "", manifest.Basis ?? ""),
            StringComparison.Ordinal);
    }

    public static bool IsManifestFileHashValid(ManifestFile file)
    {
        return string.Equals(file.Vc, GetManifestFileHash(file), StringComparison.Ordinal);
    }

    public static bool IsGameConfigHashValid(GameLauncherConfig config)
    {
        return string.Equals(config.Vc, GetGameConfigHash(config), StringComparison.Ordinal);
    }

    private static string GetObjectHash(IReadOnlyList<string> values)
    {
        var text = string.Join(";", values);
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToBase64String(hash);
    }
}
