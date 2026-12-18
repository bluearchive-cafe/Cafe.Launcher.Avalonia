using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// Creates download/repair sessions from the module's collaborator context.
/// The context is the single wiring object; these methods take a handful of
/// per-run inputs instead of forwarding a positional dependency list.
/// </summary>
internal static class DownloadSessionFactory
{
    /// <summary>
    /// Creates a ready-to-run download or repair session.
    /// </summary>
    internal static DownloadSession Create(
        DownloadSessionContext context,
        LauncherStatusSnapshot snapshot,
        DownloadOperationProfile profile,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken) =>
        new(context, snapshot, profile, progress, cancellationToken);

    /// <summary>
    /// Attempts to create a session from a persisted checkpoint.
    /// Returns null when no checkpoint exists or it's stale (wrong version/basis/path/group).
    /// </summary>
    internal static async Task<DownloadSession?> TryCreateForResumeAsync(
        DownloadSessionContext context,
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        var checkpointStore = context.CheckpointStore;
        var state = await checkpointStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return null;
        }

        var gameConfig = snapshot.Remote.GameConfig;
        if (gameConfig is null
            || !TryNormalizePath(context.InstallationPath, snapshot.Settings.GamePath, out var settingsPath)
            || !TryNormalizePath(context.InstallationPath, state.GamePath, out var statePath)
            || !string.Equals(state.Version, gameConfig.GameLatestVersion, StringComparison.Ordinal)
            || !string.Equals(state.Basis, gameConfig.GameLatestFilePath, StringComparison.Ordinal)
            || !string.Equals(statePath, settingsPath, GamePathValidator.PathComparison)
            || !string.Equals(state.PatchUrlGroup, snapshot.Settings.PatchUrlGroup, StringComparison.Ordinal))
        {
            await checkpointStore.TryClearAsync(context.Diagnostics, "GameDownload").ConfigureAwait(false);
            return null;
        }

        return Create(context, snapshot, DownloadOperationProfile.FromCheckpoint(state.IsRepair), progress, cancellationToken);
    }

    private static bool TryNormalizePath(
        IGameInstallationPath installationPath,
        string? rawPath,
        out string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            normalizedPath = string.Empty;
            return false;
        }

        try
        {
            normalizedPath = installationPath.NormalizeGamePath(rawPath);
            return !string.IsNullOrWhiteSpace(normalizedPath);
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalizedPath = string.Empty;
            return false;
        }
    }
}
