using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>原子持久化并清除可续传的游戏下载状态。</summary>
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

    /// <summary>读取当前检查点；若无可用检查点则返回 <see langword="null"/>。</summary>
    public async Task<DownloadTaskState?> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (discardPending || File.Exists(discardMarkerPath))
            {
                // 先前的停止或卸载操作未能删除检查点。即使重启后，读取前也要重试清理，且绝不恢复该操作。
                Clear();
                return null;
            }

            if (!File.Exists(filePath))
            {
                return null;
            }

            var state = await AtomicJsonFileStore.ReadAsync<DownloadTaskState>(
                filePath,
                CoreCamelStorageJsonContext.Default.DownloadTaskState,
                cancellationToken).ConfigureAwait(false);
            return state is { SchemaVersion: DownloadTaskState.CurrentSchemaVersion } ? state : null;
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

    /// <summary>使用给定状态原子替换当前检查点。</summary>
    public async Task SaveAsync(DownloadTaskState state, CancellationToken cancellationToken = default)
    {
        await AtomicJsonFileStore.WriteAsync(
            filePath,
            state,
            CoreCamelStorageJsonContext.Default.DownloadTaskState,
            cancellationToken).ConfigureAwait(false);

        // 先覆盖已废弃的状态再删除丢弃标记，确保保存失败时不会让旧检查点重新变为可续传。
        File.Delete(discardMarkerPath);
        discardPending = false;
    }

    /// <summary>使当前检查点失效；若删除已提交文件失败则记录丢弃标记并上抛异常。</summary>
    public void Clear()
    {
        try
        {
            File.Delete(filePath);
        }
        catch (DirectoryNotFoundException)
        {
            // 数据根目录尚未创建，无需清理。
        }
        catch (Exception deletion) when (StorageFailure.IsRecoverable(deletion))
        {
            // 即使数据目录不可写导致丢弃标记无法落盘，内存标记仍会在当前进程内阻止续传。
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

    /// <summary>尝试清理检查点并在失败时记入警告日志，由调用方决定最终结果的上报方式。</summary>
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
