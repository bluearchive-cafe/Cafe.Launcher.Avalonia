using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>下载计划准备阶段的产物。预检失败或零差异时直接返回终态。</summary>
internal sealed record DownloadPlanPreparation(
    string? GamePath,
    GameConfigResponse? GameConfig,
    DownloadPlan? Plan,
    CdnConfigResponse? CdnConfig,
    int SpeedLimitBytesPerSec,
    RunningGameQuery RunningQuery,
    GameDownloadResult? TerminalResult)
{
    public static DownloadPlanPreparation Finish(GameDownloadResult result) =>
        new(null, null, null, null, 0, new RunningGameQuery([]), result);
}

/// <summary>
/// Prepares a download/repair plan: validates remote config and target path, checks for
/// running game processes, persists the resumable checkpoint, resolves CDN and manifest diff,
/// handles the zero-diff fast path, and enforces disk-space and write-probe gates.
/// </summary>
internal sealed class DownloadPlanPreparer
{
    private readonly LauncherApiClient apiClient;
    private readonly YostarGameProfile gameProfile;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly IGameInstallationPath installationPath;
    private readonly IDiskSpaceService diskSpaceService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly ManifestDiffCalculator diffCalculator;
    private readonly DownloadExecutor downloadExecutor;
    private readonly DownloadCheckpointStore checkpointStore;
    private readonly IGameProcessTracker gameProcessTracker;
    private readonly InstallationStateCommitter stateCommitter;
    private readonly LauncherStatusSnapshot snapshot;
    private readonly DownloadOperationProfile profile;
    private readonly Action<GameOperationProgress> progress;

    /// <summary>Initializes the preparer with session collaborators.</summary>
    public DownloadPlanPreparer(
        LauncherApiClient apiClient,
        YostarGameProfile gameProfile,
        ILocalInstallationStateStore localInstallationStateStore,
        IGameInstallationPath installationPath,
        IDiskSpaceService diskSpaceService,
        ILauncherDiagnostics diagnostics,
        ManifestDiffCalculator diffCalculator,
        DownloadExecutor downloadExecutor,
        DownloadCheckpointStore checkpointStore,
        IGameProcessTracker gameProcessTracker,
        InstallationStateCommitter stateCommitter,
        LauncherStatusSnapshot snapshot,
        DownloadOperationProfile profile,
        Action<GameOperationProgress> progress)
    {
        this.apiClient = apiClient;
        this.gameProfile = gameProfile;
        this.localInstallationStateStore = localInstallationStateStore;
        this.installationPath = installationPath;
        this.diskSpaceService = diskSpaceService;
        this.diagnostics = diagnostics;
        this.diffCalculator = diffCalculator;
        this.downloadExecutor = downloadExecutor;
        this.checkpointStore = checkpointStore;
        this.gameProcessTracker = gameProcessTracker;
        this.stateCommitter = stateCommitter;
        this.snapshot = snapshot;
        this.profile = profile;
        this.progress = progress;
    }

