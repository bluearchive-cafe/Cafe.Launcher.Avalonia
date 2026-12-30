using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services;

/// <summary>赞助弹窗自动提示状态的读写抽象。</summary>
public interface ISponsorPromptStateService
{
    Task<SponsorPromptState> ReadAsync(CancellationToken cancellationToken = default);
    Task RecordAutoPromptShownAsync(DateTimeOffset shownAtUtc, CancellationToken cancellationToken = default);
    Task MarkDismissedPermanentlyAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 位于 <see cref="LauncherDataRoot.SponsorPromptStatePath"/> 的赞助弹窗自动提示状态存储。
/// 属于尽力保存的辅助状态，读取或写入遇到可恢复 I/O 或 JSON 错误时静默降级，不阻塞正常流程。
/// </summary>
public sealed class SponsorPromptStateService : ISponsorPromptStateService, IDisposable
{
    private readonly LauncherDataRoot dataRoot;
    private readonly SemaphoreSlim writeLock = new(1, 1);

    public SponsorPromptStateService(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.dataRoot = dataRoot;
    }

    private string StatePath => dataRoot.SponsorPromptStatePath;

    public async Task<SponsorPromptState> ReadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var path = StatePath;
            if (!File.Exists(path))
            {
                return SponsorPromptState.Empty;
            }

            var document = await AtomicJsonFileStore.ReadAsync(
                path,
                CoreCamelStorageJsonContext.Default.SponsorPromptStateDocument,
                cancellationToken).ConfigureAwait(false);
            if (document is null || document.SchemaVersion != SponsorPromptStateDocument.CurrentSchemaVersion)
            {
                return SponsorPromptState.Empty;
            }

            var normalizedCount = Math.Max(0, document.PromptCount);
            return new SponsorPromptState(
                document.DismissedPermanently,
                normalizedCount,
                document.LastPromptedAtUtc);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            return SponsorPromptState.Empty;
        }
    }

    public Task RecordAutoPromptShownAsync(DateTimeOffset shownAtUtc, CancellationToken cancellationToken = default) =>
        UpdateAsync(
            current => current with
            {
                PromptCount = current.PromptCount + 1,
                LastPromptedAtUtc = shownAtUtc
            },
            cancellationToken);

    public Task MarkDismissedPermanentlyAsync(CancellationToken cancellationToken = default) =>
        UpdateAsync(
            current => current.DismissedPermanently
                ? current
                : current with { DismissedPermanently = true },
            cancellationToken);

    private async Task UpdateAsync(
        Func<SponsorPromptState, SponsorPromptState> mutate,
        CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await ReadAsync(cancellationToken).ConfigureAwait(false);
            var next = mutate(current);
            var document = new SponsorPromptStateDocument(
                SponsorPromptStateDocument.CurrentSchemaVersion,
                next.DismissedPermanently,
                next.PromptCount,
                next.LastPromptedAtUtc);
            await AtomicJsonFileStore.WriteAsync(
                StatePath,
                document,
                CoreCamelStorageJsonContext.Default.SponsorPromptStateDocument,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            // 赞助提示状态属于尽力保存的辅助数据，不应阻塞启动器正常流程。
        }
        finally
        {
            writeLock.Release();
        }
    }

    public void Dispose()
    {
        writeLock.Dispose();
    }

    internal sealed record SponsorPromptStateDocument(
        int SchemaVersion,
        bool DismissedPermanently,
        int PromptCount,
        DateTimeOffset? LastPromptedAtUtc)
    {
        public const int CurrentSchemaVersion = 1;
    }
}
