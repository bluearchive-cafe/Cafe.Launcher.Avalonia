using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameRuntime;

internal sealed class ManifestValidationService
{
    private readonly RemoteManifestService remoteManifestService;

    public ManifestValidationService(RemoteManifestService remoteManifestService)
    {
        this.remoteManifestService = remoteManifestService;
    }

    public async Task<ManifestValidationResult> ValidateAsync(
        string gamePath,
        LocalInstallationState localGame,
        string launchCheckMode,
        string patchUrlGroup,
        CancellationToken cancellationToken = default)
    {
        if (launchCheckMode == LaunchCheckModes.None)
        {
            return new ManifestValidationResult(ManifestValidationStatus.Skipped);
        }

        if (launchCheckMode == LaunchCheckModes.RemoteManifest)
        {
            var version = localGame.Manifest?.Version;
            var basis = localGame.Manifest?.Basis;
            if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(basis))
            {
                return new ManifestValidationResult(ManifestValidationStatus.LocalMetadataMissing);
            }

            IReadOnlyList<ManifestFile> remoteFiles;
            try
            {
                var remoteManifest = await remoteManifestService.GetRequiredManifestAsync(
                    version, basis, patchUrlGroup, cancellationToken).ConfigureAwait(false);
                remoteFiles = remoteManifest.File;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
                when (exception is InvalidOperationException
                    or HttpRequestException
                    or InvalidDataException
                    or JsonException
                    or TaskCanceledException)
            {
                // 采用失败放行（fail-open），与官方启动器行为保持一致（其 getCurrentManifestFiles
                // 出错时返回空列表，因此 checkStat 通过）。当本地记录的 version/basis 对应的远端清单
                // 无法获取时（如 URL 为空、网络故障、返回非 JSON 或服务端重打包后下架了旧构建），
                // 允许启动而不是阻止；否则由于修复流程面向最新清单而启动校验面向本地基线清单，
                // 阻断启动会导致无法通过修复解除的死循环。
                return new ManifestValidationResult(ManifestValidationStatus.RemoteUnavailable);
            }

            return await Task.Run(() => ValidateFiles(gamePath, remoteFiles), cancellationToken).ConfigureAwait(false);
        }

        if (localGame.Kind == LocalInstallationStateKind.NotInstalled)
        {
            return new ManifestValidationResult(ManifestValidationStatus.LocalManifestMissing, localGame.ManifestPath);
        }

        if (localGame.Manifest is null)
        {
            return new ManifestValidationResult(ManifestValidationStatus.LocalManifestUnreadable, localGame.ManifestPath);
        }

        return await Task.Run(() => ValidateFiles(gamePath, localGame.Manifest.Files), cancellationToken).ConfigureAwait(false);
    }

    private static ManifestValidationResult ValidateFiles(string gamePath, IReadOnlyList<ManifestFile> files)
    {
        var (missing, wrongSize) = CountDamagedFiles(gamePath, files);
        var status = missing + wrongSize == 0 ? ManifestValidationStatus.Passed : ManifestValidationStatus.FilesDamaged;
        return new ManifestValidationResult(status, MissingFileCount: missing, SizeMismatchFileCount: wrongSize);
    }

    private static (int MissingFileCount, int SizeMismatchFileCount) CountDamagedFiles(
        string gamePath,
        IReadOnlyList<ManifestFile> files)
    {
        var missingFileCount = 0;
        var sizeMismatchFileCount = 0;

        foreach (var fileItem in files)
        {
            var filePath = GamePathValidator.GetSafePath(gamePath, fileItem.Path);
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
            {
                missingFileCount++;
                continue;
            }

            if (fileInfo.Length != fileItem.SizeBytes)
            {
                sizeMismatchFileCount++;
            }
        }

        return (missingFileCount, sizeMismatchFileCount);
    }
}
