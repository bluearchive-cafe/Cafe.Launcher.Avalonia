using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 按键串行的引用计数异步互斥锁：同一键的并发操作按获取顺序互斥执行；
/// 最后一个持有者与等待者退出后移除字典条目并释放底层 <see cref="SemaphoreSlim"/>，
/// 避免长生命周期服务按动态键无限累积信号量。
/// </summary>
internal sealed class KeyedAsyncLock
{
    private readonly ConcurrentDictionary<string, LockEntry> entries;

    public KeyedAsyncLock(IEqualityComparer<string>? comparer = null)
    {
        entries = new ConcurrentDictionary<string, LockEntry>(comparer ?? StringComparer.Ordinal);
    }

    /// <summary>当前字典中仍活跃（持有或等待中）的键条目数，供测试验证引用计数回收。</summary>
    internal int ActiveEntryCount => entries.Count;

    /// <summary>
    /// 异步获取 <paramref name="key"/> 对应的独占锁。返回句柄在 <see cref="Releaser.DisposeAsync"/>
    /// 时释放信号量并在无其他持有者/等待者时回收条目。等待期间取消会回滚引用计数。
    /// </summary>
    public async Task<Releaser> AcquireAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        LockEntry entry;
        while (true)
        {
            entry = entries.GetOrAdd(key, static _ => new LockEntry());
            lock (entry)
            {
                if (entry.Removed)
                {
                    continue;
                }

                entry.ReferenceCount++;
                break;
            }
        }

        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new Releaser(this, key, entry);
        }
        catch
        {
            ReleaseReference(key, entry, releaseSemaphore: false);
            throw;
        }
    }

    private void ReleaseReference(
        string key,
        LockEntry entry,
        bool releaseSemaphore)
    {
        // 先释放信号量再减引用计数：此时本调用方仍占有一个引用，
        // 不会与下方的 Dispose 竞态，同时避免在持有 entry 监视器时唤醒等待者。
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        lock (entry)
        {
            entry.ReferenceCount--;
            if (entry.ReferenceCount == 0)
            {
                entry.Removed = true;
                entries.TryRemove(new KeyValuePair<string, LockEntry>(key, entry));
                entry.Semaphore.Dispose();
            }
        }
    }

    internal sealed class LockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int ReferenceCount { get; set; }

        public bool Removed { get; set; }
    }

    /// <summary>按键锁的释放句柄。</summary>
    internal readonly struct Releaser : IAsyncDisposable
    {
        private readonly KeyedAsyncLock? owner;
        private readonly string? key;
        private readonly LockEntry? entry;

        internal Releaser(KeyedAsyncLock owner, string key, LockEntry entry)
        {
            this.owner = owner;
            this.key = key;
            this.entry = entry;
        }

        public ValueTask DisposeAsync()
        {
            if (owner is not null && key is not null && entry is not null)
            {
                owner.ReleaseReference(key, entry, releaseSemaphore: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}
