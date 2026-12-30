using System;
using System.Globalization;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 支持预发布后缀的语义化版本比较器（例如 <c>1.0.0-beta.1</c> &lt; <c>1.0.0</c>）。
/// 非数字段按 0 处理，与原 Electron 版启动器的行为保持一致。
/// </summary>
internal static class VersionComparer
{
    public static int Compare(string? v1, string? v2)
    {
        var core1 = StripPrereleaseSuffix(v1 ?? "", out var suffix1);
        var core2 = StripPrereleaseSuffix(v2 ?? "", out var suffix2);

        var v1Arr = core1.Split('.');
        var v2Arr = core2.Split('.');
        var len = Math.Max(v1Arr.Length, v2Arr.Length);

        for (var i = 0; i < len; i++)
        {
            var num1 = ParseSegment(v1Arr, i);
            var num2 = ParseSegment(v2Arr, i);

            if (num1 > num2) return 1;
            if (num1 < num2) return -1;
        }

        // 数字部分相等，比较预发布状态。
        // 按 SemVer 2.0.0 规范：预发布版本的优先级低于正式版本。
        if (suffix1 is null && suffix2 is not null) return 1;
        if (suffix1 is not null && suffix2 is null) return -1;
        if (suffix1 is not null && suffix2 is not null) return ComparePrerelease(suffix1, suffix2);
        return 0;
    }

    /// <summary>返回去除预发布后缀后的版本号，并通过输出参数返回后缀本身。</summary>
    private static string StripPrereleaseSuffix(string version, out string? suffix)
    {
        suffix = null;
        if (string.IsNullOrEmpty(version)) return version;
        var dashIndex = version.IndexOf('-');
        if (dashIndex < 0) return version;
        suffix = version[(dashIndex + 1)..];
        return version[..dashIndex];
    }

    /// <summary>
    /// 按 SemVer 2.0.0 第 11 节规则比较两个预发布标识符：
    /// 纯数字标识符按数值比较，字母数字标识符按 ASCII 字典序比较；
    /// 纯数字标识符的优先级始终低于非纯数字标识符；
    /// 前置标识符全部相同时，字段数更多的预发布版本优先级更高。
    /// </summary>
    /// <remarks>
    /// 启动器更新服务的版本排序共享同一套规则，因此直接复用此方法而不各自维护副本，
    /// 避免两套实现悄然漂移；两侧均通过相同版本向量的测试锁定行为。
    /// </remarks>
    public static int ComparePrerelease(string s1, string s2)
    {
        var parts1 = s1.Split('.');
        var parts2 = s2.Split('.');
        var maxLen = Math.Max(parts1.Length, parts2.Length);

        for (var i = 0; i < maxLen; i++)
        {
            if (i >= parts1.Length) return -1;
            if (i >= parts2.Length) return 1;

            var n1IsNumeric = TryParseNumericSegment(parts1[i], out var n1);
            var n2IsNumeric = TryParseNumericSegment(parts2[i], out var n2);

            if (n1IsNumeric && n2IsNumeric)
            {
                if (n1 > n2) return 1;
                if (n1 < n2) return -1;
            }
            else if (n1IsNumeric != n2IsNumeric)
            {
                // 纯数字标识符优先级低于字母数字标识符（SemVer 2.0.0 第 11 节）
                return n1IsNumeric ? -1 : 1;
            }
            else
            {
                var cmp = string.Compare(parts1[i], parts2[i], StringComparison.Ordinal);
                if (cmp != 0) return cmp;
            }
        }

        return 0;
    }

    private static int ParseSegment(string[] values, int index)
    {
        if (index >= values.Length) return 0;
        return TryParseNumericSegment(values[index], out var value) ? value : 0;
    }

    private static bool TryParseNumericSegment(string segment, out int value) =>
        int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
