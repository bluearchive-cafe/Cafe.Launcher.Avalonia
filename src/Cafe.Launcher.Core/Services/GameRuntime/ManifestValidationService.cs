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
                // Fail open, matching the official launcher (its getCurrentManifestFiles
                // returns [] on error, so checkStat passes). When the remote manifest for
                // the locally recorded version/basis can't be obtained — empty URL, network
                // failure, non-JSON payload, or the build was de-listed after a server re-pack —
                // allow the launch instead of blocking it. Blocking here would otherwise produce an
                // unfixable "launch blocked / nothing to repair" loop, because repair targets
                // the latest manifest while this check targets the local-basis manifest.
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
