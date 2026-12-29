using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// Coordinates diagnostic log export: resolves active and rotated log files, checks whether a
/// time window contains entries, and writes atomic ZIP archives via <see cref="LogExportArchiveBuilder"/>.
/// </summary>
public sealed class LogExportService
{
    /// <summary>
    /// Log title of every diagnostic the log export feature writes, shared with the export
    /// dialog so both halves of the feature tag their entries identically.
    /// </summary>
    public const string LogTitle = "LogExport";

    private readonly ILauncherDiagnostics diagnostics;
    private readonly LauncherDataRoot dataRoot;
    private readonly LogExportArchiveBuilder archiveBuilder;

    /// <summary>Default directory offered to the user when exporting logs.</summary>
    public string DefaultExportDirectory => dataRoot.LogExportDirectory;

    internal LogExportService(
        ILauncherDiagnostics diagnostics,
        LauncherDataRoot dataRoot,
        ICrashReportLocator? crashReportLocator = null,
        GraphicsInfoProbe? graphicsInfoProbe = null,
        IProtonBuildDiscovery? protonBuildDiscovery = null,
        LauncherBuildIdentity? buildIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.diagnostics = diagnostics;
        this.dataRoot = dataRoot;
        archiveBuilder = new LogExportArchiveBuilder(
            dataRoot,
            crashReportLocator,
            graphicsInfoProbe,
            protonBuildDiscovery,
            buildIdentity);
    }

    /// <inheritdoc />
    public async Task<string> ExportAsync(
        string destinationDirectory,
        LogExportOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        Directory.CreateDirectory(destinationDirectory);
        var zipPath = CreateAvailableZipPath(destinationDirectory);
        var partialPath = $"{zipPath}.{Guid.NewGuid():N}.partial";
        LogExportArchiveBuilder.ExportManifest manifest;
        try
        {
            manifest = await Task.Run(
                () => archiveBuilder.CreateZip(partialPath, LogFiles(), options, ct),
                ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(partialPath, zipPath);
        }
        catch
        {
            // Preserve the original export failure. The partial suffix makes any cleanup failure
            // distinguishable from a completed diagnostic archive.
            FileCleanup.TryDelete(partialPath);
            throw;
        }

        // Reported once the archive is closed: the manifest lists what was skipped so whoever
        // opens the ZIP can see the omission, and the log keeps the reason behind it.
        foreach (var skip in manifest.Skipped)
        {
            await diagnostics.WarningAsync(
                LogTitle,
                $"Skipped {skip.EntryName}: {skip.Failure.Message}",
                CancellationToken.None).ConfigureAwait(false);
        }

        return zipPath;
    }

    /// <inheritdoc />
    public async Task<bool> HasLogEntriesAsync(
        LogExportOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var window = options.ResolveWindow(DateTimeOffset.Now);
        return await Task.Run(
            () => ExistingLogFilesNewestFirst().Any(logPath => ContainsAnyEntry(logPath, window, ct)),
            ct).ConfigureAwait(false);
    }

    private static string CreateAvailableZipPath(string destinationDirectory)
    {
        var timestamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var zipPath = Path.Combine(destinationDirectory, $"CafeLauncher_Logs_{timestamp}.zip");
        for (var suffix = 2; File.Exists(zipPath); suffix++)
        {
            zipPath = Path.Combine(
                destinationDirectory,
                $"CafeLauncher_Logs_{timestamp}_{suffix}.zip");
        }

        return zipPath;
    }

    private static bool ContainsAnyEntry(
        string filePath,
        ExportWindow window,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            return false;

        try
        {
            return LogExportArchiveBuilder.ReadLinesInWindow(filePath, window, cancellationToken).Any();
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // Unreadable means "nothing to show" as far as the hint is concerned; the export
            // itself is where the failure gets reported.
            return false;
        }
    }

    /// <summary>
    /// 当前正在写入的那个日志文件（必带），加上磁盘上现存的轮转兄弟文件（可选）。
    /// 日志按大小轮转后基名 <c>unified.log</c> 不再被创建，因此「哪一个是当前文件」必须解析，
    /// 否则导出要么打出一个不存在的基名，要么把轮转文件误判成可选而漏掉正在写的那一份。
    /// </summary>
    private IEnumerable<(string FilePath, string EntryName, bool Required)> LogFiles()
    {
        var activePath = UnifiedLogger.ResolveActiveLogFile(diagnostics.LogFilePath);
        if (activePath is null)
        {
            // 一份日志都没有：这条一直是有意义的不变量（导出包必须带日志，否则对诊断没用），
            // 因此仍然抛而不是产出一个空包。
            throw new FileNotFoundException(
                "The current unified log file was not found.",
                diagnostics.LogFilePath);
        }

        // 包内名固定为 unified.log：读者在导出包里找的是这一份「当前日志」。解析出的是轮转后正在写
        // 的那份（序号最大的兄弟文件），因此包里的 unified.log 才是用户刚看到的内容。
        yield return (activePath, LauncherPaths.UnifiedLogFileName, true);

        foreach (var logFilePath in ExistingLogFilesNewestFirst())
        {
            // 正在写的那份已经作为 unified.log 进包；其余代次沿用磁盘上的文件名。
            if (string.Equals(logFilePath, activePath, StringComparison.Ordinal))
            {
                continue;
            }

            yield return (logFilePath, RotatedEntryName(logFilePath), false);
        }
    }

    /// <summary>
    /// 非当前文件在包内的名字。磁盘上的基名（第 0 代）本身也叫 <c>unified.log</c>，而这个名字已经
    /// 留给当前日志；两代内容同名进包，读包的人就分不清哪份是「现在的」，所以旧基名按序号改叫
    /// <c>unified_000.log</c>，与 Serilog 的 <c>unified_001.log</c> 系列接上。
    /// </summary>
    private string RotatedEntryName(string logFilePath) =>
        string.Equals(logFilePath, diagnostics.LogFilePath, StringComparison.Ordinal)
            ? Path.GetFileNameWithoutExtension(logFilePath) + "_000" + Path.GetExtension(logFilePath)
            : Path.GetFileName(logFilePath);

    /// <summary>
    /// 磁盘上现存的日志文件（基名与轮转兄弟文件），最新写入的排在前面。不抛异常：问「有没有日志」
    /// 的调用点（导出对话框的提示行）必须能在没有任何日志时直接得到空集合。
    /// </summary>
    private IReadOnlyList<string> ExistingLogFilesNewestFirst() =>
        UnifiedLogger.ExistingLogFiles(diagnostics.LogFilePath)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ThenByDescending(path => path, StringComparer.Ordinal)
            .ToArray();
}
