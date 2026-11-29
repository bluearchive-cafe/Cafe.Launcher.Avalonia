using System;
using System.Diagnostics;
using System.IO;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>Hands a verified release package to the installed distribution's package manager.</summary>
internal static class LinuxPackageUpdate
{
    private const string Launcher = "/usr/bin/cafe-launcher";

    private static readonly (string Executable, string[] Arguments)[] Terminals =
    [
        ("/usr/bin/xdg-terminal-exec", ["--"]),
        ("/usr/bin/x-terminal-emulator", ["-e"]),
        ("/usr/bin/konsole", ["-e"]),
        ("/usr/bin/gnome-terminal", ["--"]),
        ("/usr/bin/xfce4-terminal", ["--execute"]),
        ("/usr/bin/xterm", ["-e"])
    ];

    // This shell never runs as root. Only the fixed package manager command crosses sudo.
    // C# files are checked out with CRLF; the shell requires LF.
    internal static readonly string TerminalScript = """
        fail() {
            printf '\n%s\n' "$1" >&2
            printf '%s' 'Press Enter to close this window. ' >&2
            IFS= read -r ignored
            exit 1
        }
        trap 'exit 1' HUP INT TERM
        pid=$1
        package=$2
        expected=$3
        manager=$4
        action=$5
        launcher=$6
        remaining=120
        while kill -0 "$pid" 2>/dev/null; do
            [ "$remaining" -gt 0 ] || fail 'Cafe Launcher did not exit. No package was installed.'
            remaining=$((remaining - 1))
            /usr/bin/sleep 1
        done
        work=$(/usr/bin/mktemp -d /tmp/cafe-launcher-package.XXXXXXXX) || fail 'Could not stage the update.'
        trap '/usr/bin/rm -rf -- "$work"' EXIT
        staged="$work/${package##*/}"
        /usr/bin/cp -- "$package" "$staged" || fail 'Could not copy the update package.'
        actual=$(/usr/bin/sha256sum < "$staged") || fail 'Could not read the update package.'
        [ "${actual%% *}" = "$expected" ] || fail 'SHA-256 verification failed. No package was installed.'
        /usr/bin/sudo -k -- "$manager" "$action" -- "$staged" || fail 'Update cancelled or failed. You can reopen Cafe Launcher manually.'
        /usr/bin/setsid -f "$launcher" </dev/null >/dev/null 2>&1 || fail 'Update installed. Open Cafe Launcher manually.'
        """.ReplaceLineEndings("\n");

    internal static LauncherUpdateTarget InstalledTarget(string installDirectory) => OperatingSystem.IsLinux()
        ? ResolveTarget(Environment.GetEnvironmentVariable("CAFE_LAUNCHER_PACKAGE_FORMAT"), installDirectory)
        : LauncherUpdateTarget.ExternalDownload;

    internal static LauncherUpdateTarget ResolveTarget(string? format, string installDirectory) =>
        (format, Path.TrimEndingDirectorySeparator(installDirectory)) switch
        {
            ("deb", "/opt/cafe-launcher") => LauncherUpdateTarget.LinuxDeb,
            ("rpm", "/opt/cafe-launcher") => LauncherUpdateTarget.LinuxRpm,
            ("pacman", "/usr/lib/cafe-launcher") => LauncherUpdateTarget.LinuxArch,
            _ => LauncherUpdateTarget.ExternalDownload
        };

    internal static string? PackageSuffix(LauncherUpdateTarget target) => target switch
    {
        LauncherUpdateTarget.LinuxDeb => "_linux-x64.deb",
        LauncherUpdateTarget.LinuxRpm => "_linux-x64.rpm",
        LauncherUpdateTarget.LinuxArch => "_linux-x64.pkg.tar.zst",
        _ => null
    };

    internal static bool IsAvailable(LauncherUpdateTarget target) =>
        FindTools(target, File.Exists) is not null;

    internal static ProcessStartInfo? CreateStartInfo(
        LauncherSelfUpdatePreparation preparation, int parentPid, Func<string, bool> exists)
    {
        var suffix = PackageSuffix(preparation.Target);
        if (suffix is null || preparation.PackagePath is not { } package || !Path.IsPathFullyQualified(package)
            || !package.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || !exists(package)
            || !PackageIntegrity.IsHexSha256(preparation.ExpectedSha256)
            || FindTools(preparation.Target, exists) is not { } tools)
        {
            return null;
        }

        var start = new ProcessStartInfo { FileName = tools.Terminal, UseShellExecute = false, WorkingDirectory = "/" };
        foreach (var argument in tools.TerminalArgs)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var argument in new[]
        {
            "/bin/sh", "-c", TerminalScript, "cafe-launcher-update",
            parentPid.ToString(System.Globalization.CultureInfo.InvariantCulture), package,
            preparation.ExpectedSha256.ToLowerInvariant(), tools.Manager, tools.Action, Launcher
        })
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    private static (string Terminal, string[] TerminalArgs, string Manager, string Action)? FindTools(
        LauncherUpdateTarget target, Func<string, bool> exists)
    {
        var (manager, action) = target switch
        {
            LauncherUpdateTarget.LinuxDeb => ("/usr/bin/apt-get", "install"),
            LauncherUpdateTarget.LinuxRpm => ("/usr/bin/dnf", "install"),
            LauncherUpdateTarget.LinuxArch => ("/usr/bin/pacman", "-U"),
            _ => ("", "")
        };
        if (manager.Length == 0 || !exists(manager) || !exists(Launcher) || !exists("/usr/bin/sudo"))
        {
            return null;
        }

        foreach (var (executable, args) in Terminals)
        {
            if (exists(executable))
            {
                return (executable, args, manager, action);
            }
        }

        return null;
    }
}
