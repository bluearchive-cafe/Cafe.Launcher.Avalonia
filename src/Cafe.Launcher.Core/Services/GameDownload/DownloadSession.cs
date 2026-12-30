using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 封装单次下载或修复操作的完整生命周期：从保存检查点、准备计划、磁盘检查、
/// 并发下载、校验重试到本地安装状态提交，并独立管理取消、暂停与检查点清理语义。
/// </summary>
internal sealed class DownloadSession : IDisposable
{
    private const int MaxInstallVerificationRetry = 3;

    private readonly LauncherApiClient apiClient;
    private readonly ILauncherSettingsService settingsService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly DownloadExecutor downloadExecutor;
    private readonly DownloadCheckpointStore checkpointStore;
    private readonly InstallationStateCommitter stateCommitter;
    private readonly DownloadPlanPreparer planPreparer;
    private readonly LauncherStatusSnapshot snapshot;
    private readonly DownloadOperationProfile profile;
    private readonly Action<GameOperationProgress> progress;
    private readonly object pauseLock = new();
    private TaskCompletionSource? pauseTcs;
    private int disposed;

    /// <summary>获取本次下载会话自有的取消令牌源。</summary>
    public CancellationTokenSource CancellationTokenSource { get; }
    private int stopReason;

    /// <summary>任何终局出口都丢弃检查点；唯一例外是生命周期退出保留供续传。</summary>
    private bool ShouldDiscardCheckpointAtExit =>
        (DownloadStopReason)Volatile.Read(ref stopReason) != DownloadStopReason.ApplicationExit;

    /// <summary>获取会话当前是否正处于暂停状态。</summary>
    public bool IsPaused
    {
        get
        {
            lock (pauseLock)
            {
                return pauseTcs is not null;
            }
        }
    }

    /// <summary>初始化下载会话及其独立的暂停与取消状态。</summary>
    public DownloadSession(
        DownloadSessionContext context,
        LauncherStatusSnapshot snapshot,
        DownloadOperationProfile profile,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        apiClient = context.ApiClient;
        settingsService = context.SettingsService;
        diagnostics = context.Diagnostics;
        checkpointStore = context.CheckpointStore;
        this.snapshot = snapshot;
        this.profile = profile;
        this.progress = progress;
        CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var diffCalculator = new ManifestDiffCalculator(
            context.RemoteManifestService,
            context.LocalInstallationStateStore,
            context.Crc64Service);
        downloadExecutor = new DownloadExecutor(
            context.FileDownloadService,
            context.Crc64Service,
            context.TransportSource,
            context.Diagnostics,
            GetPauseTaskSnapshot,
            () => IsPaused);
        stateCommitter = new InstallationStateCommitter(context.LocalInstallationStateStore);
        planPreparer = new DownloadPlanPreparer(
            context,
            diffCalculator,
            downloadExecutor,
            stateCommitter,
            snapshot,
            profile,
            progress);
    }

    /// <summary>执行已配置的安装、更新或修复流程，直至到达终态结果。</summary>
    /// <remarks>
    /// 检查点只在操作在飞时存在：任何终局出口（成功、各类失败、用户停止）都在
    /// 出口处单点清除，唯一例外是生命周期退出（ApplicationExit）保留供下次启动
    /// 续传。去留判定依据停止原因而非异常类型——在飞操作可能以任意异常浮出，
    /// 若在逐个 catch 里清查，二者一旦分叉就会静默丢掉可续传状态。
    /// </remarks>
    public async Task<GameDownloadResult> RunAsync()
    {
        GameDownloadResult result;
        Exception? cleanupFailure = null;
        try
        {
            result = await RunCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            if (ShouldDiscardCheckpointAtExit)
            {
                cleanupFailure = await checkpointStore.TryClearAsync(diagnostics, "GameDownload").ConfigureAwait(false);
            }
        }

        // 用户主动停止承诺丢弃检查点；若已提交安装或因其他原因失败，则保留主要结果。
        return result is GameDownloadResult.Stopped && cleanupFailure is not null
            ? new GameDownloadResult.FileOperationFailed(profile.Operation, cleanupFailure.Message)
            : result;
    }