    /// <summary>
    /// 下载前准备：解析安装路径、读取本地安装状态、写入 checkpoint、解析 CDN、
    /// 构建 diff 计划，并依次通过「磁盘空间」「目录可写」两道闸口。
    /// </summary>
    public async Task<DownloadPlanPreparation> PrepareDownloadPlanAsync(
        LauncherSettings settings,
        GameConfigResponse gameConfig,
        GameOperationKind operationKind,
        Action<string> reportGamePath,
        CancellationToken activeToken)
    {
        if (string.IsNullOrWhiteSpace(gameConfig.GameLatestVersion)
            || string.IsNullOrWhiteSpace(gameConfig.GameLatestFilePath)
            || string.IsNullOrWhiteSpace(gameConfig.GameStartExeName))
        {
            return DownloadPlanPreparation.Finish(new GameDownloadResult.RemoteConfigurationIncomplete(profile.Operation));
        }

        var speedLimitBytesPerSec = DownloadSpeedLimits.ToBytesPerSecond(settings.DownloadSpeedLimit);
        if (string.IsNullOrWhiteSpace(settings.GamePath))
        {
            return DownloadPlanPreparation.Finish(new GameDownloadResult.PathMissing(profile.Operation));
        }

        var gamePath = installationPath.NormalizeGamePath(settings.GamePath);
        reportGamePath(gamePath);
        GamePathValidator.EnsureGameDirectoryName(gamePath, gameProfile.GameFolderName);
        Directory.CreateDirectory(gamePath);

        var localGame = await localInstallationStateStore.ReadAsync(gamePath, activeToken).ConfigureAwait(false);
        var runningQuery = RunningGameQuery.FromInstallation(localGame.GameConfig, gameConfig, gamePath);
        var gameRunning = await FindRunningGameFailureAsync(runningQuery, activeToken).ConfigureAwait(false);
        if (gameRunning is not null)
        {
            return DownloadPlanPreparation.Finish(gameRunning);
        }

        await checkpointStore.SaveAsync(new DownloadTaskState
        {
            Version = gameConfig.GameLatestVersion,
            Basis = gameConfig.GameLatestFilePath,
            GamePath = gamePath,
            IsRepair = profile.IsRepair,
            PatchUrlGroup = settings.PatchUrlGroup,
            StartedAt = DateTimeOffset.Now.ToString("O")
        }, activeToken);

        progress(GameOperationProgressFactory.CreateProgress(
            operationKind,
            profile.CheckStage,
            -1));

        var cdnConfig = snapshot.Remote.CdnConfig
            ?? await apiClient.GetCdnConfigAsync(
                settings.PatchUrlGroup,
                activeToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cdnConfig.PrimaryCdn) || string.IsNullOrWhiteSpace(cdnConfig.BackUpCdn))
        {
            return DownloadPlanPreparation.Finish(new GameDownloadResult.CdnConfigurationIncomplete(profile.Operation));
        }

        var downloadPlan = await profile.BuildPlanAsync(
            diffCalculator,
            gamePath,
            localGame,
            gameConfig,
            settings.PatchUrlGroup,
            progress,
            activeToken).ConfigureAwait(false);

        if (downloadPlan.NeedDownload.Count == 0 && downloadPlan.NeedDelete.Count == 0)
        {
            await diagnostics.MessageAsync(
                "GameDownload",
                "Manifest diff: 0 files changed (already current)", CancellationToken.None).ConfigureAwait(false);
            var alreadyCurrentResult = new GameDownloadResult.NoChanges(profile.Operation);

            // 现有安装状态与将要提交的内容完全一致时，提交是纯粹的重写；
            // 跳过它让 Program Files 等只读位置下的“仅检查更新”安静通过。
            if (InstallationStateCommitter.MatchesCommit(
                gameProfile.Tag,
                localGame,
                gameConfig,
                downloadPlan.ManifestFiles))
            {
                return DownloadPlanPreparation.Finish(alreadyCurrentResult);
            }

            // 确需提交时探测目录可写性，与下载路径的闸口保持一致，
            // 给出本地化的权限指引而非裸 I/O 异常。
            if (!DirectoryWriteProbe.CanWrite(gamePath))
            {
                return await StopForWriteDeniedAsync(gamePath, affectedCount: 0).ConfigureAwait(false);
            }

            // 这条提交同样往安装目录里写两个状态文件（game-launcher-config.json 与
            // manifest.json），所以「写入之前复查」这道闸门也适用于它（ADR-032）：计划阶段
            // 到这里的间隔不一定短——差异计算要逐一比对哈希——期间从桌面快捷方式把游戏起来
            // 就没人拦了（2026-09-15 复核轮）。
            var runningBeforeCommit = await FindRunningGameFailureAsync(
                runningQuery, activeToken).ConfigureAwait(false);
            if (runningBeforeCommit is not null)
            {
                return DownloadPlanPreparation.Finish(runningBeforeCommit);
            }

            await stateCommitter.CommitAsync(
                gamePath,
                gameConfig,
                downloadPlan.ManifestFiles,
                activeToken).ConfigureAwait(false);
            return DownloadPlanPreparation.Finish(alreadyCurrentResult);
        }

