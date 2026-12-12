using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// Computes install, update, and repair plans by diffing the local installation
/// state against the remote manifests.
/// </summary>
internal sealed class ManifestDiffCalculator
{
    private readonly IRemoteManifestService remoteManifestService;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly ICrc64Service crc64Service;

    internal ManifestDiffCalculator(
        IRemoteManifestService remoteManifestService,
        ILocalInstallationStateStore localInstallationStateStore,
        ICrc64Service crc64Service)
    {
        this.remoteManifestService = remoteManifestService;
        this.localInstallationStateStore = localInstallationStateStore;
        this.crc64Service = crc64Service;
    }

    /// <summary>
    /// Computes an install or update download plan by diffing the local installation
    /// against the latest remote manifest, with size-based stat verification fallback when
    /// the current manifest is unavailable.
    /// </summary>
    internal async Task<DownloadPlan> BuildInstallOrUpdatePlanAsync(
        string gamePath,
        LocalInstallationState localGame,
        GameConfigResponse gameConfig,
        string patchUrlGroup,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        // Current files: best-effort remote fetch matching the local version, fall back to local manifest.
        var currentFiles = localGame.Manifest?.Files ?? [];
        if (localGame.Manifest is not null
            && !string.IsNullOrWhiteSpace(localGame.Manifest.Version)
            && !string.IsNullOrWhiteSpace(localGame.Manifest.Basis))
        {
            var currentManifest = await remoteManifestService.GetOptionalManifestAsync(
                localGame.Manifest.Version,
                localGame.Manifest.Basis,
                patchUrlGroup,
                cancellationToken).ConfigureAwait(false);
            if (currentManifest is not null)
            {
                currentFiles = currentManifest.File;
            }
        }

        // Latest manifest: required for diff computation.
        var version = gameConfig.GameLatestVersion ?? "";
        var basis = gameConfig.GameLatestFilePath ?? "";
        var latestManifest = await remoteManifestService.GetRequiredManifestAsync(
            version,
            basis,
            patchUrlGroup,
            cancellationToken).ConfigureAwait(false);
        // AUD-PERF-007：stat 扫描逐文件回调经百分比门控去重后抵达 UI 线程。
        var statDiff = CheckStat(
            currentFiles,
            gamePath,
            progress: null,
            new FileActivityReporter(GameOperationKind.Download, GameOperationStage.UpdateCheck, currentFiles.Count, progress));
        var expected = GameManifestDiff(currentFiles, latestManifest.File);
        var actual = GameResultMerge(expected, new DownloadPlan { NeedDownload = statDiff });

        actual.Source = latestManifest.Source ?? "";
        actual.ManifestFiles = latestManifest.File;
        return actual;
    }

