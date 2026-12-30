using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameDownload;
namespace Cafe.Launcher.Tests;

public sealed class FileActivityReporterTests
{
    [Fact]
    public void Enrich_TracksConcurrentChecksWithoutCountingRepeatedSamplesAsActivity()
    {
        var reporter = new FileActivityReporter(GameOperationKind.Download, GameOperationStage.Downloading, 2, _ => { });
        var metrics = new GameOperationProgress();
        reporter.Update("first", 10, 100, true);
        reporter.Update("second", 10, 100, false);
        reporter.Enrich(metrics);
        Assert.True(metrics.HasVerifyingFiles);
        var sequence = metrics.ActivitySequence;
        reporter.Update("second", 10, 100, false);
        reporter.Enrich(metrics);
        Assert.Equal(sequence, metrics.ActivitySequence);
        reporter.Update("second", 11, 100, false);
        reporter.Enrich(metrics);
        Assert.True(metrics.ActivitySequence > sequence);
        reporter.Complete("first");
        reporter.Enrich(metrics);
        Assert.False(metrics.HasVerifyingFiles);
    }

    [Fact]
    public void ConcurrentCompletions_PreserveFinalCountsAndImmutableEarlierSnapshots()
    {
        var snapshots = new List<GameOperationProgress>();
        var reporter = new FileActivityReporter(GameOperationKind.Repair, GameOperationStage.FileCheck, 100, snapshots.Add);
        reporter.Update("large.bundle", 10, 100, true);
        var earlier = snapshots[0];
        Parallel.For(0, 99, i => reporter.Complete(i + ".bundle"));
        reporter.Update("large.bundle", 50, 100, true, emit: false);
        reporter.Complete("large.bundle");
        var final = snapshots[^1];
        Assert.Equal(100, final.ProcessedFileCount);
        Assert.Equal(100, final.TotalFileCount);
        Assert.Equal(100, final.Progress);
        Assert.False(final.HasVerifyingFiles);
        Assert.True(earlier.HasVerifyingFiles);
        Assert.True(final.ActivitySequence > earlier.ActivitySequence);
    }

    [Fact]
    public void Sink_ReentrantComplete_DoesNotReenterCallbackOrDeadlock()
    {
        var processed = new List<int>();
        var depth = 0;
        var maxDepth = 0;
        FileActivityReporter? reporter = null;
        reporter = new FileActivityReporter(GameOperationKind.Download, GameOperationStage.FileCheck, 1, progress =>
        {
            depth++;
            maxDepth = Math.Max(maxDepth, depth);
            processed.Add(progress.ProcessedFileCount);
            if (progress.ProcessedFileCount == 0)
            {
                reporter!.Complete("first.bundle");
            }

            depth--;
        });

        reporter.Update("first.bundle", 10, 100, true);

        Assert.Equal([0, 1], processed);
        Assert.Equal(1, maxDepth);
    }

    [Fact]
    public void Sink_ConcurrentUpdates_RunsSeriallyInNonDecreasingSequenceOrder()
    {
        var sync = new object();
        var sequences = new List<long>();
        var activeSinks = 0;
        var maxConcurrentSinks = 0;
        var reporter = new FileActivityReporter(GameOperationKind.Download, GameOperationStage.FileCheck, 200, progress =>
        {
            var active = Interlocked.Increment(ref activeSinks);
            lock (sync) maxConcurrentSinks = Math.Max(maxConcurrentSinks, active);
            Thread.SpinWait(200);
            lock (sync)
            {
                sequences.Add(progress.ActivitySequence);
            }

            Interlocked.Decrement(ref activeSinks);
        });

        Parallel.For(0, 200, i => reporter.Complete(i.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal(1, maxConcurrentSinks);
        Assert.True(sequences.Count > 1);
        Assert.Equal(sequences.Order(), sequences);
    }
}