        // 这两条是「安装/更新到底干了多少」的唯一书面凭据，因此走 Info 而不是 Debug
        // （2026-09-29 反馈轮）：用户导出的日志默认是 information 级，而「秒过的安装」恰恰
        // 只有这一行能解释——它当时被级别过滤掉了，排查只能靠猜。
        var affectedCount = downloadPlan.NeedDownload.Count + downloadPlan.NeedDelete.Count;
        var plannedDownloadBytes = downloadPlan.NeedDownload.Sum(item => item.SizeBytes);
        await diagnostics.MessageAsync(
            "GameDownload",
            $"Manifest diff: {downloadPlan.NeedDownload.Count} to download ({plannedDownloadBytes} bytes),"
            + $" {downloadPlan.NeedDelete.Count} to delete",
            CancellationToken.None).ConfigureAwait(false);

        var isFreshInstall = snapshot.RuntimeState == LauncherRuntimeState.NotInstalled;
        var requiredBytes = diskSpaceService.ResolveRequiredBytes(
            isFreshInstall,
            plannedDownloadBytes,
            gameConfig.DecompressionSize);
        // 可续传的 .tmp 已占用磁盘，只为剩余字节申请空间；首次安装的额外预留仍保留。
        // 与下载进度共用下载器的长度规则，避免把将被丢弃的超长临时文件计作可复用数据。
        var reusableBytes = downloadExecutor.GetReusableDownloadedBytes(gamePath, downloadPlan.NeedDownload);
        requiredBytes = Math.Max(0, requiredBytes - reusableBytes);
        var diskCheck = diskSpaceService.Check(gamePath, requiredBytes);
        progress(new GameOperationProgress
        {
            OperationKind = operationKind,
            Stage = GameOperationStage.DiskCheck,
            RequiredDiskBytes = diskCheck.RequiredBytes,
            AvailableDiskBytes = diskCheck.AvailableBytes,
            IsRunning = true,
            CanStop = true
        });
        if (!diskCheck.HasEnoughSpace)
        {
            await diagnostics.MessageAsync(
                "GameDownload",
                $"path: {gamePath}{Environment.NewLine}required: {FileSizeFormatter.Format(diskCheck.RequiredBytes)}{Environment.NewLine}available: {(diskCheck.AvailableBytes.HasValue ? FileSizeFormatter.Format(diskCheck.AvailableBytes.Value) : "--")}",
                CancellationToken.None).ConfigureAwait(false);
            return DownloadPlanPreparation.Finish(
                new GameDownloadResult.InsufficientDiskSpace(profile.Operation, diskCheck, affectedCount));
        }

        // 下载前探测目录可写性：权限不足时立即失败并给出明确指引，
        // 避免大流量下载完成后才在落盘阶段报 UnauthorizedAccessException。
        if (!DirectoryWriteProbe.CanWrite(gamePath))
        {
            return await StopForWriteDeniedAsync(gamePath, affectedCount).ConfigureAwait(false);
        }

        return new DownloadPlanPreparation(
            gamePath,
            gameConfig,
            downloadPlan,
            cdnConfig,
            speedLimitBytesPerSec,
            runningQuery,
            TerminalResult: null);
    }

    /// <summary>计划阶段与写入边界共用同一进程复查，扫描超时也拒绝写入（ADR-032）。</summary>
    public async Task<GameDownloadResult?> FindRunningGameFailureAsync(
        RunningGameQuery query,
        CancellationToken activeToken)
    {
        var block = await BoundedProcessScan.FindBlockAsync(gameProcessTracker, query, activeToken).ConfigureAwait(false);
        return block is null ? null : new GameDownloadResult.ProcessBlocked(profile.Operation, block);
    }

    /// <summary>
    /// 写探测失败时的统一收尾：记日志并以本地化 FileAccessDenied 停止。
    /// 零差异提交路径与下载路径共用，避免两处闸口漂移。
    /// </summary>
    private async Task<DownloadPlanPreparation> StopForWriteDeniedAsync(
        string gamePath,
        int affectedCount)
    {
        await diagnostics.MessageAsync(
            "GameDownload",
            $"Write probe failed: {gamePath}",
            CancellationToken.None).ConfigureAwait(false);
        return DownloadPlanPreparation.Finish(new GameDownloadResult.AccessDenied(profile.Operation, gamePath, affectedCount));
    }
}
