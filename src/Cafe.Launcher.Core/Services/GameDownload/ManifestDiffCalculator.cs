using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 通过比对本地安装状态与远端清单，计算安装、更新与修复计划。
/// </summary>
internal sealed class ManifestDiffCalculator
{
    private readonly RemoteManifestService remoteManifestService;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly ICrc64Service crc64Service;

    internal ManifestDiffCalculator(
        RemoteManifestService remoteManifestService,
        ILocalInstallationStateStore localInstallationStateStore,
        ICrc64Service crc64Service)
    {
        this.remoteManifestService = remoteManifestService;
        this.localInstallationStateStore = localInstallationStateStore;
        this.crc64Service = crc64Service;
    }

    /// <summary>
    /// 通过比对本地安装状态与最新远端清单计算安装或更新计划；
    /// 同时结合基于文件大小的本地扫描，补齐缺失或大小不符的文件。
    /// </summary>
    internal async Task<DownloadPlan> BuildInstallOrUpdatePlanAsync(
        string gamePath,
        LocalInstallationState localGame,
        GameConfigResponse gameConfig,
        string patchUrlGroup,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        // 当前文件列表：优先尝试拉取本地版本对应的远端清单，失败时回退到本地清单。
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

        // 最新清单为差异计算所必需。
        var version = gameConfig.GameLatestVersion ?? "";
        var basis = gameConfig.GameLatestFilePath ?? "";
        var latestManifest = await remoteManifestService.GetRequiredManifestAsync(
            version,
            basis,
            patchUrlGroup,
            cancellationToken).ConfigureAwait(false);
        // 通过 FileActivityReporter 限频上报逐文件 stat 扫描进度。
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
    /// 读取本地安装状态，并通过逐文件 CRC64 哈希校验与最新远端清单比对，计算修复计划。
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

        // 通过 FileActivityReporter 限频上报修复哈希扫描的逐文件进度。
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
            // 将本次扫描已计算出的健康文件哈希传给安装阶段复用，
            // 避免同一会话在几秒后对未改写的文件再次全量读取校验。
            PlannedHashes = plannedHashes
        };

        actual.Source = latestManifest.Source ?? "";
        actual.ManifestFiles = latestManifest.File;

        // 上报修复确认阶段及受影响文件摘要（Progress = -1 表示等待确认）。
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
    /// 基于哈希比对两份清单：返回需要下载的文件（新清单中新增或哈希变化的文件）
    /// 与需要删除的文件（仅存在于旧清单中的文件）。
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
    /// 将多个下载计划合并为一个，并按文件路径去重，避免同一文件在合并结果中重复出现。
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
    /// 按清单核对本地文件是否存在及大小是否匹配；缺失或大小不一致的文件加入差异列表。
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
    /// 基于 CRC64 哈希比对本地文件与清单：返回内容不匹配或缺失的文件列表，
    /// 以及校验通过文件的哈希见证（含文件大小与最后写入时间），供后续阶段在文件未改动时直接复用。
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
