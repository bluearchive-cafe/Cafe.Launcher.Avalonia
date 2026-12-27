using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// Counts <see cref="ILauncherStatusSnapshotService.LoadAsync"/> calls. Returns the supplied
/// snapshot instance when provided; otherwise returns a fresh snapshot on each load.
/// </summary>
internal sealed class CountingCoreService : ILauncherStatusSnapshotService
{
    private readonly LauncherStatusSnapshot? snapshot;
    private int loadCount;

    public CountingCoreService(LauncherStatusSnapshot? snapshot = null)
    {
        this.snapshot = snapshot;
    }

    public int LoadCount => Volatile.Read(ref loadCount);

    public Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref loadCount);
        return Task.FromResult(snapshot ?? new LauncherStatusSnapshot());
    }
}
