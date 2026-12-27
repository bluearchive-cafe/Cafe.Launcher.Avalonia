using System;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Cafe.Launcher.Core;

/// <summary>
/// Immutable identity of the shipped launcher host. The host creates it from
/// its own assembly and passes it into modules, so a class library never
/// accidentally reports its implementation assembly's version.
/// </summary>
public sealed record LauncherBuildIdentity(
    string LauncherVersion,
    string CommitSha,
    string BuildTime,
    string BuildConfiguration)
{
    /// <summary>Request identity for launcher service checks.</summary>
    public string UserAgent => Helpers.LauncherUserAgent.Create(LauncherVersion);

    /// <summary>
    /// Whether this build is a test pre-release (<c>alpha</c>, <c>beta</c> or <c>rc</c> hyphen
    /// suffix). Named version codenames such as <c>2.0.0-nexon</c> and build metadata after
    /// <c>+</c> are release builds. The single place that decides "am I a beta build"; defaults
    /// that depend on the release channel consume this instead of reflecting over the entry assembly.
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
