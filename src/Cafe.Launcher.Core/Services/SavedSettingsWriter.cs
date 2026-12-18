using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 已保存设置的唯一写入方（ADR-024 / ADR-063）。settings.json 在生产代码中的每一次改写都经由此处。
///
/// 「已保存」的权威快照由 Core 内的 <see cref="LauncherSettingsService"/> 持有；每次落盘提交后，
/// 本模块在同一事务锁内把归一化值交还给已登记的 <see cref="ISavedSettingsObserver"/>（如表现层的
/// 设置编辑器），保证磁盘、Core 快照与编辑器的快照同步推进，不会分叉。
/// </summary>
/// <remarks>
/// 所有写入串行执行：进入事务后读取已保存快照或调用派生委托，落盘并通知全部观察者后才放行下一次。
/// 等待与落盘支持取消；磁盘提交成功后，观察者同步不再受调用方取消影响。
/// </remarks>
public interface ISavedSettingsWriter
{
    /// <summary>
    /// 在已保存设置上施加一次改动（资源面板来源与 UID、游戏路径、窗口几何）。
    /// 基底来自 Core 持有的已保存快照。首次加载时文件暂不可读则写入失败，避免用临时默认值覆盖原文件。
    /// </summary>
    Task<LauncherSettings> UpdateAsync(
        Action<LauncherSettings> change,
        CancellationToken cancellationToken = default);

    /// <summary>整份替换已保存设置（首次设置向导完成、恢复默认设置）。</summary>
    Task<LauncherSettings> ReplaceAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 整份替换已保存设置，替换值由事务内读取的当前已保存快照派生（设置页保存草稿、
    /// 恢复默认设置时保留个别字段）。基底读取与落盘在同一事务内完成，避免调用方在事务外
    /// 读出一个即将过期的值。
    /// </summary>
    Task<LauncherSettings> ReplaceAsync(
        Func<LauncherSettings, LauncherSettings> derive,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 已保存设置落盘后的可等待观察者（ADR-063）：例如表现层的设置编辑器。
/// Core 不要求必须存在观察者（Core-only 宿主可零观察者运行）；若存在，写入方在事务锁内
/// 等待其完成，保证写入返回时观察者已同步到同一份归一化值（ADR-024）。
/// </summary>
public interface ISavedSettingsObserver
{
    /// <summary>落盘完成后收口观察者状态；实现方负责把它调度到自己的线程上。</summary>
    Task OnSettingsPersistedAsync(LauncherSettings persisted, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="ISavedSettingsWriter"/> 的实现：<see cref="LauncherSettingsService"/> 负责盘上的
/// 归一化写入与权威内存快照，可选的 <see cref="ISavedSettingsObserver"/> 负责同步外部呈现状态；
/// 本类串行化二者的一致性，不需要知道任何表现层类型。
/// </summary>
internal sealed class SavedSettingsWriter : ISavedSettingsWriter, IDisposable
{
    private readonly LauncherSettingsService settingsService;
    private readonly ISavedSettingsObserver[] observers;
    private readonly SemaphoreSlim transactionLock = new(1, 1);

    public SavedSettingsWriter(
        LauncherSettingsService settingsService,
        IEnumerable<ISavedSettingsObserver>? observers = null)
    {
        ArgumentNullException.ThrowIfNull(settingsService);

        this.settingsService = settingsService;
        this.observers = observers?.Where(observer => observer is not null).ToArray() ?? [];
    }

    internal SavedSettingsWriter(LauncherSettingsService settingsService, ISavedSettingsObserver observer)
        : this(settingsService, [observer])
    {
        ArgumentNullException.ThrowIfNull(observer);
    }

    public Task<LauncherSettings> UpdateAsync(
        Action<LauncherSettings> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        return ReplaceAsync(next =>
        {
            change(next);
            return next;
        }, cancellationToken);
    }

    public Task<LauncherSettings> ReplaceAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return PersistAsync(() => ValueTask.FromResult(settings), cancellationToken);
    }

    public Task<LauncherSettings> ReplaceAsync(
        Func<LauncherSettings, LauncherSettings> derive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(derive);

        return PersistAsync(async () =>
        {
            var snapshot = await settingsService.GetSnapshotForUpdateAsync(cancellationToken).ConfigureAwait(false);
            return derive(snapshot);
        }, cancellationToken);
    }

    /// <summary>串行化读取基底、修改、落盘与观察者同步；磁盘锁不能保护锁外的快照与 UI 调度。</summary>
    private async Task<LauncherSettings> PersistAsync(Func<ValueTask<LauncherSettings>> createSettings, CancellationToken cancellationToken)
    {
        await transactionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = await createSettings().ConfigureAwait(false);
            var persisted = await settingsService.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
            // 落盘是提交点：此后即使调用方取消，也必须把同一值交回全部观察者，才能放行下一笔事务。
            foreach (var observer in observers)
            {
                await observer.OnSettingsPersistedAsync(persisted, CancellationToken.None).ConfigureAwait(false);
            }

            return persisted;
        }
        finally
        {
            transactionLock.Release();
        }
    }

    /// <summary>所有写入结束后，由容器或测试装配释放事务信号量；不拥有观察者与设置服务。</summary>
    public void Dispose() => transactionLock.Dispose();
}
