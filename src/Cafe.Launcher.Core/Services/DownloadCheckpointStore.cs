using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>Persists and clears resumable game download state atomically.</summary>
internal sealed class DownloadCheckpointStore
{
    private readonly string filePath;
    private readonly string temporaryFilePath;
    private readonly string discardMarkerPath;
    private volatile bool discardPending;

    public DownloadCheckpointStore(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        filePath = dataRoot.DownloadStatePath;
        temporaryFilePath = filePath + ".tmp";
        discardMarkerPath = dataRoot.DownloadDiscardMarkerPath;
    }

    /// <summary>Reads the current checkpoint, or returns <see langword="null"/> when none is usable.</summary>
    public async Task<DownloadTaskState?> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (discardPending || File.Exists(discardMarkerPath))
            {
                // A prior stop or uninstall could not delete the checkpoint. Retry cleanup
                // before any read, even after restart, and never resume that operation.
                Clear();
                return null;
            }

            if (!File.Exists(filePath))
            {
                return null;
            }

            return await AtomicJsonFileStore.ReadAsync<DownloadTaskState>(
                filePath,
                CoreStorageJsonContext.Default.DownloadTaskState,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (StorageFailure.IsRecoverableOrInvalidJson(exception))
        {
            return null;
        }
    }

    /// <summary>Atomically replaces the current checkpoint with the supplied state.</summary>
    public async Task SaveAsync(DownloadTaskState state, CancellationToken cancellationToken = default)
    {
        await AtomicJsonFileStore.WriteAsync(
            filePath,
            state,
            CoreStorageJsonContext.Default.DownloadTaskState,
            cancellationToken).ConfigureAwait(false);

        // Replace the discarded state before removing the marker. A failed save must
        // never make the old checkpoint resumable again.
        File.Delete(discardMarkerPath);
        discardPending = false;
    }

    /// <summary>Invalidates the checkpoint and reports failure to delete the committed file.</summary>
    public void Clear()
    {
        try
        {
            File.Delete(filePath);
        }
        catch (DirectoryNotFoundException)
        {
            // The data root has not been created yet.
        }
        catch (Exception deletion) when (StorageFailure.IsRecoverable(deletion))
        {
            // The singleton also suppresses resume in this process if the data root
            // is unwritable and the discard marker cannot be persisted.
            discardPending = true;
            try
            {
                using var marker = File.OpenHandle(discardMarkerPath, FileMode.OpenOrCreate, FileAccess.Write);
            }
            catch (Exception markerError) when (StorageFailure.IsRecoverable(markerError))
            {
                throw new IOException($"{deletion.Message} {markerError.Message}", deletion);
            }

            throw;
        }
        finally
        {
            FileCleanup.TryDelete(temporaryFilePath);
        }

        FileCleanup.TryDelete(discardMarkerPath);
        discardPending = false;
    }

    /// <summary>Logs cleanup failures and lets the operation decide how to report its final result.</summary>
    public async Task<Exception?> TryClearAsync(ILauncherDiagnostics diagnostics, string category)
    {
        try
        {
            Clear();
            return null;
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            await diagnostics.WarningAsync(
                category, $"Failed to clear the download resume marker: {exception.Message}",
                CancellationToken.None).ConfigureAwait(false);
            return exception;
        }
    }
}
