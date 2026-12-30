using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// 统计 <see cref="ILauncherStatusSnapshotService.LoadAsync"/> 调用次数，并将快照创建委托给
/// 固定快照、回调或按顺序编排的快照/异常脚本。
/// </summary>
internal sealed class CountingCoreService : ILauncherStatusSnapshotService
{
    private readonly Func<int, CancellationToken, Task<LauncherStatusSnapshot>> loader;
    private int loadCount;

    public CountingCoreService(LauncherStatusSnapshot? snapshot = null)
        : this((_, _) => Task.FromResult(snapshot ?? new LauncherStatusSnapshot()))
    {
    }

    public CountingCoreService(Func<CancellationToken, Task<LauncherStatusSnapshot>> loader)
        : this((_, ct) => loader(ct))
    {
    }

    public CountingCoreService(Func<int, CancellationToken, Task<LauncherStatusSnapshot>> loader)
    {
        this.loader = loader;
    }

    public static CountingCoreService Throwing(Exception exception) =>
        new((_, _) => throw exception);

    public static CountingCoreService Scripted(params object[] script) =>
        new((call, _) =>
        {
            var step = script[Math.Min(call - 1, script.Length - 1)];
            return Task.FromResult(step switch
            {
                Exception failure => throw failure,
                LauncherStatusSnapshot snapshot => snapshot,
                _ => throw new InvalidOperationException("Unexpected script step.")
            });
        });

    public int LoadCount => Volatile.Read(ref loadCount);

    public Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        var call = Interlocked.Increment(ref loadCount);
        return loader(call, cancellationToken);
    }
}
