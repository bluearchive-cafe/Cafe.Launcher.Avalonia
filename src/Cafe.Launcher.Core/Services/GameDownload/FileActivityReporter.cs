using System;
using Cafe.Launcher.Core.Models;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>Serializes bounded-rate, immutable file activity snapshots across concurrent workers.</summary>
internal sealed class FileActivityReporter(GameOperationKind kind, GameOperationStage stage,
    int totalFiles, Action<GameOperationProgress> sink)
{
    private readonly object sync = new();
    // 保留每文件上次观测的 (Bytes, Total, Verifying)：仅用于去重重复采样以推进 ActivitySequence
    // 及判断 HasVerifyingFiles，不对外暴露文件级列表。
    private readonly Dictionary<string, ObservedFileState> observedFiles = new(StringComparer.Ordinal);
    private long sequence;
    private long lastReport;
    private int completed;

    private readonly record struct ObservedFileState(long Bytes, long Total, bool Verifying);

    /// <summary>Records measured bytes; publishing is independently rate-limited.</summary>
    public void Update(string path, long bytes, long total, bool verifying, bool emit = true)
    {
        lock (sync)
        {
            var next = new ObservedFileState(Math.Clamp(bytes, 0, Math.Max(0, total)), total, verifying);
            if (!observedFiles.TryGetValue(path, out var previous) || previous != next) sequence++;
            observedFiles[path] = next;
            if (emit) Publish();
        }
    }

    /// <summary>Observes actual reads, retaining sub-percent progress in large files.</summary>
    public Action<long, long> ReadProgress(string path) => (bytes, total) => Update(path, bytes, total, verifying: true);

    /// <summary>Finishes one processed file, including a missing or rejected file.</summary>
    public void Complete(string path)
    {
        lock (sync)
        {
            observedFiles.Remove(path);
            completed++;
            sequence++;
            Publish(force: completed == totalFiles);
        }
    }

    /// <summary>Copies an immutable activity snapshot into an operation's metric report.</summary>
    public void Enrich(GameOperationProgress progress)
    {
        lock (sync)
        {
            progress.ProcessedFileCount = completed;
            progress.TotalFileCount = totalFiles;
            progress.HasVerifyingFiles = observedFiles.Values.Any(file => file.Verifying);
            progress.ActivitySequence = sequence;
        }
    }

    private void Publish(bool force = false)
    {
        var now = Stopwatch.GetTimestamp();
        if (!force && lastReport != 0 && Stopwatch.GetElapsedTime(lastReport, now) < TimeSpan.FromMilliseconds(100)) return;
        lastReport = now;
        var progress = GameOperationProgressFactory.CreateProgress(kind, stage, StageProgressReporter.Percent(completed, totalFiles));
        Enrich(progress);
        sink(progress);
    }
}
