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
}
