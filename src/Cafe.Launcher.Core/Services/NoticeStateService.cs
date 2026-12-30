using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services;

public sealed class NoticeStateService : IDisposable
{
    private readonly LauncherDataRoot dataRoot;
    private readonly SemaphoreSlim writeLock = new(1, 1);

    public NoticeStateService(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.dataRoot = dataRoot;
    }

    private string StatePath => dataRoot.NoticeStatePath;

    public async Task<HashSet<string>> ReadShownNoticesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var path = StatePath;
            if (!File.Exists(path))
            {
                return [];
            }

            var document = await AtomicJsonFileStore.ReadAsync(
                path,
                CoreCamelStorageJsonContext.Default.ShownNoticesDocument,
                cancellationToken).ConfigureAwait(false);
            if (document is null
                || document.SchemaVersion != ShownNoticesDocument.CurrentSchemaVersion
                || document.Hashes is null)
            {
                return [];
            }

            return new HashSet<string>(document.Hashes.Where(h => !string.IsNullOrEmpty(h)), StringComparer.Ordinal);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            return [];
        }
    }

    public async Task SaveShownNoticeAsync(string noticeHash, CancellationToken cancellationToken = default)
    {
        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var shown = await ReadShownNoticesAsync(cancellationToken).ConfigureAwait(false);
            shown.Add(noticeHash);

            var document = new ShownNoticesDocument(
                ShownNoticesDocument.CurrentSchemaVersion,
                shown.OrderBy(h => h, StringComparer.Ordinal).ToList());
            await AtomicJsonFileStore.WriteAsync(
                StatePath,
                document,
                CoreCamelStorageJsonContext.Default.ShownNoticesDocument,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            // 公告已读状态属于尽力保存的辅助数据，不应阻塞启动器正常流程。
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

    internal sealed record ShownNoticesDocument(int SchemaVersion, List<string> Hashes)
    {
        public const int CurrentSchemaVersion = 1;
    }
}
