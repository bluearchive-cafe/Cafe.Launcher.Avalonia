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
/// 与表现层无关的游戏下载、更新、修复、暂停及持久化续传服务契约。
/// </summary>
/// <remarks>
/// 停止或取消后，<see cref="IsRunning"/> 可能在检查点处理与资源清理尚未结束时就变为 <see langword="false"/>。
/// 在关闭应用或启动新操作前，应等待
/// <see cref="InstallOrUpdateAsync"/>、<see cref="RepairAsync"/> 或 <see cref="ResumePersistedAsync"/> 返回的原始任务完成。
/// </remarks>
public interface IGameDownloadService
{
    /// <summary>当存在已注册的活动会话（含暂停状态）时为 <see langword="true"/>。</summary>
    bool IsRunning { get; }

    /// <summary>当活动会话已请求协作式暂停时为 <see langword="true"/>。</summary>
    bool IsPaused { get; }

    /// <summary>活动会话注册或移除时触发；订阅方应重新读取 <see cref="IsRunning"/>。</summary>
    event Action? IsRunningChanged;

    /// <summary>估算全新安装所需下载大小，不启动会话也不写入检查点。</summary>
    Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken);

    /// <summary>执行已准入的安装或更新操作，直至完成并清理检查点。</summary>
    Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>执行已准入的修复操作，直至完成并清理检查点。</summary>
    Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>恢复匹配的持久化检查点；若无需启动会话则返回 <see langword="null"/>。</summary>
    Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default);

    /// <summary>请求取消当前会话。仅在应用退出时保留检查点以供下次自动续传。</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches game operation verb used across C#-only launcher assemblies.")]
    void Stop(DownloadStopReason reason);

    /// <summary>请求协作式暂停当前活动传输。</summary>
    void Pause();

    /// <summary>解除当前活动会话的暂停状态。</summary>
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Matches game operation verb used across C#-only launcher assemblies.")]
    void Resume();
}

/// <summary>
/// 协调游戏下载、更新、修复、暂停及持久化续传操作。
/// </summary>
internal sealed class GameDownloadService : IGameDownloadService, IDisposable
{
    /// <summary>当 <see cref="IsRunning"/> 的值发生变化时触发。</summary>
    public event Action? IsRunningChanged;

    private readonly object activeDownloadLock = new();
    private DownloadSession? activeSession;
    private readonly DownloadSessionContext sessionContext;
    private bool disposed;

    public GameDownloadService(DownloadSessionContext sessionContext)
    {
        this.sessionContext = sessionContext;
    }

    /// <summary>读取全新安装的预计下载大小，不修改设置、本地文件或检查点。</summary>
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
            // 仅当存在活动会话时才记录停止日志：应用生命周期退出时也会调用 Stop()，
            // 无活动会话时跳过记录可避免正常退出产生多余日志；通过注入的诊断实例写入以避开静态全局 sink。
            // 显式弃等而非阻塞等待：Stop() 在 UI 点击路径上，保持非阻塞入队语义
            // （async sink 队列满时丢弃并经 SelfLog 报告而非阻塞）；DebugAsync 内部吞掉全部异常，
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
            // 会话释放唯一归这里：Stop/Dispose 只发出停止信号并清空登记，
            // 不能提前 Dispose 仍在收尾的 CancellationTokenSource。
            var cleared = registered && ClearActiveSession(session);
            session.Dispose();
            if (cleared)
            {
                IsRunningChanged?.Invoke();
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
        GC.SuppressFinalize(this);
    }
}
