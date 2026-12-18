using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// Presentation-free contract for game download, update, repair, pause, and persisted-resume operations.
/// </summary>
/// <remarks>
/// After a stop or cancellation, <see cref="IsRunning"/> can become <see langword="false"/> while
/// checkpoint handling and resource cleanup are still running. Before shutdown or a new operation,
/// await the original task returned by
/// <see cref="InstallOrUpdateAsync"/>, <see cref="RepairAsync"/>, or <see cref="ResumePersistedAsync"/>.
/// </remarks>
public interface IGameDownloadService
{
    /// <summary>True while a registered session is active, including when paused.</summary>
    bool IsRunning { get; }

    /// <summary>True while the active session has requested a cooperative pause.</summary>
    bool IsPaused { get; }

    /// <summary>Signals registration or removal of the active session. Re-read <see cref="IsRunning"/>.</summary>
    event Action? IsRunningChanged;

    /// <summary>Estimates a fresh installation without starting a session or writing a checkpoint.</summary>
    Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>Runs an admitted installation or update through checkpoint cleanup.</summary>
    Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>Runs an admitted repair through checkpoint cleanup.</summary>
    Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>Resumes a matching checkpoint, returning null if no session should start.</summary>
    Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>Requests cancellation. Only application exit preserves the checkpoint for automatic resume.</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches game operation verb used across C#-only launcher assemblies.")]
    void Stop(DownloadStopReason reason);

    /// <summary>Requests a cooperative pause of active transfers.</summary>
    void Pause();

    /// <summary>Releases the pause on an active session.</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches game operation verb used across C#-only launcher assemblies.")]
    void Resume();
}

/// <summary>
/// Coordinates game download, update, repair, pause, and persisted-resume operations.
/// </summary>
internal sealed class GameDownloadService : IGameDownloadService, IDisposable
{
    /// <summary>Raised when <see cref="IsRunning"/> changes value.</summary>
    public event Action? IsRunningChanged;

    private readonly object activeDownloadLock = new();
    private DownloadSession? activeSession;
    private readonly DownloadSessionContext sessionContext;
    private bool disposed;

    public GameDownloadService(
        YostarGameProfile gameProfile,
        LauncherApiClient apiClient,
        RemoteManifestService remoteManifestService,
        IFileDownloadService fileDownloadService,
        ILocalInstallationStateStore localInstallationStateStore,
        ILauncherSettingsService settingsService,
        IDownloadTransportSource transportSource,
        ICrc64Service crc64Service,
        IDiskSpaceService diskSpaceService,
        ILauncherDiagnostics diagnostics,
        IGameInstallationPath installationPath,
        IGameProcessTracker gameProcessTracker,
        DownloadCheckpointStore checkpointStore)
    {
        sessionContext = new DownloadSessionContext(
            gameProfile, apiClient, remoteManifestService, fileDownloadService, transportSource,
            crc64Service, localInstallationStateStore, settingsService, diskSpaceService, diagnostics,
            installationPath, checkpointStore, gameProcessTracker);
    }

