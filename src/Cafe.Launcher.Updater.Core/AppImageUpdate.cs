using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Updater.Core;

/// <summary>Validates and replaces a Linux Type 2 AppImage without changing its path.</summary>
public static class AppImageUpdate
{
    /// <summary>Checks for a non-symlink ELF with the Type 2 AppImage signature.</summary>
    public static bool IsType2Image(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            return false;
        }

        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[11];
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length
            && header[..4].SequenceEqual("\u007fELF"u8)
            && header[8..].SequenceEqual("AI\u0002"u8);
    }

    internal static async Task<UpdaterExitCode> ApplyAsync(
        UpdaterArguments arguments,
        CancellationToken cancellationToken,
        Func<ProcessStartInfo, Task<bool>>? launch = null)
    {
        if (!Path.IsPathFullyQualified(arguments.InstallDirectory)
            || arguments.ExecutableName is "" or "." or ".."
            || Path.GetFileName(arguments.ExecutableName) != arguments.ExecutableName)
        {
            UpdateLog.Write(arguments, "The AppImage destination is invalid.");
            return UpdaterExitCode.Usage;
        }

        var destination = Path.Combine(arguments.InstallDirectory, arguments.ExecutableName);
        if (!IsType2Image(destination))
        {
            UpdateLog.Write(arguments, "The installed AppImage is missing or invalid.");
            return UpdaterExitCode.PackageLayoutInvalid;
        }

        var staging = Path.Combine(arguments.InstallDirectory, $".cafe-launcher-update-{Guid.NewGuid():N}");
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(staging, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(staging);
        }
        var candidate = Path.Combine(staging, "new.AppImage");
        var backup = Path.Combine(staging, "previous.AppImage");
        var keepBackup = false;
        try
        {
            File.Copy(arguments.PackagePath, candidate);
            // Verify the exact file we will rename into place, not the download it was copied from.
            if (!await PackageIntegrity.MatchesSha256Async(candidate, arguments.ExpectedSha256, cancellationToken)
                .ConfigureAwait(false))
            {
                UpdateLog.Write(arguments, "Package SHA-256 verification failed; aborting.");
                return UpdaterExitCode.PackageIntegrityFailure;
            }

            if (!IsType2Image(candidate))
            {
                UpdateLog.Write(arguments, "The verified package is not a Type 2 AppImage.");
                return UpdaterExitCode.PackageLayoutInvalid;
            }

            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(candidate, (File.GetUnixFileMode(destination) & (UnixFileMode)0x1ff) | UnixFileMode.UserExecute);
            }
            File.Copy(destination, backup);
            File.Move(candidate, destination, overwrite: true);
            keepBackup = true;

            if (await LaunchAsync(arguments, destination, launch).ConfigureAwait(false))
            {
                keepBackup = false;
                UpdateLog.Write(arguments, "AppImage update completed.");
                return UpdaterExitCode.Success;
            }

            File.Move(backup, destination, overwrite: true);
            keepBackup = false;
            UpdateLog.Write(arguments, "Restored the previous AppImage.");
            await LaunchAsync(arguments, destination, launch).ConfigureAwait(false);
            return UpdaterExitCode.PreviousVersionRestored;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            var recovery = keepBackup ? $" The previous AppImage is kept at '{backup}'." : "";
            UpdateLog.Write(arguments, $"Failed to replace the AppImage: {exception.Message}.{recovery}");
            return UpdaterExitCode.InstallMoveFailure;
        }
        finally
        {
            if (!keepBackup)
            {
                try
                {
                    Directory.Delete(staging, recursive: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    UpdateLog.Write(arguments, $"Could not remove AppImage staging directory '{staging}': {exception.Message}");
                }
            }
        }
    }

    private static async Task<bool> LaunchAsync(
        UpdaterArguments arguments, string image, Func<ProcessStartInfo, Task<bool>>? launch)
    {
        var info = new ProcessStartInfo
        {
            FileName = image,
            WorkingDirectory = arguments.InstallDirectory,
            UseShellExecute = false
        };
        // The pinned runtime does not export the flag when extraction was requested on its CLI.
        if (info.Environment.TryGetValue("APPDIR", out var appDir)
            && Path.GetFileName(appDir)?.StartsWith("appimage_extracted_", StringComparison.Ordinal) == true)
        {
            info.ArgumentList.Add("--appimage-extract-and-run");
        }

        foreach (var name in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" })
        {
            info.Environment.Remove(name);
        }

        try
        {
            return await (launch ?? StartsSuccessfullyAsync)(info).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            UpdateLog.Write(arguments, $"Failed to start '{image}': {exception.Message}");
            return false;
        }
    }

    private static async Task<bool> StartsSuccessfullyAsync(ProcessStartInfo info)
    {
        using var child = Process.Start(info);
        if (child is null)
        {
            return false;
        }

        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await child.WaitForExitAsync(startup.Token).ConfigureAwait(false);
            return child.ExitCode == 0;
        }
        catch (OperationCanceledException) when (startup.IsCancellationRequested)
        {
            return true;
        }
    }
}
