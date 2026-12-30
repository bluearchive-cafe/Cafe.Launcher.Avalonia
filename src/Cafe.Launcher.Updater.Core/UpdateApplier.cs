using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Updater.Core;

/// <summary>
/// 在父进程退出后应用已校验的启动器更新：安装版交由 Inno 安装程序提权静默安装；
/// 便携版将解压后的新包与原安装目录互换，并在失败时回滚。
/// 便携版切换会保留旧版本直到新版本成功拉起：缺少启动器可执行文件的包会在替换前被拒绝，
/// 若新版本无法启动则自动恢复旧版本并尝试重新拉起。所有失败都会在日志中记录具体原因并尽量保留可运行的启动器。
/// 替换后要启动的可执行文件会在目标安装目录内解析——优先使用启动助手时传入的名称，
/// 若不存在则回退到当前产品名对应的启动器名称，以兼容跨版本重命名（因为执行更新的助手总是来自已安装的旧版本）。
/// </summary>
public static class UpdateApplier
{
    /// <summary>等待启动器父进程退出的最长超时时间。</summary>
    internal static readonly TimeSpan ParentExitTimeout = TimeSpan.FromMinutes(2);

    /// <summary>执行更新应用流程并返回稳定的私有协议退出码。</summary>
    public static async Task<UpdaterExitCode> ApplyAsync(
        UpdaterArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var stopwatch = Stopwatch.StartNew();
        UpdateLog.Write(arguments, $"Apply started (mode={arguments.Mode}, parentPid={arguments.ParentProcessId}).");

        try
        {
            await WaitForParentExitAsync(arguments.ParentProcessId, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            UpdateLog.Write(arguments, "The launcher process did not exit in time; aborting.");
            return UpdaterExitCode.ParentExitTimeout;
        }

        if (arguments.Mode == UpdateApplyMode.AppImage)
        {
            if (OperatingSystem.IsLinux())
            {
                return await AppImageUpdate.ApplyAsync(arguments, cancellationToken).ConfigureAwait(false);
            }

            UpdateLog.Write(arguments, "AppImage updates are Linux-only.");
            return UpdaterExitCode.Usage;
        }

        if (!await PackageIntegrity
            .MatchesSha256Async(arguments.PackagePath, arguments.ExpectedSha256, cancellationToken)
            .ConfigureAwait(false))
        {
            UpdateLog.Write(arguments, "Package SHA-256 verification failed; aborting.");
            return UpdaterExitCode.PackageIntegrityFailure;
        }

        return arguments.Mode == UpdateApplyMode.Installer
            ? RunInstaller(arguments, stopwatch)
            : ReplacePortableDirectory(arguments, stopwatch);
    }

    private static async Task WaitForParentExitAsync(int parentProcessId, CancellationToken cancellationToken)
    {
        try
        {
            using var parent = Process.GetProcessById(parentProcessId);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(ParentExitTimeout);
            try
            {
                await parent.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Parent process {parentProcessId} did not exit within {ParentExitTimeout}.");
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // 父进程在等待前已退出。
        }
    }

    private static UpdaterExitCode RunInstaller(UpdaterArguments arguments, Stopwatch stopwatch)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = arguments.PackagePath,
            Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(arguments.PackagePath) ?? ""
        };

        Process? installer;
        try
        {
            installer = Process.Start(startInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            UpdateLog.Write(arguments, $"Failed to start the installer: {exception.Message}");
            return UpdaterExitCode.InstallerStartFailure;
        }

        if (installer is null)
        {
            UpdateLog.Write(arguments, "The installer did not start.");
            return UpdaterExitCode.InstallerStartFailure;
        }

        using (installer)
        {
            installer.WaitForExit();
            if (installer.ExitCode != 0)
            {
                UpdateLog.Write(arguments, $"The installer exited with code {installer.ExitCode}.");
                return UpdaterExitCode.InstallerFailure;
            }
        }

        var launcherName = UpdateApplyPlan.ResolveLauncherExecutableName(
            arguments.InstallDirectory,
            arguments.ExecutableName);
        if (launcherName is null)
        {
            UpdateLog.Write(arguments, MissingLauncherMessage(arguments));
            return UpdaterExitCode.LauncherStartFailure;
        }

        if (!LaunchApplication(arguments, launcherName))
        {
            return UpdaterExitCode.LauncherStartFailure;
        }

        LogApplyCompleted(arguments, stopwatch);
        return UpdaterExitCode.Success;
    }

    private static UpdaterExitCode ReplacePortableDirectory(
        UpdaterArguments arguments,
        Stopwatch stopwatch)
    {
        var staging = UpdateApplyPlan.StagingDirectory(arguments.InstallDirectory, arguments.ParentProcessId);
        var backup = UpdateApplyPlan.BackupDirectory(arguments.InstallDirectory, arguments.ParentProcessId);

        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            Directory.CreateDirectory(staging);
            ZipFile.ExtractToDirectory(arguments.PackagePath, staging, overwriteFiles: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            UpdateLog.Write(arguments, $"Failed to extract the package: {exception.Message}");
            TryDeleteDirectory(staging);
            return UpdaterExitCode.PackageExtractionFailure;
        }

        var launcherName = UpdateApplyPlan.ResolveLauncherExecutableName(staging, arguments.ExecutableName);
        if (launcherName is null)
        {
            UpdateLog.Write(
                arguments,
                $"The package contains neither '{arguments.ExecutableName}' nor "
                    + $"'{UpdateApplyPlan.LauncherExecutableName}'; keeping the current installation.");
            TryDeleteDirectory(staging);
            return UpdaterExitCode.PackageLayoutInvalid;
        }

        try
        {
            if (Directory.Exists(backup))
            {
                Directory.Delete(backup, recursive: true);
            }

            Directory.Move(arguments.InstallDirectory, backup);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateLog.Write(arguments, $"Failed to move the current installation aside: {exception.Message}");
            TryDeleteDirectory(staging);
            return UpdaterExitCode.BackupMoveFailure;
        }

        try
        {
            Directory.Move(staging, arguments.InstallDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateLog.Write(arguments, $"Failed to install the new version: {exception.Message}");
            TryRollBack(arguments, backup);
            TryDeleteDirectory(staging);
            return UpdaterExitCode.InstallMoveFailure;
        }

        if (LaunchApplication(arguments, launcherName))
        {
            TryDeleteDirectory(backup);
            LogApplyCompleted(arguments, stopwatch);
            return UpdaterExitCode.Success;
        }

        UpdateLog.Write(arguments, "The new version did not start; restoring the previous version.");
        return RestorePreviousVersion(arguments, staging, backup)
            ? UpdaterExitCode.PreviousVersionRestored
            : UpdaterExitCode.LauncherStartFailure;
    }

    /// <summary>
    /// 在新版本启动失败后恢复旧版本：先将新版本移至已空闲的暂存目录（若重命名被拒则直接删除），
    /// 再将备份目录移回原安装路径并尽力重新拉起旧版启动器。
    /// 备份目录仅在恢复成功后才移回，因此若此过程出错，旧版本仍会安全保留在备份路径中。
    /// </summary>
    internal static bool RestorePreviousVersion(UpdaterArguments arguments, string staging, string backup)
    {
        try
        {
            if (!Directory.Exists(backup))
            {
                UpdateLog.Write(arguments, "No backup directory exists to restore; keeping the new version in place.");
                return false;
            }

            if (Directory.Exists(arguments.InstallDirectory))
            {
                try
                {
                    Directory.Move(arguments.InstallDirectory, staging);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    UpdateLog.Write(
                        arguments,
                        $"Could not move the new version aside ({exception.Message}); deleting it instead.");
                    Directory.Delete(arguments.InstallDirectory, recursive: true);
                }
            }

            Directory.Move(backup, arguments.InstallDirectory);
            UpdateLog.Write(arguments, "Restored the previous version.");
            TryDeleteDirectory(staging);

            var restoredLauncherName = UpdateApplyPlan.ResolveLauncherExecutableName(
                arguments.InstallDirectory,
                arguments.ExecutableName);
            if (restoredLauncherName is null || !LaunchApplication(arguments, restoredLauncherName))
            {
                UpdateLog.Write(
                    arguments,
                    "The previous version did not start either; start it manually from the installation directory.");
            }

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateLog.Write(
                arguments,
                $"Restoring the previous version failed: {exception.Message}. The backup is kept at '{backup}'.");
            return false;
        }
    }

    /// <summary>
    /// 与开始日志配对的完成日志：若不显式记录完成行，更新助手替换目录并拉起新进程后日志中将无从确认是否成功。
    /// 仅在启动器实际拉起后才写入此日志，避免未拉起却被误判为成功。
    /// </summary>
    private static void LogApplyCompleted(UpdaterArguments arguments, Stopwatch stopwatch) =>
        UpdateLog.Write(
            arguments,
            $"Apply completed (mode={arguments.Mode}, elapsed={stopwatch.Elapsed.TotalSeconds:0.0##}s).");

    private static void TryRollBack(UpdaterArguments arguments, string backup)
    {
        try
        {
            if (Directory.Exists(backup) && !Directory.Exists(arguments.InstallDirectory))
            {
                Directory.Move(backup, arguments.InstallDirectory);
                UpdateLog.Write(arguments, "Rolled back to the previous version.");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateLog.Write(arguments, $"Rollback failed: {exception.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 残留的备份目录无害，可在后续运行时清理。
            Console.Error.WriteLine($"Failed to remove the backup directory '{path}': {exception.Message}");
        }
    }

    /// <summary>
    /// 当安装目录中找不到任何候选启动器可执行文件时生成明确的诊断消息，避免在跨版本重命名场景下静默返回成功。
    /// </summary>
    private static string MissingLauncherMessage(UpdaterArguments arguments) =>
        $"Neither '{arguments.ExecutableName}' nor '{UpdateApplyPlan.LauncherExecutableName}' exists in "
            + $"'{arguments.InstallDirectory}'; the launcher was not started.";

    private static bool LaunchApplication(UpdaterArguments arguments, string executableName)
    {
        var executablePath = UpdateApplyPlan.ExecutablePath(arguments.InstallDirectory, executableName);
        if (!File.Exists(executablePath))
        {
            UpdateLog.Write(arguments, $"The launcher executable was not found after applying: {executablePath}");
            return false;
        }

        UpdateLog.Write(arguments, $"Starting the launcher: {executablePath}");
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = arguments.InstallDirectory,
                UseShellExecute = true
            });
            if (process is null)
            {
                UpdateLog.Write(arguments, $"Failed to relaunch the launcher: Process.Start returned null for '{executablePath}'.");
                return false;
            }

            return true;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            UpdateLog.Write(arguments, $"Failed to relaunch the launcher: {exception.Message}");
            return false;
        }
    }
}