    /// <summary>Reads the fresh-install download size without writing settings, files, or checkpoints.</summary>
    public async Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken)
    {
        var config = snapshot.Remote.GameConfig;
        if (config is null || string.IsNullOrWhiteSpace(config.GameLatestVersion)
            || string.IsNullOrWhiteSpace(config.GameLatestFilePath)) return null;
        var manifest = await sessionContext.RemoteManifestService.GetOptionalManifestAsync(config.GameLatestVersion,
            config.GameLatestFilePath, snapshot.Settings.PatchUrlGroup, cancellationToken).ConfigureAwait(false);
        return manifest?.File.Sum(file => Math.Max(0, file.SizeBytes));
    }

    public async Task<GameDownloadResult> InstallOrUpdateAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var admission = GameOperationAttempt.Evaluate(GameOperation.InstallOrUpdate, snapshot);
        return admission.Attempt is { } attempt
            ? await InstallOrUpdateAsync(attempt, progress, cancellationToken).ConfigureAwait(false)
            : new GameDownloadResult.Rejected(GameOperation.InstallOrUpdate);
    }

    public Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt, Action<GameOperationProgress> progress, CancellationToken cancellationToken = default) =>
        RunSessionAsync(attempt.SnapshotFor(GameOperation.InstallOrUpdate),
            DownloadOperationProfile.ForDownload(), progress, cancellationToken);


    public async Task<GameDownloadResult> RepairAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var admission = GameOperationAttempt.Evaluate(GameOperation.Repair, snapshot);
        return admission.Attempt is { } attempt
            ? await RepairAsync(attempt, progress, cancellationToken).ConfigureAwait(false)
            : new GameDownloadResult.Rejected(GameOperation.Repair);
    }

    public Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt, Action<GameOperationProgress> progress, CancellationToken cancellationToken = default) =>
        RunSessionAsync(attempt.SnapshotFor(GameOperation.Repair),
            DownloadOperationProfile.ForRepair(), progress, cancellationToken);


    /// <summary>
    /// 停止当前下载会话。停止原因随取消一次性传入会话：用户停止丢弃持久化
    /// 检查点，生命周期退出保留它供下次启动续传——调用方无需预置任何标志。
    /// </summary>
    public void Stop(DownloadStopReason reason)
    {
        DownloadSession? session;
        lock (activeDownloadLock)
        {
            session = activeSession;
            if (session is not null)
            {
                activeSession = null;
            }
        }

        if (session is not null)
        {
            session.Stop(reason);
            IsRunningChanged?.Invoke();
            // Only a live session counts as a stop: lifecycle shutdown calls Stop() with no
            // active session, and logging there produced phantom "stopped" entries on every
            // clean exit. The injected logger keeps the line off the process-wide static sink.
            // 显式弃等而非阻塞等待：Stop() 在 UI 点击路径上，sync-over-async 会在
            // Serilog async sink 背压时卡住 UI 线程；DebugAsync 内部吞掉全部异常，
            // 弃等的 Task 不会产生未观察异常。
            _ = sessionContext.Diagnostics.DebugAsync(
                "GameDownload",
                reason == DownloadStopReason.UserRequested
                    ? "Download stopped by user"
                    : "Download stopped for application exit");
        }
    }

    public async Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default)
    {
        if (IsRunning)
        {
            return null;
        }

        var session = await DownloadSessionFactory.TryCreateForResumeAsync(
            sessionContext,
            snapshot,
            progress,
            cancellationToken).ConfigureAwait(false);

        if (session is null)
        {
            return null;
        }

        return await RunRegisteredSessionAsync(session);
    }

    public void Pause()
    {
        DownloadSession? session;
        lock (activeDownloadLock)
        {
            session = activeSession;
        }

        session?.Pause();
    }

    public void Resume()
    {
        DownloadSession? session;
        lock (activeDownloadLock)
        {
            session = activeSession;
        }

        session?.Resume();
    }

    public bool IsPaused
    {
        get
        {
            lock (activeDownloadLock)
            {
                return activeSession?.IsPaused ?? false;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (activeDownloadLock)
            {
                return activeSession is not null
                    && !activeSession.CancellationTokenSource.IsCancellationRequested;
            }
        }
    }

    private async Task<GameDownloadResult> RunSessionAsync(
        LauncherStatusSnapshot snapshot,
        DownloadOperationProfile profile,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var session = DownloadSessionFactory.Create(
            sessionContext,
            snapshot,
            profile,
            progress,
            cancellationToken);
        return await RunRegisteredSessionAsync(session);
    }

    private async Task<GameDownloadResult> RunRegisteredSessionAsync(DownloadSession session)
    {
        var registered = false;
        try
        {
            ReplaceActiveSession(session);
            registered = true;
            IsRunningChanged?.Invoke();
            return await session.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            if (registered)
            {
                if (ClearActiveSession(session))
                {
                    IsRunningChanged?.Invoke();
                }
            }
            else
            {
                session.Dispose();
            }
        }
    }

    private void ReplaceActiveSession(DownloadSession session)
    {
        DownloadSession? previous;
        lock (activeDownloadLock)
        {
            ThrowIfDisposed();
            previous = activeSession;
            activeSession = session;
        }

        // 被新操作取代的旧会话按用户意图处置：丢弃旧检查点，新会话写入自己的。
        previous?.Stop(DownloadStopReason.UserRequested);
    }

    private bool ClearActiveSession(DownloadSession session)
    {
        var cleared = false;
        lock (activeDownloadLock)
        {
            if (ReferenceEquals(activeSession, session))
            {
                activeSession = null;
                cleared = true;
            }
        }

        session.Dispose();
        return cleared;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    public void Dispose()
    {
        DownloadSession? session;
        lock (activeDownloadLock)
        {
            if (disposed) return;
            disposed = true;
            session = activeSession;
            activeSession = null;
        }

        session?.Stop(DownloadStopReason.ApplicationExit);
        session?.Dispose();
        GC.SuppressFinalize(this);
    }
}
