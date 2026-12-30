using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 负责启动更新应用流程：对于 Windows 安装包/便携版及 Linux AppImage，将随附的更新助手复制到独立临时目录
/// （避免在启动器退出释放文件锁时受到原目录占用影响）并传入暂存包信息启动，由助手等待当前进程退出后再替换安装；
/// 对于 Linux 发行版系统包，则在终端中移交给对应系统包管理器执行安装。
/// </summary>
internal sealed class LauncherUpdateApplier : ILauncherUpdateApplier
{
    private const string UpdaterTempSubfolderName = "updater";
    internal const string ApplyLogFileName = Constants.LauncherPaths.UpdateApplyLogFileName;

    private readonly LauncherDataRoot dataRoot;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly string tempRoot;
    private readonly string installDirectory;
    private readonly Func<string?> resolveImagePath;

    public LauncherUpdateApplier(LauncherDataRoot dataRoot, ILauncherDiagnostics diagnostics)
        : this(dataRoot, diagnostics, Path.GetTempPath(), AppContext.BaseDirectory)
    {
    }

    /// <summary>测试注入点：指定更新助手副本所在的临时根目录、安装目录以及可选的 AppImage 路径解析委托。</summary>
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
            directories = Directory.GetDirectories(Path.Combine(tempRoot, LauncherDataRoot.TempFolderName, UpdaterTempSubfolderName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 从未应用过更新的宿主上该目录不存在属于正常情况。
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
                // Windows 上仍在运行的更新助手会锁定自身可执行文件；留待下次启动时清理，不中断本次清扫。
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
            tempDirectory = Directory.CreateDirectory(
                Path.Combine(tempRoot, LauncherDataRoot.TempFolderName, UpdaterTempSubfolderName, Guid.NewGuid().ToString("N"))).FullName;
            var helperPath = Path.Combine(tempDirectory, helperName);
            File.Copy(helperSource, helperPath);

            var arguments = UpdateHelperCommand.BuildArguments(
                preparation.Target,
                preparation.PackagePath!,
                imagePath is null ? installDirectory : Path.GetDirectoryName(imagePath)!,
                executableName,
                Environment.ProcessId,
                preparation.ExpectedSha256,
                dataRoot.UpdateApplyLogPath);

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
                    // Linux 在删除文件链接后仍会保持已运行的 Native AOT 映像映射，可立即清理临时副本。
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