    /// <summary>
    /// Computes a repair download plan by reading the local installation state and
    /// comparing file hashes against the latest remote manifest.
    /// </summary>
    internal async Task<DownloadPlan> BuildRepairPlanAsync(
        string gamePath,
        GameConfigResponse gameConfig,
        string patchUrlGroup,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        var localGame = await localInstallationStateStore.ReadAsync(gamePath, cancellationToken).ConfigureAwait(false);
        var version = gameConfig.GameLatestVersion ?? "";
        var basis = gameConfig.GameLatestFilePath ?? "";
        var latestManifest = await remoteManifestService.GetRequiredManifestAsync(
            version,
            basis,
            patchUrlGroup,
            cancellationToken).ConfigureAwait(false);

        // AUD-PERF-007：修复哈希扫描逐文件回调同样经百分比门控去重。
        var (hashDiff, plannedHashes) = await CheckHashAsync(
            crc64Service,
            latestManifest.File,
            gamePath,
            progress: null,
            cancellationToken,
            new FileActivityReporter(GameOperationKind.Repair, GameOperationStage.RepairCheck, latestManifest.File.Count, progress)).ConfigureAwait(false);
        var needDelete = localGame.Kind == LocalInstallationStateKind.Valid
            ? GameManifestDiff(localGame.Manifest?.Files ?? [], latestManifest.File).NeedDelete
            : [];
        var actual = new DownloadPlan
        {
            NeedDownload = hashDiff,
            NeedDelete = needDelete,
            // Hand the hashes this pass just computed to the install phase: it would otherwise read
            // every file the repair is not rewriting a second time, seconds later, in this session.
            PlannedHashes = plannedHashes
        };

        actual.Source = latestManifest.Source ?? "";
        actual.ManifestFiles = latestManifest.File;

        // Report repair-confirm with diff summary (matches original's repair-confirm progress = -1)
        progress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Repair,
            Stage = GameOperationStage.RepairConfirmation,
            Progress = -1,
            AffectedFileCount = actual.NeedDownload.Count + actual.NeedDelete.Count,
            DownloadedSize = actual.NeedDownload.Sum(f => f.SizeBytes),
            IsRunning = true,
            CanStop = false
        });

        return actual;
    }

    /// <summary>
    /// Hash-based diff of two manifest lists: returns files to download (present
    /// in the new list with a different hash or missing) and files to delete
    /// (present only in the old list).
    /// </summary>
    internal static DownloadPlan GameManifestDiff(IReadOnlyList<ManifestFile> oldList, IReadOnlyList<ManifestFile> newList)
    {
        var needDownload = newList.ToDictionary(file => file.Path, file => file, StringComparer.Ordinal);
        var needDelete = new Dictionary<string, ManifestFile>(StringComparer.Ordinal);

        foreach (var oldFile in oldList)
        {
            if (!needDownload.TryGetValue(oldFile.Path, out var newFile))
            {
                needDelete[oldFile.Path] = oldFile;
            }
            else if (newFile.Hash == oldFile.Hash)
            {
                needDownload.Remove(oldFile.Path);
            }
        }

        return new DownloadPlan
        {
            NeedDownload = needDownload.Values.ToList(),
            NeedDelete = needDelete.Values.ToList()
        };
    }

    /// <summary>
    /// Merges multiple plans into one, deduplicating file paths so no file
    /// appears twice across the merged lists.
    /// </summary>
    internal static DownloadPlan GameResultMerge(params DownloadPlan[] plans)
    {
        var result = new DownloadPlan();
        var processed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in plans.SelectMany(plan => plan.NeedDelete))
        {
            if (processed.Add(file.Path))
            {
                result.NeedDelete.Add(file);
            }
        }

        foreach (var file in plans.SelectMany(plan => plan.NeedDownload))
        {
            if (processed.Add(file.Path))
            {
                result.NeedDownload.Add(file);
            }
        }

        return result;
    }

    /// <summary>
    /// Checks file size against the manifest; files that are missing or have a
    /// different size are added to the diff.
    /// </summary>
    internal static List<ManifestFile> CheckStat(
        IReadOnlyList<ManifestFile> files,
        string gamePath,
        Action<int>? progress,
        FileActivityReporter? activity = null)
    {
        var diff = new List<ManifestFile>();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var filePath = GamePathValidator.GetSafeFilePath(gamePath, file.Path);
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists || fileInfo.Length != file.SizeBytes)
            {
                diff.Add(file);
            }

            progress?.Invoke(StageProgressReporter.Percent(i + 1, files.Count));
            activity?.Complete(file.Path);
        }

        return diff;
    }

    /// <summary>
    /// Hash-based diff: returns the files whose content does not match the manifest, plus the hashes
    /// of the files that did match, witnessed by size and last-write time, so a caller that later
    /// re-checks the same untouched files can reuse the result instead of reading them again.
    /// </summary>
    internal static async Task<(List<ManifestFile> Diff, Dictionary<string, PlannedFileHash> Planned)> CheckHashAsync(
        ICrc64Service crc64Service,
        IReadOnlyList<ManifestFile> files,
        string gamePath,
        Action<int>? progress,
        CancellationToken cancellationToken,
        FileActivityReporter? activity = null)
    {
        var diff = new List<ManifestFile>();
        var planned = new Dictionary<string, PlannedFileHash>(StringComparer.Ordinal);
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var filePath = GamePathValidator.GetSafeFilePath(gamePath, file.Path);
            if (!File.Exists(filePath))
            {
                diff.Add(file);
                progress?.Invoke(StageProgressReporter.Percent(i + 1, files.Count));
                activity?.Complete(file.Path);
                continue;
            }

            var fileBytes = new FileInfo(filePath).Length;
            activity?.Update(file.Path, 0, fileBytes, verifying: true);
            var crc64 = await crc64Service.ComputeFileAsync(filePath, null, activity?.ReadProgress(file.Path), cancellationToken).ConfigureAwait(false);
            if (crc64 != file.Hash)
            {
                diff.Add(file);
            }
            else
            {
                planned[file.Path] = PlannedFileHash.Capture(filePath, crc64);
            }

            progress?.Invoke(StageProgressReporter.Percent(i + 1, files.Count));
            activity?.Complete(file.Path);
        }

        return (diff, planned);
    }
}
