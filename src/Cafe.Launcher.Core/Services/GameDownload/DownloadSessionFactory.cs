using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 基于模块的协作者上下文创建下载或修复会话。
/// 上下文负责聚合依赖，各工厂方法仅接收单次运行所需的输入参数。
/// </summary>
internal static class DownloadSessionFactory
{
    /// <summary>
    /// 创建一个可立即执行的下载或修复会话。
    /// </summary>
    internal static DownloadSession Create(
        DownloadSessionContext context,
        LauncherStatusSnapshot snapshot,
        DownloadOperationProfile profile,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken) =>
        new(context, snapshot, profile, progress, cancellationToken);

    /// <summary>
    /// 尝试从持久化检查点恢复会话。
    /// 若检查点不存在或已过期（版本、基础路径、安装路径或补丁分组不匹配），则清理检查点并返回 <see langword="null"/>。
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
