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
    public async Task ReadAsync_WithExpiredIntervals_PrunesAndPersistsTrimmedIntervals()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var cutoff = PlayInterval.Timestamp(now.Date.AddDays(-29));
        await AtomicJsonFileStore.WriteAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 3600,
            Sessions = 2,
            Intervals = [new(cutoff - 600, cutoff), new(cutoff - 60, cutoff + 120), new(cutoff + 300, cutoff + 300)]
        }, CoreStrictStorageJsonContext.Default.ActivityData);
        var store = new ActivityStore(dir.DataRoot);

        var data = await store.ReadAsync(now);

        Assert.NotNull(data);
        Assert.Equal(3600, data.Seconds);
        Assert.Equal(2, data.Sessions);
        Assert.Equal(new PlayInterval(cutoff, cutoff + 120), Assert.Single(data.Intervals));
        var persisted = await AtomicJsonFileStore.ReadAsync(dir.DataRoot.ActivityPath, CoreStrictStorageJsonContext.Default.ActivityData);
        Assert.Equal(new PlayInterval(cutoff, cutoff + 120), Assert.Single(persisted!.Intervals));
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
        await File.WriteAllTextAsync(dir.DataRoot.ActivityPath, "{corrupt");

        Assert.Null(await store.ReadAsync(now));
        Assert.Equal("{corrupt", await File.ReadAllTextAsync(dir.DataRoot.ActivityPath));

        var reset = await store.ResetAsync(now);
        Assert.NotNull(reset);
        Assert.Equal(0, reset.Seconds);
        Assert.Empty(reset.Recent);
    }
}
