using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// Production adapter for <see cref="IGameOperationExecutor"/>: composes the
/// three operation pipelines (launch, download, uninstall) and game process
/// control behind one seam so the journey and its tests cross a single interface.
/// </summary>
internal sealed class GameOperationExecutor(
    GameLaunchService launchService,
    GameDownloadService downloadService,
    GameUninstallService uninstallService,
    IGameProcessTracker gameProcessTracker) : IGameOperationExecutor
{
    public bool IsDownloadRunning => downloadService.IsRunning;

    public bool IsPaused => downloadService.IsPaused;

    public event Action? IsRunningChanged
    {
        add => downloadService.IsRunningChanged += value;
        remove => downloadService.IsRunningChanged -= value;
    }

    public Task<GameLaunchResult> LaunchAsync(
        GameOperationAttempt attempt,
        CancellationToken cancellationToken = default) =>
        launchService.StartAsync(attempt, cancellationToken);

    public Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken) =>
        downloadService.GetInstallDownloadSizeAsync(snapshot, cancellationToken);

    public Task<GameOperationResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default) =>
        downloadService.InstallOrUpdateAsync(attempt, progress, cancellationToken);

    public Task<GameOperationResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress) =>
        downloadService.RepairAsync(attempt, progress);

    public Task<GameOperationResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken) =>
        downloadService.ResumePersistedAsync(snapshot, progress, cancellationToken);

    public Task<GameOperationResult> ValidateUninstallAsync(string gamePath) =>
        uninstallService.ValidateAsync(gamePath);

    public Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot) =>
        uninstallService.MeasureFootprintAsync(snapshot);

    public Task<GameOperationResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<GameOperationProgress> progress) =>
        uninstallService.UninstallAsync(attempt, scope, progress);

    public void Stop(DownloadStopReason reason) => downloadService.Stop(reason);

    public void Pause() => downloadService.Pause();

    public void Resume() => downloadService.Resume();

    public Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var query = RunningGameGate.ResolveQuery(
            snapshot.LocalGame.GameConfig,
            snapshot.Remote.GameConfig,
            snapshot.LocalGame.GamePath);
        if (query.KnownExeNames.Count == 0 && !gameProcessTracker.HasLiveTrackedProcess)
        {
            return Task.FromResult<IReadOnlyList<string>?>([]);
        }

        return BoundedProcessScan.RunAsync(
            token => gameProcessTracker.FindRunningGameProcessesAsync(query, token),
            RunningGameGate.DefaultScanTimeout,
            cancellationToken);
    }

    public Task<GameProcessTerminationResult?> TerminateGameAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var query = RunningGameGate.ResolveQuery(
            snapshot.LocalGame.GameConfig,
            snapshot.Remote.GameConfig,
            snapshot.LocalGame.GamePath);
        if (query.KnownExeNames.Count == 0
            && string.IsNullOrWhiteSpace(query.InstallDirectory)
            && !gameProcessTracker.HasLiveTrackedProcess)
        {
            return Task.FromResult<GameProcessTerminationResult?>(
                new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []));
        }

        return BoundedProcessScan.RunAsync(
            token => gameProcessTracker.TerminateGameProcessesAsync(query, token),
            RunningGameGate.DefaultScanTimeout,
            cancellationToken);
    }
}
