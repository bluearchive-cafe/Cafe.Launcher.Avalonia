using System;
using System.Text.RegularExpressions;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// Parsed release version and shared SemVer comparison for ordinary launcher updates.
/// </summary>
/// <param name="CoreVersion">Numeric <c>major.minor.patch</c> core.</param>
/// <param name="IsPrerelease">
/// Whether the hyphen suffix marks a test build (<c>alpha</c>, <c>beta</c> or <c>rc</c>).
/// Named codenames such as <c>2.0.0-nexon</c> are release codenames, not test builds.
/// </param>
/// <param name="SuffixLabel">Hyphen suffix without the leading hyphen, or empty when none.</param>
internal readonly record struct LauncherVersion(
    string CoreVersion,
    bool IsPrerelease,
    string SuffixLabel)
{
    public bool HasSuffix => SuffixLabel.Length > 0;
}

internal static partial class LauncherVersionParser
{
    /// <summary>Parses a bare semantic version; a leading <c>v</c> is rejected.</summary>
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
    /// Classifies a version string with the same test-versus-codename rule used by channel
    /// filtering and build identity. Build metadata after <c>+</c> is never a test suffix.
    /// </summary>
    public static bool IsPrereleaseVersion(string? value) =>
        TryParse(value, out var parsed) && parsed.IsPrerelease;

    /// <summary>
    /// Compares two parsed versions. A bare <c>X.Y.Z</c> release outranks any hyphen-suffixed
    /// build of the same core; suffixed builds order by SemVer identifier precedence on the
    /// suffix label (so <c>2.0.0-beta.1</c> &lt; <c>2.0.0-nexon</c> &lt; <c>2.0.0</c>), and
    /// build metadata after <c>+</c> is ignored.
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
