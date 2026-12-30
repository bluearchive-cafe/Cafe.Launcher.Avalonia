using System.Globalization;
using System.Text.Json.Nodes;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class ActivityStoreTests
{
    [Fact]
    public async Task ReadAsync_WhenFileMissing_ReturnsEmptyWithoutCreatingFile()
    {
        using var dir = TestDirectory.Create();
        var store = new ActivityStore(dir.DataRoot);

        var data = await store.ReadAsync(new DateTime(2026, 12, 26, 12, 0, 0));

        Assert.NotNull(data);
        Assert.Equal(0, data.Seconds);
        Assert.Equal(0, data.Sessions);
        Assert.Empty(data.Intervals);
        Assert.Empty(data.Recent);
        Assert.False(File.Exists(dir.DataRoot.ActivityPath));
    }

    [Fact]
    public async Task ReadAsync_WithExpiredIntervals_PrunesAndPersistsTrimmedIntervalsInUnifiedSchema()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var cutoff = PlayInterval.Timestamp(now.Date.AddDays(-29));
        var seed = new ActivityStore.ActivityDocument(
            ActivityStore.ActivityDocument.CurrentSchemaVersion,
            3600,
            2,
            [
                new(IsoUtc(cutoff - 600), IsoUtc(cutoff)),
                new(IsoUtc(cutoff - 60), IsoUtc(cutoff + 120)),
                new(IsoUtc(cutoff + 300), IsoUtc(cutoff + 300))
            ],
            []);
        await AtomicJsonFileStore.WriteAsync(
            dir.DataRoot.ActivityPath,
            seed,
            CoreStrictStorageJsonContext.Default.ActivityDocument);
        var store = new ActivityStore(dir.DataRoot);

        var data = await store.ReadAsync(now);

        Assert.NotNull(data);
        Assert.Equal(3600, data.Seconds);
        Assert.Equal(2, data.Sessions);
        Assert.Equal(new PlayInterval(cutoff, cutoff + 120), Assert.Single(data.Intervals));

        var raw = JsonNode.Parse(await File.ReadAllTextAsync(dir.DataRoot.ActivityPath))!.AsObject();
        Assert.Equal(1, raw["schemaVersion"]!.GetValue<int>());
        var persistedInterval = Assert.Single(raw["intervals"]!.AsArray())!.AsObject();
        Assert.Equal(IsoUtc(cutoff), persistedInterval["start"]!.GetValue<string>());
        Assert.Equal(IsoUtc(cutoff + 120), persistedInterval["end"]!.GetValue<string>());
    }

    [Fact]
    public async Task UpdateAsync_WhenCalledConcurrently_SerializesAllMutations()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var store = new ActivityStore(dir.DataRoot);

        var tasks = Enumerable.Range(0, 10)
            .Select(_ => store.UpdateAsync(now, data => data with
            {
                Seconds = data.Seconds + 60,
                Sessions = data.Sessions + 1
            }))
            .ToArray();
        await Task.WhenAll(tasks);
        await store.FlushAsync();

        var saved = await store.ReadAsync(now);
        Assert.NotNull(saved);
        Assert.Equal(600, saved.Seconds);
        Assert.Equal(10, saved.Sessions);
    }

    [Fact]
    public async Task Enqueue_WhenPredecessorFaultsOrCancels_DoesNotPoisonLaterOperations()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var store = new ActivityStore(dir.DataRoot);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.UpdateAsync(now, _ => throw new InvalidOperationException("boom")));

        Assert.NotNull(await store.ReadAsync(now));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.UpdateAsync(now, _ => throw new OperationCanceledException("cancelled")));

        var updated = await store.UpdateAsync(now, data => data with { Seconds = data.Seconds + 60 });
        Assert.NotNull(updated);
        Assert.Equal(60, updated.Seconds);

        var reset = await store.ResetAsync(now);
        Assert.NotNull(reset);
        Assert.Equal(0, reset.Seconds);
        await store.FlushAsync();
    }

    [Fact]
    public async Task ReadAndReset_WithCorruptFile_ReturnsNullUntilReset()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var store = new ActivityStore(dir.DataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(dir.DataRoot.ActivityPath)!);
        await File.WriteAllTextAsync(dir.DataRoot.ActivityPath, "{corrupt");

        Assert.Null(await store.ReadAsync(now));
        Assert.Equal("{corrupt", await File.ReadAllTextAsync(dir.DataRoot.ActivityPath));

        var reset = await store.ResetAsync(now);
        Assert.NotNull(reset);
        Assert.Equal(0, reset.Seconds);
        Assert.Empty(reset.Recent);
    }

    [Fact]
    public async Task ReadAsync_WhenSchemaVersionUnsupported_ReturnsNullWithoutOverwriting()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        const string FutureJson = """{"schemaVersion":2,"seconds":600,"sessions":1,"intervals":[],"recent":[]}""";
        Directory.CreateDirectory(Path.GetDirectoryName(dir.DataRoot.ActivityPath)!);
        await File.WriteAllTextAsync(dir.DataRoot.ActivityPath, FutureJson);
        var store = new ActivityStore(dir.DataRoot);

        Assert.Null(await store.ReadAsync(now));
        Assert.Equal(FutureJson, await File.ReadAllTextAsync(dir.DataRoot.ActivityPath));
    }

    private static string IsoUtc(long unixSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
