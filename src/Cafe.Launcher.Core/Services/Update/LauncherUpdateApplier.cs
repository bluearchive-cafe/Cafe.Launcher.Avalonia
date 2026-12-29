using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// Starts the update helper: copies the shipped helper executable into a fresh temp
/// directory (so it is not subject to the file locks that will be released when the
/// launcher exits), then launches it with the staged package details. The helper
/// waits for this process to exit before touching the installation.
/// </summary>
internal sealed class LauncherUpdateApplier : ILauncherUpdateApplier
{
    private const string TempFolderName = "CafeLauncherUpdate";
    internal const string ApplyLogFileName = "update-apply.log";

    private readonly LauncherDataRoot dataRoot;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly string tempRoot;
    private readonly string installDirectory;
    private readonly Func<string?> resolveImagePath;

    public LauncherUpdateApplier(LauncherDataRoot dataRoot, ILauncherDiagnostics diagnostics)
        : this(dataRoot, diagnostics, Path.GetTempPath(), AppContext.BaseDirectory)
    {
    }

    /// <summary>Test seam: the temp root the helper copies live under, and the directory the helper ships in.</summary>
    internal LauncherUpdateApplier(
        LauncherDataRoot dataRoot,
        ILauncherDiagnostics diagnostics,
        string tempRoot,
        string installDirectory,
        Func<string?>? resolveImagePath = null)
    {
        this.dataRoot = dataRoot;
        this.diagnostics = diagnostics;
        this.tempRoot = tempRoot;
        this.installDirectory = TrimTrailingSeparator(installDirectory);
        this.resolveImagePath = resolveImagePath ?? LauncherUpdateHostInfoProvider.TryGetAppImagePath;
    }

    /// <inheritdoc />
    public bool IsAvailable
    {
        get
        {
            var target = LinuxPackageUpdate.InstalledTarget(installDirectory);
            return target != LauncherUpdateTarget.ExternalDownload
                ? LinuxPackageUpdate.IsAvailable(target)
                : File.Exists(Path.Combine(installDirectory, OperatingSystem.IsLinux()
                    ? UpdateHelperCommand.LinuxHelperExecutableName
                    : UpdateHelperCommand.HelperExecutableName));
        }
    }

    /// <inheritdoc />
    public void CleanupAbandonedHelperDirectories()
    {
        string[] directories;
        try
        {
            directories = Directory.GetDirectories(Path.Combine(tempRoot, TempFolderName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A missing root is the normal case on hosts that never applied an update.
            return;
        }

        foreach (var directory in directories)
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _))
            {
                continue;
            }

            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A running helper holds its executable on Windows; leave its directory
                // for a later launch instead of failing the sweep.
            }
        }
    }

    /// <inheritdoc />
    public bool TryStartApply(LauncherSelfUpdatePreparation preparation)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        if (preparation.Status != LauncherSelfUpdatePreparationStatus.Ready
            || string.IsNullOrWhiteSpace(preparation.PackagePath)
            || preparation.Target == LauncherUpdateTarget.ExternalDownload)
        {
            return false;
        }

        if (LauncherUpdatePackages.IsLinuxPackageManagerTarget(preparation.Target))
        {
            return TryStartPackageUpdate(preparation);
        }

        var isAppImage = preparation.Target == LauncherUpdateTarget.LinuxAppImage;
        var imagePath = isAppImage ? resolveImagePath() : null;
        if (isAppImage && imagePath is null)
        {
            ReportFailure("The running AppImage cannot be replaced.");
            return false;
        }

        var helperName = isAppImage
            ? UpdateHelperCommand.LinuxHelperExecutableName
            : UpdateHelperCommand.HelperExecutableName;
        var helperSource = Path.Combine(installDirectory, helperName);
        if (!File.Exists(helperSource))
        {
            ReportFailure($"The update helper is missing: {helperSource}");
            return false;
        }

        var executableName = Path.GetFileName(imagePath ?? Environment.ProcessPath);
        if (string.IsNullOrWhiteSpace(executableName))
        {
            ReportFailure("The launcher executable name could not be resolved.");
            return false;
        }

        string? tempDirectory = null;
        try
        {
            tempDirectory = isAppImage
                ? Directory.CreateTempSubdirectory("cafe-launcher-update-").FullName
                : Directory.CreateDirectory(Path.Combine(tempRoot, TempFolderName, Guid.NewGuid().ToString("N"))).FullName;
            var helperPath = Path.Combine(tempDirectory, helperName);
            File.Copy(helperSource, helperPath);

            var arguments = UpdateHelperCommand.BuildArguments(
                preparation.Target,
                preparation.PackagePath!,
                imagePath is null ? installDirectory : Path.GetDirectoryName(imagePath)!,
                executableName,
                Environment.ProcessId,
                preparation.ExpectedSha256,
                Path.Combine(dataRoot.Root, ApplyLogFileName));

            var startInfo = new ProcessStartInfo
            {
                FileName = helperPath,
                WorkingDirectory = imagePath is null ? tempDirectory : Path.GetDirectoryName(imagePath)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            return process is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            ReportFailure($"Failed to start the update helper: {exception.Message}");
            return false;
        }
        finally
        {
            if (isAppImage && tempDirectory is not null)
            {
                try
                {
                    // Linux keeps the running Native AOT image mapped after it is unlinked.
                    File.Delete(Path.Combine(tempDirectory, helperName));
                    Directory.Delete(tempDirectory);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    ReportFailure($"Failed to remove the temporary update helper: {exception.Message}");
                }
            }
        }
    }

    private bool TryStartPackageUpdate(LauncherSelfUpdatePreparation preparation)
    {
        if (LinuxPackageUpdate.InstalledTarget(installDirectory) != preparation.Target
            || LinuxPackageUpdate.CreateStartInfo(preparation, Environment.ProcessId, File.Exists) is not { } start)
        {
            ReportFailure("The package, package manager, sudo, or terminal needed for the update is unavailable.");
            return false;
        }

        try
        {
            using var terminal = Process.Start(start);
            return terminal is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        {
            ReportFailure($"Failed to open the update terminal: {exception.Message}");
            return false;
        }
    }

    private void ReportFailure(string message) =>
        diagnostics.LogMessage(LogEntrySeverity.Warn, "LauncherSelfUpdate", message);

    private static string TrimTrailingSeparator(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.Length == 0 ? path : trimmed;
    }
}
