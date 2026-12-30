using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Cafe.Launcher.Core;

/// <summary>
/// 已发布启动器宿主程序的不可变构建身份。由宿主基于自身程序集构造并传入各模块，
/// 避免类库意外读取并上报实现程序集自身的版本号。
/// </summary>
public sealed record LauncherBuildIdentity(
    string LauncherVersion,
    string CommitSha,
    string BuildTime,
    string BuildConfiguration)
{
    /// <summary>用于启动器服务请求的 User-Agent 标识。</summary>
    public string UserAgent => Helpers.LauncherUserAgent.Create(LauncherVersion);

    /// <summary>
    /// 当前构建是否为测试预发布版（带 <c>alpha</c>、<c>beta</c> 或 <c>rc</c> 连字符后缀）。
    /// 如 <c>2.0.0-nexon</c> 这类命名代号版本以及 <c>+</c> 之后的构建元数据仍视为正式构建。
    /// 此处是判断「当前是否为测试版构建」的唯一入口，依赖发布通道的默认值应读取该属性，
    /// 而不是直接反射入口程序集。
    /// </summary>
    public bool IsPrerelease => Services.Update.LauncherVersionParser.IsPrereleaseVersion(LauncherVersion);

    public static LauncherBuildIdentity FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "1.0.0";
        var commitSha = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "CommitSha")
            ?.Value
            ?? "unknown";
        var rawBuildTime = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "BuildTime")
            ?.Value;

        return new LauncherBuildIdentity(
            version,
            commitSha,
            FormatBuildTime(rawBuildTime),
            ResolveBuildConfiguration());
    }

    private static string FormatBuildTime(string? rawBuildTime)
    {
        if (string.IsNullOrWhiteSpace(rawBuildTime))
        {
            return "";
        }

        return DateTimeOffset.TryParse(rawBuildTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var commitTime)
            ? commitTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : rawBuildTime;
    }

    private static string ResolveBuildConfiguration()
    {
#if DEBUG
        return "Debug";
#else
        return "Release";
#endif
    }
}
