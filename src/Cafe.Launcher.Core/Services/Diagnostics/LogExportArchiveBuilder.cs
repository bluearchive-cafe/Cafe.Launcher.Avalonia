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
/// Assembles a diagnostic export ZIP archive (logs, runner output, crash reports, user data,
/// Linux process snapshot, and system-info summary) within a resolved <see cref="ExportWindow"/>.
/// </summary>
internal sealed class LogExportArchiveBuilder
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly LauncherDataRoot dataRoot;
    private readonly ICrashReportLocator? crashReportLocator;
    private readonly IGraphicsInfoProbe? graphicsInfoProbe;
    private readonly IProtonBuildDiscovery? protonBuildDiscovery;
    private readonly LauncherBuildIdentity? buildIdentity;

    internal LogExportArchiveBuilder(
        LauncherDataRoot dataRoot,
        ICrashReportLocator? crashReportLocator,
        IGraphicsInfoProbe? graphicsInfoProbe,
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

        // Optional: the most recent launch's captured runner stdout/stderr (bounded, overwritten
        // per launch). A missing file is normal — no Wine/UMU launch has happened yet.
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.RunnerOutputPath,
            LauncherPaths.RunnerOutputFileName,
            manifest,
            cancellationToken);

        // Optional: the most recent compatibility-prefix environment precheck report.
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.CompatibilityEnvironmentPath,
            LauncherPaths.CompatibilityEnvironmentFileName,
            manifest,
            cancellationToken);

        // Optional: the compatibility prefix metadata of the most recent launch.
        TryCopyOptionalFileToZip(
            zip,
            dataRoot.PrefixMetadataPath,
            LauncherPaths.PrefixMetadataFileName,
            manifest,
            cancellationToken);

        if (options.IncludeCrashReports && crashReportLocator is not null)
            AddCrashReports(zip, crashReportLocator.GetCrashReportDirectories(dataRoot.Root), manifest, cancellationToken);

        if (options.IncludeUserData)
            AddUserData(zip, manifest, cancellationToken);

        // Linux-only sampling artifact for the Wine/UMU investigation (P0-A evidence, P0-B samples):
        // a bounded, game-runner-filtered /proc snapshot. Other platforms have no /proc to read.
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
    /// Enumerates the lines of every entry inside the window, keeping continuation lines with their
    /// entry. The file is streamed rather than buffered, so callers that stop early (the dialog's
    /// range probe asks for the first hit only) never read past the answer. Shared by the export
    /// filter and the probe so the two cannot disagree about what a window holds.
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
                // The dialog promises the log file is always part of the export, so the current
                // log is written even when the window holds nothing: an empty file tells the
                // reader the range was empty, while a missing one reads as "this package has no
                // logs at all". Rotated files stay out when they contribute nothing.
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
            // The current log is the export's reason to exist; a rotated one is not.
            if (required)
                throw;

            manifest.Skipped.Add(new SkippedItem(entryName, exception));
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
                manifest.Skipped.Add(new SkippedItem("crash-reports/", exception));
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
                    $"crash-reports/{Path.GetFileName(file)}",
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
        string[] userDataPaths =
        [
            dataRoot.SettingsPath,
            dataRoot.DownloadStatePath,
            dataRoot.NoticeStatePath
        ];

        foreach (var filePath in userDataPaths)
        {
            TryCopyOptionalFileToZip(
                zip,
                filePath,
                $"user-data/{Path.GetFileName(filePath)}",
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
            // Optional items never fail the export.
            manifest.Skipped.Add(new SkippedItem(entryName, exception));
        }
    }

    private static void CopyFileToZip(
        ZipArchive zip,
        string filePath,
        string entryName,
        CancellationToken cancellationToken)
    {
        // The source is opened before the entry is created: CreateEntry registers the entry in
        // the archive right away, so a failed open would otherwise leave an empty file behind
        // that still looks like the artifact it was meant to be.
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
