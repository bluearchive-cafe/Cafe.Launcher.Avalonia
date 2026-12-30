using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 在已解析的 <see cref="ExportWindow"/> 范围内组装诊断导出 ZIP 压缩包
/// （包含日志、运行器输出、崩溃报告、用户数据、Linux 进程快照及系统信息摘要）。
/// </summary>
internal sealed class LogExportArchiveBuilder
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly LauncherDataRoot dataRoot;
    private readonly ICrashReportLocator? crashReportLocator;
    private readonly GraphicsInfoProbe? graphicsInfoProbe;
    private readonly IProtonBuildDiscovery? protonBuildDiscovery;
    private readonly LauncherBuildIdentity? buildIdentity;

    internal LogExportArchiveBuilder(
        LauncherDataRoot dataRoot,
        ICrashReportLocator? crashReportLocator,
        GraphicsInfoProbe? graphicsInfoProbe,
        IProtonBuildDiscovery? protonBuildDiscovery,
        LauncherBuildIdentity? buildIdentity)
    {
        this.dataRoot = dataRoot;
        this.crashReportLocator = crashReportLocator;
        this.graphicsInfoProbe = graphicsInfoProbe;
        this.protonBuildDiscovery = protonBuildDiscovery;
        this.buildIdentity = buildIdentity;
    }

    internal ExportManifest CreateZip(
        string zipPath,
        IEnumerable<(string FilePath, string EntryName, bool Required)> logFiles,
        LogExportOptions options,
        CancellationToken cancellationToken)
    {
        var manifest = new ExportManifest(options.ResolveWindow(DateTimeOffset.Now));

        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        foreach (var log in logFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddLogFile(zip, log.FilePath, log.EntryName, log.Required, manifest, cancellationToken);
        }

        // 可选：最近一次启动捕获的运行器 stdout/stderr（有大小上限，每次启动覆盖）。
        // 文件不存在属于正常情况，表示尚未执行过 Wine/UMU 启动。
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.RunnerOutputPath,
            $"{LauncherDataRoot.LogsFolderName}/{LauncherPaths.RunnerOutputFileName}",
            manifest,
            cancellationToken);

        // 可选：最近一次独立自更新辅助程序的日志（按所选时间窗口过滤）。
        AddTimestampedLogFile(
            zip,
            dataRoot.UpdateApplyLogPath,
            $"{LauncherDataRoot.LogsFolderName}/{LauncherPaths.UpdateApplyLogFileName}",
            manifest,
            cancellationToken);

        // 可选：最近一次兼容前缀环境预检报告。
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.CompatibilityEnvironmentPath,
            $"{LauncherDataRoot.DiagnosticsFolderName}/{LauncherPaths.CompatibilityEnvironmentFileName}",
            manifest,
            cancellationToken);

        // 可选：最近一次启动的兼容前缀元数据。
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.PrefixMetadataPath,
            $"{LauncherDataRoot.DiagnosticsFolderName}/{LauncherPaths.PrefixMetadataFileName}",
            manifest,
            cancellationToken);

        if (options.IncludeCrashReports && crashReportLocator is not null)
            AddCrashReports(zip, crashReportLocator.GetCrashReportDirectories(dataRoot.Root), manifest, cancellationToken);

        if (options.IncludeUserData)
            AddUserData(zip, manifest, cancellationToken);

        // 仅 Linux 采集：用于排查 Wine/UMU 启动问题的受限 /proc 进程快照（仅保留游戏运行器相关进程）。
        // 其他平台不存在 /proc 文件系统。
        if (OperatingSystem.IsLinux())
        {
            AddGeneratedEntry(
                zip,
                LinuxProcessSnapshot.EntryName,
                () => LinuxProcessSnapshot.Collect(cancellationToken),
                manifest);
        }

        cancellationToken.ThrowIfCancellationRequested();
        LogExportSystemInfoWriter.Write(
            zip,
            options,
            manifest,
            buildIdentity,
            graphicsInfoProbe?.Probe(),
            protonBuildDiscovery?.Discover(),
            LinuxProcessScanner.TryReadRunningProtonBuild());
        return manifest;
    }

    /// <summary>
    /// 流式枚举落在指定时间窗口内的所有日志条目行，并保留每个条目的续行。
    /// 采用流式读取而非整文件缓冲，因此提前终止的调用方（如对话框探测范围内是否有日志）
    /// 无需扫描剩余内容。导出过滤器与范围探测共用此方法，确保窗口判定完全一致。
    /// </summary>
    internal static IEnumerable<string> ReadLinesInWindow(
        string filePath,
        ExportWindow window,
        CancellationToken cancellationToken)
    {
        using var source = OpenSharedRead(filePath);
        using var reader = new StreamReader(source, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        foreach (var record in LogEntryReader.Read(ReadLines(reader, cancellationToken)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!window.Contains(record.Timestamp))
                continue;

            foreach (var line in record.Lines)
                yield return line;
        }
    }

    private static IEnumerable<string> ReadLines(
        StreamReader reader,
        CancellationToken cancellationToken)
    {
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return line;
        }
    }

    private static void AddGeneratedEntry(
        ZipArchive zip,
        string entryName,
        Func<string> contentFactory,
        ExportManifest manifest)
    {
        try
        {
            var content = contentFactory();
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream, Utf8NoBom);
            writer.Write(content);
            manifest.Entries.Add(entryName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            manifest.Skipped.Add(new SkippedItem(entryName, exception));
        }
    }

    private static void AddLogFile(
        ZipArchive zip,
        string filePath,
        string entryName,
        bool required,
        ExportManifest manifest,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            if (required)
                throw new FileNotFoundException("The current unified log file was not found.", filePath);
            return;
        }

        try
        {
            if (manifest.Window.IsUnbounded)
            {
                CopyFileToZip(zip, filePath, entryName, cancellationToken);
            }
            else
            {
                var keptLines = ReadLinesInWindow(filePath, manifest.Window, cancellationToken).ToList();
                // 导出界面承诺压缩包必定包含当前日志文件，因此即使窗口内无匹配条目也会写入空文件：
                // 空文件明确表示该时间范围无日志，而缺失文件容易被误解为导出包未收集日志。
                // 轮转旧文件若无匹配条目则直接跳过。
                if (keptLines.Count == 0 && !required)
                    return;

                WriteLinesToZip(zip, entryName, keptLines, cancellationToken);
            }

            manifest.Entries.Add(entryName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 当前日志是导出的核心必需项，失败需上抛；轮转旧文件失败则记入跳过清单。
            if (required)
                throw;

            manifest.Skipped.Add(new SkippedItem(entryName, exception));
        }
    }

    private static void AddTimestampedLogFile(
        ZipArchive zip,
        string filePath,
        string entryName,
        ExportManifest manifest,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            return;

        try
        {
            if (manifest.Window.IsUnbounded)
            {
                CopyFileToZip(zip, filePath, entryName, cancellationToken);
            }
            else
            {
                var keptLines = ReadTimestampedLinesInWindow(filePath, manifest.Window, cancellationToken).ToList();
                if (keptLines.Count == 0)
                    return;

                WriteLinesToZip(zip, entryName, keptLines, cancellationToken);
            }

            manifest.Entries.Add(entryName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            manifest.Skipped.Add(new SkippedItem(entryName, exception));
        }
    }

    private static IEnumerable<string> ReadTimestampedLinesInWindow(
        string filePath,
        ExportWindow window,
        CancellationToken cancellationToken)
    {
        using var source = OpenSharedRead(filePath);
        using var reader = new StreamReader(source, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        var keepCurrent = false;
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var spaceIndex = line.IndexOf(' ');
            if (spaceIndex > 0 && LogEntryReader.TryParseTimestamp(line[..spaceIndex], out var timestamp))
            {
                keepCurrent = window.Contains(timestamp);
            }

            if (keepCurrent)
                yield return line;
        }
    }

    private static void WriteLinesToZip(
        ZipArchive zip,
        string entryName,
        IEnumerable<string> lines,
        CancellationToken cancellationToken)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var destination = entry.Open();
        using var writer = new StreamWriter(destination, Utf8NoBom);
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteLine(line);
        }
    }

    private static void AddCrashReports(
        ZipArchive zip,
        IEnumerable<string> crashReportDirectories,
        ExportManifest manifest,
        CancellationToken cancellationToken)
    {
        foreach (var directory in crashReportDirectories)
        {
            if (!Directory.Exists(directory))
                continue;

            string[] files;
            try
            {
                files = Directory.EnumerateFiles(directory)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
            }
            catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
            {
                manifest.Skipped.Add(new SkippedItem($"{LauncherDataRoot.DiagnosticsFolderName}/{LauncherDataRoot.CrashReportsFolderName}/", exception));
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!manifest.Window.ContainsFileWrittenAt(File.GetLastWriteTimeUtc(file)))
                    continue;

                TryCopyOptionalFileToZip(
                    zip,
                    file,
                    $"{LauncherDataRoot.DiagnosticsFolderName}/{LauncherDataRoot.CrashReportsFolderName}/{Path.GetFileName(file)}",
                    manifest,
                    cancellationToken);
            }
        }
    }

    private void AddUserData(
        ZipArchive zip,
        ExportManifest manifest,
        CancellationToken cancellationToken)
    {
        var gamePrefix = $"user-data/{LauncherDataRoot.GamesFolderName}/{dataRoot.GameId}";
        (string FilePath, string EntryName)[] userDataEntries =
        [
            (dataRoot.SettingsPath, $"user-data/{LauncherPaths.LauncherSettingsFileName}"),
            (dataRoot.GameSettingsPath, $"{gamePrefix}/{LauncherPaths.LauncherSettingsFileName}"),
            (dataRoot.DownloadStatePath, $"{gamePrefix}/{LauncherPaths.DownloadStateFileName}"),
            (dataRoot.NoticeStatePath, $"{gamePrefix}/{LauncherPaths.NoticeStateFileName}")
        ];

        foreach (var (filePath, entryName) in userDataEntries)
        {
            TryCopyOptionalFileToZip(
                zip,
                filePath,
                entryName,
                manifest,
                cancellationToken);
        }
    }

    private static void TryCopyOptionalFileToZip(
        ZipArchive zip,
        string filePath,
        string entryName,
        ExportManifest manifest,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            return;

        try
        {
            CopyFileToZip(zip, filePath, entryName, cancellationToken);
            manifest.Entries.Add(entryName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // 可选文件读取失败不影响整体导出，记录到跳过清单即可。
            manifest.Skipped.Add(new SkippedItem(entryName, exception));
        }
    }

    private static void CopyFileToZip(
        ZipArchive zip,
        string filePath,
        string entryName,
        CancellationToken cancellationToken)
    {
        // 先打开源文件再创建 ZIP 条目：CreateEntry 会立即在归档中注册条目，
        // 若后续打开源文件失败则会留下一个空条目，容易误导排查者。
        using var source = OpenSharedRead(filePath);
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var destination = entry.Open();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
        }
    }

    private static FileStream OpenSharedRead(string filePath) => new(
        filePath,
        FileMode.Open,
        FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete);

    internal sealed class ExportManifest(ExportWindow window)
    {
        public ExportWindow Window { get; } = window;
        public List<string> Entries { get; } = [];
        public List<SkippedItem> Skipped { get; } = [];
    }

    internal sealed record SkippedItem(string EntryName, Exception Failure);
}
