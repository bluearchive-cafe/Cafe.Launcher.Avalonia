using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Updater.Core;

/// <summary>供更新助手参数校验与更新应用阶段共用的 SHA-256 完整性辅助方法。</summary>
public static class PackageIntegrity
{
    /// <summary>当 <paramref name="value"/> 恰好为 64 个十六进制字符时返回 <c>true</c>。</summary>
    public static bool IsHexSha256(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>重新计算 <paramref name="path"/> 对应文件的 SHA-256，并与预期摘要比较。</summary>
    public static async Task<bool> MatchesSha256Async(
        string path,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81_920,
            useAsync: true);
        var actual = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return string.Equals(
            Convert.ToHexString(actual),
            expectedSha256,
            StringComparison.OrdinalIgnoreCase);
    }
}
