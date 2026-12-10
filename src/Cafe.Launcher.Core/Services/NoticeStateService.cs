using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services;

internal sealed class NoticeStateService : INoticeStateStore, IDisposable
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

            return await AtomicJsonFileStore.ReadAsync<HashSet<string>>(
                path,
                CoreJsonContext.Default.HashSetString,
                cancellationToken).ConfigureAwait(false) ?? [];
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

            var path = StatePath;
            await AtomicJsonFileStore.WriteAsync(
                path,
                shown,
                CoreJsonContext.Default.HashSetString,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            // Notice state is best-effort and must not block launcher startup.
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
}
