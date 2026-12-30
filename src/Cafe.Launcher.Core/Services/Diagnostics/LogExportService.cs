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
/// 协调诊断日志导出：解析当前及轮转日志文件、检查指定时间窗口是否存在日志条目，
/// 并通过 <see cref="LogExportArchiveBuilder"/> 原子写出 ZIP 归档。
/// </summary>
public sealed class LogExportService
{
    /// <summary>
    /// 日志导出功能写入的所有诊断记录共用的日志标题，与导出对话框共享以保证标签一致。
    /// </summary>
    public const string LogTitle = "LogExport";

    private readonly ILauncherDiagnostics diagnostics;
    private readonly LauncherDataRoot dataRoot;
    private readonly LogExportArchiveBuilder archiveBuilder;

    /// <summary>导出日志时默认提供给用户的目标目录。</summary>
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

    /// <summary>按指定选项将诊断日志打包为 ZIP 文件并原子落盘，返回最终归档路径。</summary>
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
            // 保留原始导出异常。使用 .partial 后缀可确保即使清理失败，也不会被误认为完整的诊断压缩包。
            FileCleanup.TryDelete(partialPath);
            throw;
        }

        // 归档关闭后再记录跳过项：manifest 会把漏项写入压缩包内的系统信息，同时在日志中保留具体原因。
        foreach (var skip in manifest.Skipped)
        {
            await diagnostics.WarningAsync(
                LogTitle,
                $"Skipped {skip.EntryName}: {skip.Failure.Message}",
                CancellationToken.None).ConfigureAwait(false);
        }

        return zipPath;
    }

    /// <summary>检查当前及轮转日志文件中是否存在落在指定导出时间窗口内的日志条目。</summary>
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
        var timestamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var zipPath = Path.Combine(destinationDirectory, $"cafe-launcher-logs-{timestamp}.zip");
        for (var suffix = 2; File.Exists(zipPath); suffix++)
        {
            zipPath = Path.Combine(
                destinationDirectory,
                $"cafe-launcher-logs-{timestamp}-{suffix}.zip");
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
            // 文件不可读时在界面提示上按“无条目”处理；真正执行导出时再上报读取失败。
            return false;
        }
    }

    /// <summary>
    /// 当前正在写入的日志文件（必带），加上磁盘上现存的轮转兄弟文件（可选）。
    /// 日志按大小轮转后基名文件不再被创建，因此必须先解析“当前活动文件”，
    /// 否则导出可能指向不存在的基名，或把轮转文件误判为可选而漏掉正在写入的那一份。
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

        // 包内名固定为 logs/launcher.log：读者在导出包里找的是这一份「当前日志」。
        yield return (activePath, $"{LauncherDataRoot.LogsFolderName}/{LauncherPaths.UnifiedLogFileName}", true);

        foreach (var logFilePath in ExistingLogFilesNewestFirst())
        {
            // 正在写的那份已经作为 logs/launcher.log 进包；其余代次沿用磁盘上的文件名。
            if (string.Equals(logFilePath, activePath, StringComparison.Ordinal))
            {
                continue;
            }

            yield return (logFilePath, $"{LauncherDataRoot.LogsFolderName}/{RotatedEntryName(logFilePath)}", false);
        }
    }

    /// <summary>
    /// 非当前文件在包内的名称。磁盘上的基名（第 0 代）与留给当前日志的包内名相同，
    /// 为避免两代内容同名混淆，旧基名补充 <c>_000</c> 序号后缀，与 Serilog 的 <c>_001</c> 系列衔接。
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
