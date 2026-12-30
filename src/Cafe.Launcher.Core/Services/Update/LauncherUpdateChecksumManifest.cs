using System;
using System.Collections.Generic;
using System.IO;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 解析发布附带的 <c>SHA256SUMS</c> 校验清单（标准 <c>sha256sum</c> 文本格式：
/// 64 位十六进制摘要、空白分隔符、文件名，二进制模式下文件名前可选带 <c>*</c>），
/// 生成文件名到摘要的映射表。解析采用严格模式：任意格式错误行、重复文件名或空内容都会导致整份清单解析失败，
/// 防止截断或篡改的清单静默通过校验。
/// </summary>
internal static class LauncherUpdateChecksumManifest
{
    private static readonly char[] Separators = [' ', '\t'];

    /// <summary>
    /// 尝试将 <paramref name="content"/> 解析为以文件名为键的 SHA-256 摘要映射表。
    /// 若内容为空、存在格式错误行、文件名重复或摘要不是 64 位十六进制字符，则返回 <c>false</c>。
    /// </summary>
    public static bool TryParse(string? content, out IReadOnlyDictionary<string, string> hashes)
    {
        hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var separatorIndex = line.IndexOfAny(Separators);
            if (separatorIndex <= 0)
            {
                return false;
            }

            var hash = line[..separatorIndex];
            var fileName = line[(separatorIndex + 1)..].TrimStart(Separators);
            if (fileName.StartsWith('*'))
            {
                fileName = fileName[1..];
            }

            if (!PackageIntegrity.IsHexSha256(hash) || fileName.Length == 0)
            {
                return false;
            }

            if (!parsed.TryAdd(fileName, hash.ToLowerInvariant()))
            {
                return false;
            }
        }

        if (parsed.Count == 0)
        {
            return false;
        }

        hashes = parsed;
        return true;
    }

    /// <summary>获取 <paramref name="fileName"/> 对应的 SHA-256 摘要；若清单中未包含该文件则返回 <c>false</c>。</summary>
    public static bool TryGetHash(
        IReadOnlyDictionary<string, string> hashes,
        string fileName,
        out string hash)
    {
        ArgumentNullException.ThrowIfNull(hashes);
        if (hashes.TryGetValue(fileName, out var found))
        {
            hash = found;
            return true;
        }

        hash = "";
        return false;
    }
}