    private async Task<GameDownloadResult> RunCoreAsync()
    {
        var activeToken = CancellationTokenSource.Token;
        var operationKind = profile.Kind;
        string? gamePath = null;

        try
        {
            // 恢复展示依赖进度事件获知检查点的操作类型。
            // 在预检 I/O 前先发出初始进度，确保早期失败时仍能按原操作类型重试。
            progress(GameOperationProgressFactory.CreateProgress(operationKind, GameOperationStage.Idle, -1));
            var settings = await settingsService.ReadAsync(activeToken).ConfigureAwait(false);
            var gameConfig = snapshot.Remote.GameConfig
                ?? await apiClient.GetGameConfigAsync(activeToken).ConfigureAwait(false);
            var preparation = await planPreparer.PrepareDownloadPlanAsync(
                settings,
                gameConfig,
                operationKind,
                value => gamePath = value,
                activeToken).ConfigureAwait(false);
            if (preparation.TerminalResult is { } terminal)
            {
                return terminal;
            }

            return await RunDownloadVerifyLoopAsync(
                preparation,
                settings.ProxyMode,
                operationKind,
                activeToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (activeToken.IsCancellationRequested)
        {
            progress(GameOperationProgressFactory.CreateProgress(operationKind, GameOperationStage.Stopped, 0));
            return new GameDownloadResult.Stopped(profile.Operation);
        }
        catch (IOException exception) when (exception.HResult == unchecked((int)0x80070070))
        {
            await diagnostics.ErrorAsync("GameDownload", exception, CancellationToken.None).ConfigureAwait(false);
            return new GameDownloadResult.InsufficientDiskSpace(profile.Operation);
        }
        catch (UnauthorizedAccessException exception)
        {
            await diagnostics.ErrorAsync("GameDownload", exception, CancellationToken.None).ConfigureAwait(false);
            return new GameDownloadResult.AccessDenied(profile.Operation, gamePath);
        }
        catch (IOException exception)
        {
            await diagnostics.ErrorAsync("GameDownload", exception, CancellationToken.None).ConfigureAwait(false);
            return new GameDownloadResult.FileOperationFailed(profile.Operation, exception.Message);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
        {
            await diagnostics.ErrorAsync("GameDownload", exception, CancellationToken.None).ConfigureAwait(false);
            return new GameDownloadResult.NetworkFailed(profile.Operation, exception.Message);
        }
        catch (Exception exception)
        {
            await diagnostics.ErrorAsync(
                "GameDownload",
                exception,
                CancellationToken.None);
            return new GameDownloadResult.UnexpectedFailure(profile.Operation, exception.Message);
        }
    }

    /// <summary>执行「下载 → 安装 → 校验」重试循环，直至全部通过或验证预算耗尽。</summary>
    private async Task<GameDownloadResult> RunDownloadVerifyLoopAsync(
        DownloadPlanPreparation preparation,
        string proxyMode,
        GameOperationKind operationKind,
        CancellationToken activeToken)
    {
        var gamePath = preparation.GamePath!;
        var downloadPlan = preparation.Plan!;
        var cdnConfig = preparation.CdnConfig!;
        var currentDownloadList = downloadPlan.NeedDownload;
        var affectedCount = currentDownloadList.Count + downloadPlan.NeedDelete.Count;
        // 跨验证轮次累积的已验证哈希：安装阶段据此跳过对已验证文件的
        // 重复整读哈希（失败重试时此前每轮都会重哈希全部文件）。
        var verifiedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var retry = 0; retry <= MaxInstallVerificationRetry; retry++)
        {
            await diagnostics.DebugAsync(
                "GameDownload",
                $"Install verification retry {retry + 1}/{MaxInstallVerificationRetry}, {currentDownloadList.Count} files", CancellationToken.None).ConfigureAwait(false);
            activeToken.ThrowIfCancellationRequested();
            var roundVerified = await downloadExecutor.DownloadFilesAsync(
                gamePath,
                cdnConfig,
                downloadPlan.Source,
                currentDownloadList,
                proxyMode,
                preparation.SpeedLimitBytesPerSec,
                operationKind,
                progress,
                activeToken).ConfigureAwait(false);
            foreach (var entry in roundVerified)
            {
                verifiedHashes[entry.Key] = entry.Value;
            }

            // 写入边界复查：计划阶段的进程检查仅反映开始时刻的状态，而下载可能持续数分钟，
            // 期间用户可能从外部启动游戏。下载阶段只写 .tmp，从此处起才会删除和替换安装目录中的真实文件，
            // 因此在首处写入前再次复查进程。若命中则返回失败而非 Stopped：.tmp 会保留在磁盘上，
            // 用户关闭游戏后重试可继续利用已有字节（检查点仍按终局语义丢弃，仅应用退出时保留续传）。
            var gameRunning = await planPreparer.FindRunningGameFailureAsync(
                preparation.RunningQuery,
                activeToken).ConfigureAwait(false);
            if (gameRunning is not null)
            {
                return gameRunning;
            }

            ManifestFileRemover.DeleteAll(gamePath, downloadPlan.NeedDelete, cancellationToken: activeToken);

            progress(GameOperationProgressFactory.CreateProgress(operationKind, GameOperationStage.FileCheck, 0));
            var failedFiles = await downloadExecutor.InstallDownloadedFilesAsync(
                gamePath,
                downloadPlan.ManifestFiles,
                currentDownloadList,
                verifiedHashes,
                downloadPlan.PlannedHashes,
                null,
                activeToken, progress, operationKind).ConfigureAwait(false);

            if (failedFiles.Count == 0)
            {
                var gameConfig = preparation.GameConfig
                    ?? throw new InvalidOperationException("Game config was resolved during planning.");
                await stateCommitter.CommitAsync(
                    gamePath,
                    gameConfig,
                    downloadPlan.ManifestFiles,
                    activeToken).ConfigureAwait(false);
                progress(GameOperationProgressFactory.CreateProgress(
                    operationKind,
                    profile.CompletedStage,
                    100));
                await diagnostics.MessageAsync(
                    profile.LogCategory,
                    $"path: {gamePath}{Environment.NewLine}version: {gameConfig.GameLatestVersion}",
                    CancellationToken.None).ConfigureAwait(false);
                return new GameDownloadResult.Completed(profile.Operation, affectedCount);
            }

            if (retry < MaxInstallVerificationRetry)
            {
                progress(new GameOperationProgress
                {
                    OperationKind = operationKind,
                    Stage = GameOperationStage.VerificationRetry,
                    FailedFileCount = failedFiles.Count,
                    RetryAttempt = retry + 1,
                    RetryLimit = MaxInstallVerificationRetry,
                    IsRunning = true,
                    CanStop = true
                });
            }

            currentDownloadList = failedFiles.Select(file => new ManifestFile
            {
                Path = file.Path,
                Size = file.Size,
                Hash = file.Hash
            }).ToList();
        }

        progress(new GameOperationProgress
        {
            OperationKind = operationKind,
            Stage = GameOperationStage.VerificationFailed,
            FailedFileCount = currentDownloadList.Count,
            IsRunning = true,
            CanStop = true
        });
        return new GameDownloadResult.VerificationFailed(profile.Operation, affectedCount, currentDownloadList.Count);
    }

    /// <summary>暂停会话，直到 <see cref="Resume"/> 释放暂停闸门。</summary>
    public void Pause()
    {
        lock (pauseLock)
        {
            pauseTcs ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // 显式弃等而非 LogSync：本方法在 UI 点击路径上，保持非阻塞入队语义
        // （async sink 队列满时丢弃并经 SelfLog 报告而非阻塞）；DebugAsync 内部吞掉全部异常，
        // 弃等的 Task 不会产生未观察异常。
        _ = diagnostics.DebugAsync("GameDownload", "Download paused");
    }

    /// <summary>恢复已暂停的会话，使后续下载任务继续执行。</summary>
    public void Resume()
    {
        ResetPauseState();
        // 同 Pause()：UI 点击路径上显式弃等，不退回阻塞的 LogSync。
        _ = diagnostics.DebugAsync("GameDownload", "Download resumed");
    }

    private Task GetPauseTaskSnapshot()
    {
        lock (pauseLock)
        {
            return pauseTcs?.Task ?? Task.CompletedTask;
        }
    }

    private void ResetPauseState()
    {
        lock (pauseLock)
        {
            pauseTcs?.TrySetResult();
            pauseTcs = null;
        }
    }

    /// <summary>
    /// 停止会话。停止原因在取消触发前一次性写入并原子生效：用户停止在取消
    /// 处理时丢弃持久化检查点，生命周期退出保留它供下次启动续传——外层
    /// 不再需要在 Stop 之前预置任何标志。
    /// </summary>
    public void Stop(DownloadStopReason reason)
    {
        Volatile.Write(ref stopReason, (int)reason);
        try
        {
            CancellationTokenSource.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 会话 RunAsync 的 finally 已完成收尾并释放 CTS 后，并发的 Stop/Dispose 只需保持幂等。
        }

        ResetPauseState();
    }

    /// <summary>释放会话持有的取消令牌源并解除暂停闸门。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        ResetPauseState();
        CancellationTokenSource.Dispose();
    }

    /// <summary>
    /// 判断现有本地安装状态是否已与将要提交的内容完全一致（版本、manifest basis、
    /// 启动配置与全部文件清单）。一致时提交是纯粹的重写，可安全跳过。
    /// </summary>
    internal static bool LocalInstallationStateMatchesCommit(
        string gameTag,
        LocalInstallationState localGame,
        GameConfigResponse gameConfig,
        IReadOnlyList<ManifestFile> files) =>
        InstallationStateCommitter.MatchesCommit(gameTag, localGame, gameConfig, files);
}
