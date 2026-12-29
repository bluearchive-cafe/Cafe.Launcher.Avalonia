using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class KeyedAsyncLockTests
{
    [Fact]
    public async Task AcquireAsync_WhenSameKeyContends_SerializesCallersAndCleansUpEntry()
    {
        var keyedLock = new KeyedAsyncLock(StringComparer.OrdinalIgnoreCase);
        var secondAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        var maxConcurrent = 0;

        var firstTask = Task.Run(async () =>
        {
            await using var handle = await keyedLock.AcquireAsync("game-path");
            var current = Interlocked.Increment(ref active);
            maxConcurrent = Math.Max(maxConcurrent, current);
            await releaseFirst.Task;
            Interlocked.Decrement(ref active);
        });

        // Wait until first holds the entry.
        while (Volatile.Read(ref active) == 0)
        {
            await Task.Yield();
        }

        var secondTask = Task.Run(async () =>
        {
            await using var handle = await keyedLock.AcquireAsync("GAME-PATH");
            var current = Interlocked.Increment(ref active);
            maxConcurrent = Math.Max(maxConcurrent, current);
            secondAcquired.TrySetResult();
            Interlocked.Decrement(ref active);
        });

        Assert.False(secondAcquired.Task.IsCompleted);
        Assert.Equal(1, keyedLock.ActiveEntryCount);

        releaseFirst.SetResult();
        await Task.WhenAll(firstTask, secondTask);

        Assert.Equal(1, maxConcurrent);
        Assert.Equal(0, keyedLock.ActiveEntryCount);

        // Re-acquiring after cleanup creates a fresh semaphore cleanly.
        await using (await keyedLock.AcquireAsync("game-path"))
        {
            Assert.Equal(1, keyedLock.ActiveEntryCount);
        }

        Assert.Equal(0, keyedLock.ActiveEntryCount);
    }

    [Fact]
    public async Task AcquireAsync_WhenKeysDiffer_AllowsConcurrentHolders()
    {
        var keyedLock = new KeyedAsyncLock(StringComparer.Ordinal);
        await using var first = await keyedLock.AcquireAsync("key-a");
        await using var second = await keyedLock.AcquireAsync("key-b");

        Assert.Equal(2, keyedLock.ActiveEntryCount);
    }

    [Fact]
    public async Task AcquireAsync_WhenWaiterCancels_RollsBackReferenceCountAndDoesNotLeak()
    {
        var keyedLock = new KeyedAsyncLock(StringComparer.Ordinal);
        var holder = await keyedLock.AcquireAsync("shared");
        using var cts = new CancellationTokenSource();

        var waiterTask = keyedLock.AcquireAsync("shared", cts.Token);
        Assert.False(waiterTask.IsCompleted);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiterTask);
        Assert.Equal(1, keyedLock.ActiveEntryCount);

        await holder.DisposeAsync();
        Assert.Equal(0, keyedLock.ActiveEntryCount);
    }

    [Fact]
    public async Task AcquireAsync_WhenTokenAlreadyCanceled_ThrowsAndRemovesEntry()
    {
        var keyedLock = new KeyedAsyncLock(StringComparer.Ordinal);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => keyedLock.AcquireAsync("canceled-key", cts.Token));

        Assert.Equal(0, keyedLock.ActiveEntryCount);
    }
}
