using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// Executes game operations at the service layer — launch, install/update,
/// repair, uninstall, and download state control. The journey owns the rules;
/// this seam owns the pipelines behind them, one fake for tests instead of
/// three parallel workflow adapters.
/// </summary>
internal interface IGameOperationExecutor
{
    /// <summary>Gets whether a download or repair workflow is currently running.</summary>
    bool IsDownloadRunning { get; }

    /// <summary>Gets whether the active download workflow is paused.</summary>
    bool IsPaused { get; }

    /// <summary>Raised when the underlying download workflow starts or stops running.</summary>
    event Action? IsRunningChanged;

    /// <summary>Starts the game and returns validation and runtime evidence for the journey to present.</summary>
    Task<GameLaunchResult> LaunchAsync(
        GameOperationAttempt attempt,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the full installation manifest size; null means the preview is unavailable.</summary>
    Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>Installs or updates the game using the supplied status snapshot.</summary>
    Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>Runs a confirmed repair for the supplied status snapshot.</summary>
    Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress);

    /// <summary>
    /// Attempts to resume persisted work while respecting cancellation. A matching session reports
    /// its operation kind before preflight I/O, preserving its identity even when preparation fails.
    /// </summary>
    Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken);

    /// <summary>Validates uninstall eligibility for the supplied game path.</summary>
    Task<GameUninstallResult> ValidateUninstallAsync(string gamePath);

    /// <summary>
    /// 游戏目录与可选受管兼容环境的实测大小（ADR-046）。展示用；与删除共用目标计算。
    /// </summary>
    Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot);

    /// <summary>Runs a confirmed uninstall for the supplied status snapshot.</summary>
    Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<GameOperationProgress> progress);

    /// <summary>Stops work with the named intent: user stop discards the persisted checkpoint, application exit keeps it for resume.</summary>
    void Stop(DownloadStopReason reason);

    /// <summary>Pauses active installation work.</summary>
    void Pause();

    /// <summary>Resumes active installation work.</summary>
    void Resume();

    /// <summary>
    /// Scans for running processes belonging to the game configured in <paramref name="snapshot"/>.
    /// Returns null when the bounded scan times out.
    /// </summary>
    Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Terminates the tracked host process (if alive) and every running process belonging to the
    /// game configured in <paramref name="snapshot"/>. Returns null when the bounded operation times out.
    /// </summary>
    Task<GameProcessTerminationResult?> TerminateGameAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default);
}
