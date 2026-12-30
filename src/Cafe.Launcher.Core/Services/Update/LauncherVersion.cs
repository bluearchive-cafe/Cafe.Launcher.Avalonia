using System;
using System.Text.RegularExpressions;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 已解析的发布版本号，供常规启动器更新进行统一的 SemVer 比较。
/// </summary>
/// <param name="CoreVersion">纯数字的 <c>major.minor.patch</c> 核心版本号。</param>
/// <param name="IsPrerelease">
/// 连字符后缀是否表示测试构建（<c>alpha</c>、<c>beta</c> 或 <c>rc</c>）。
/// 诸如 <c>2.0.0-nexon</c> 的命名代号属于正式发布代号，而非测试构建。
/// </param>
/// <param name="SuffixLabel">不含前导连字符的后缀标签；无后缀时为空字符串。</param>
internal readonly record struct LauncherVersion(
    string CoreVersion,
    bool IsPrerelease,
    string SuffixLabel)
{
    public bool HasSuffix => SuffixLabel.Length > 0;
}

internal static partial class LauncherVersionParser
{
    /// <summary>解析不带前导 <c>v</c> 的标准语义化版本号；包含前导 <c>v</c> 时解析失败。</summary>
    public static bool TryParse(string? value, out LauncherVersion version)
    {
        if (value is null)
        {
            version = default;
            return false;
        }

        var match = SemanticVersionRegex().Match(value);
        if (!match.Success)
        {
            version = default;
            return false;
        }

        var suffixLabel = match.Groups[4].Success ? match.Groups[4].Value : "";
        version = new LauncherVersion(
            $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}",
            IsTestPrereleaseSuffix(suffixLabel),
            suffixLabel);
        return true;
    }

    /// <summary>
    /// 按与更新通道过滤和构建标识相同的测试版/代号区分规则判断版本号是否属于预发布测试版。
    /// <c>+</c> 之后的构建元数据不视为测试后缀。
    /// </summary>
    public static bool IsPrereleaseVersion(string? value) =>
        TryParse(value, out var parsed) && parsed.IsPrerelease;

    /// <summary>
    /// 比较两个已解析版本号。相同核心版本下，无后缀的正式版 <c>X.Y.Z</c> 高于任何带连字符后缀的构建；
    /// 均带后缀时按 SemVer 标识符优先级比较后缀标签（如 <c>2.0.0-beta.1</c> &lt; <c>2.0.0-nexon</c> &lt; <c>2.0.0</c>），
    /// 并忽略 <c>+</c> 之后的构建元数据。
    /// </summary>
    public static int Compare(LauncherVersion left, LauncherVersion right)
    {
        var coreComparison = VersionComparer.Compare(left.CoreVersion, right.CoreVersion);
        if (coreComparison != 0)
        {
            return coreComparison;
        }

        if (left.HasSuffix != right.HasSuffix)
        {
            return left.HasSuffix ? -1 : 1;
        }

        if (!left.HasSuffix)
        {
            return 0;
        }

        return VersionComparer.ComparePrerelease(left.SuffixLabel, right.SuffixLabel);
    }

    private static bool IsTestPrereleaseSuffix(string suffix) =>
        suffix.Length > 0 && TestPrereleasePrefixRegex().IsMatch(suffix);

    [GeneratedRegex(
        @"^(?:alpha|beta|rc)(?:[^a-zA-Z]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TestPrereleasePrefixRegex();

    [GeneratedRegex(
        @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SemanticVersionRegex();
}
