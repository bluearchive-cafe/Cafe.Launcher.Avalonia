using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// <see cref="IGameOperationExecutor"/> 的生产实现：将启动、下载、卸载三条操作管线与游戏进程控制
/// 聚合到统一接口之后，便于业务流程与测试通过单一边界交互。
/// </summary>
internal sealed class GameOperationExecutor(
    IGameLaunchService launchService,
    IGameDownloadService downloadService,
    IGameUninstallService uninstallService,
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

    public Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default) =>
        downloadService.InstallOrUpdateAsync(attempt, progress, cancellationToken);

    public Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress) =>
        downloadService.RepairAsync(attempt, progress);

    public Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken) =>
        downloadService.ResumePersistedAsync(snapshot, progress, cancellationToken);

    public Task<GameUninstallResult> ValidateUninstallAsync(string gamePath) =>
        uninstallService.ValidateAsync(gamePath);

    public Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot) =>
        uninstallService.MeasureFootprintAsync(snapshot);

    public Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<GameOperationProgress> progress) =>
        uninstallService.UninstallAsync(attempt, scope, update => progress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Uninstall,
            Stage = update.Stage switch
            {
                UninstallStage.Scanning => GameOperationStage.UninstallScanning,
                UninstallStage.Deleting => GameOperationStage.Uninstalling,
                UninstallStage.Cleanup => GameOperationStage.UninstallCleanup,
                _ => throw new ArgumentOutOfRangeException(nameof(update))
            },
            Progress = update.Progress,
            ProcessedEntryCount = update.ProcessedEntryCount,
            TotalEntryCount = update.TotalEntryCount,
            IsRunning = true
        }));

    public void Stop(DownloadStopReason reason) => downloadService.Stop(reason);

    public void Pause() => downloadService.Pause();

    public void Resume() => downloadService.Resume();

    public Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var query = CreateRunningGameQuery(snapshot);
        if (query.KnownExeNames.Count == 0 && !gameProcessTracker.HasLiveTrackedProcess)
        {
            return Task.FromResult<IReadOnlyList<string>?>([]);
        }

        return RunBoundedProcessScanAsync(
            token => gameProcessTracker.FindRunningGameProcessesAsync(query, token),
            cancellationToken);
    }

    public Task<GameProcessTerminationResult?> TerminateGameAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var query = CreateRunningGameQuery(snapshot);
        if (query.KnownExeNames.Count == 0
            && string.IsNullOrWhiteSpace(query.InstallDirectory)
            && !gameProcessTracker.HasLiveTrackedProcess)
        {
            return Task.FromResult<GameProcessTerminationResult?>(
                new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []));
        }

        return RunBoundedProcessScanAsync(
            token => gameProcessTracker.TerminateGameProcessesAsync(query, token),
            cancellationToken);
    }

    private static RunningGameQuery CreateRunningGameQuery(LauncherStatusSnapshot snapshot) =>
        RunningGameQuery.FromInstallation(
            snapshot.LocalGame.GameConfig,
            snapshot.Remote.GameConfig,
            snapshot.LocalGame.GamePath);

    private static Task<T?> RunBoundedProcessScanAsync<T>(
        Func<CancellationToken, Task<T>> scan,
        CancellationToken cancellationToken) where T : class =>
        BoundedProcessScan.RunAsync(scan, BoundedProcessScan.DefaultScanTimeout, cancellationToken);
}
