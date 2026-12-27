using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameRuntime;

internal sealed class GameUninstallService : IGameUninstallService
{
    private readonly YostarGameProfile gameProfile;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly IGameInstallationPath installationPath;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly DownloadCheckpointStore checkpointStore;
    private readonly IGameProcessTracker gameProcessTracker;
    private readonly IGameShortcutService? shortcutService;
    private readonly GameCompatibilityPaths compatibilityPaths;

    public GameUninstallService(
        YostarGameProfile gameProfile,
        ILocalInstallationStateStore localInstallationStateStore,
        ILauncherDiagnostics diagnostics,
        IGameInstallationPath installationPath,
        DownloadCheckpointStore checkpointStore,
        IGameProcessTracker gameProcessTracker,
        GameCompatibilityPaths compatibilityPaths,
        IGameShortcutService? shortcutService = null)
    {
        this.gameProfile = gameProfile;
        this.localInstallationStateStore = localInstallationStateStore;
        this.installationPath = installationPath;
        this.diagnostics = diagnostics;
        this.checkpointStore = checkpointStore;
        this.gameProcessTracker = gameProcessTracker;
        this.shortcutService = shortcutService;
        this.compatibilityPaths = compatibilityPaths;
    }

    /// <summary>确认框展示的安装目录与受管兼容环境大小；展示统计不指导文件删除。</summary>
    public Task<UninstallFootprint> MeasureFootprintAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var (gameRoot, managedPrefixRoot) = ResolveCleanupTargets(
            installationPath.NormalizeGamePath(snapshot.LocalGame.GamePath ?? ""));
        return Task.Run(() => new UninstallFootprint(
            DirectorySizeProbe.Measure(gameRoot), DirectorySizeProbe.Measure(managedPrefixRoot),
            ResolveKeptPrefixPath(snapshot, gameRoot, UninstallScope.GameDirectory),
            ResolveKeptPrefixPath(snapshot, gameRoot, UninstallScope.GameDirectoryAndManagedCompatibility)), cancellationToken);
    }

    /// <summary>删除整个游戏目录，可额外清除受管兼容环境；进度覆盖清单外资源及目录项。</summary>
    public async Task<GameUninstallResult> UninstallAsync(
        LauncherStatusSnapshot snapshot,
        UninstallScope scope,
        Action<UninstallProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var admission = GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot);
        return admission.Attempt is { } attempt
            ? await UninstallAsync(attempt, scope, progress, cancellationToken).ConfigureAwait(false)
            : new GameUninstallResult.Rejected();
    }

    public async Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt, UninstallScope scope, Action<UninstallProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.Uninstall);
        var gamePath = installationPath.NormalizeGamePath(snapshot.LocalGame.GamePath ?? "");
        try
        {
            var (failure, state) = await ValidateLocalInstallationAsync(gamePath, cancellationToken).ConfigureAwait(false);
            if (failure is not null)
            {
                return failure;
            }

            // 所有目标先过守卫：额外清理目标被拒绝时，游戏目录也不能先删一半。
            _ = GamePathValidator.GetSafePath(gamePath, ".");
            var targets = ResolveDeletionTargets(gamePath, scope);
            foreach (var target in targets)
            {
                DirectoryTreeDeleter.EnsureDeletable(target.Path, target.AllowedRoot);
            }

            progress(new UninstallProgress(UninstallStage.Scanning, 0));
            var plan = await Task.Run(
                () => DirectoryTreeDeleter.CreatePlan(targets, cancellationToken), cancellationToken).ConfigureAwait(false);

            // 扫描也可能耗时数秒；真正删除之前再检查整族进程，避免使用确认或扫描前的过期答复。
            var gameRunning = await FindRunningGameFailureAsync(state!.GameConfig, gamePath, cancellationToken)
                .ConfigureAwait(false);
            if (gameRunning is not null)
            {
                return gameRunning;
            }

            var gate = new PercentProgressGate();
            void ReportDeletion(DirectoryDeletionProgress update)
            {
                // 95% 以前是目录树处理；最后 5% 留给续传标记与快捷方式，终态前不显示 100%。
                var percent = update.TotalEntries == 0 ? 95 : (int)(update.ProcessedEntries * 95L / update.TotalEntries);
                if (gate.ShouldDeliver(percent))
                {
                    progress(new UninstallProgress(UninstallStage.Deleting, percent, update.ProcessedEntries, update.TotalEntries));
                }
            }

            // 扫描与逐项删除均在线程池执行，不占用 UI 线程；删除时复查属性，不跟随链接。
            var removal = await Task.Run(() => plan.Delete(ReportDeletion, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            progress(new UninstallProgress(UninstallStage.Cleanup, 95));
            await checkpointStore.TryClearAsync(diagnostics, "GameUninstall").ConfigureAwait(false);

            await DeleteDesktopShortcutAsync(snapshot).ConfigureAwait(false);
            var keptPrefixPath = ResolveKeptPrefixPath(snapshot, gamePath, scope);
            if (removal.Leftovers.Count > 0)
            {
                await diagnostics.WarningAsync("GameUninstall",
                    $"Uninstall left {removal.Leftovers.Count} item(s) behind:"
                    + Environment.NewLine + string.Join(Environment.NewLine, removal.Leftovers), CancellationToken.None)
                    .ConfigureAwait(false);
            }

            await diagnostics.MessageAsync("GameUninstall",
                $"Game uninstall completed.{Environment.NewLine}path: {gamePath}{Environment.NewLine}scope: {scope}"
                + $"{Environment.NewLine}entries processed: {plan.TotalEntries}"
                + $"{Environment.NewLine}files removed: {removal.RemovedFiles} ({removal.RemovedBytes} bytes)"
                + $"{Environment.NewLine}leftovers: {removal.Leftovers.Count}", CancellationToken.None).ConfigureAwait(false);
            progress(new UninstallProgress(UninstallStage.Cleanup, 100, plan.TotalEntries, plan.TotalEntries));
            return new GameUninstallResult.Completed(removal, keptPrefixPath);
        }
        catch (InvalidOperationException exception)
        {
            await diagnostics.ErrorAsync("GameUninstall", "Cleanup was refused by the path guards.",
                exception, CancellationToken.None).ConfigureAwait(false);
            return new GameUninstallResult.PathGuardRefused(gamePath);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // 异常文本（英文）只进日志：它是仓库自己的措辞，不该出现在本地化界面上。
            await diagnostics.ErrorAsync("GameUninstall", "Uninstalling the game failed.",
                exception, CancellationToken.None).ConfigureAwait(false);
            return new GameUninstallResult.StorageFailed();
        }
    }

    private (string GameRoot, string ManagedPrefixRoot) ResolveCleanupTargets(string gamePath) =>
        (gamePath, compatibilityPaths.GetDefaultGameCompatibilityRoot(gameProfile.RuntimeId));

    private IReadOnlyList<DirectoryDeletionTarget> ResolveDeletionTargets(string gamePath, UninstallScope scope)
    {
        var (gameRoot, managedPrefixRoot) = ResolveCleanupTargets(gamePath);
        return scope switch
        {
            UninstallScope.GameDirectory => [new DirectoryDeletionTarget(gameRoot, gameRoot)],
            UninstallScope.GameDirectoryAndManagedCompatibility =>
            [
                new DirectoryDeletionTarget(gameRoot, gameRoot),
                new DirectoryDeletionTarget(managedPrefixRoot, compatibilityPaths.GetDefaultCompatibilityRoot())
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null)
        };
    }

    private string? ResolveKeptPrefixPath(LauncherStatusSnapshot snapshot, string gamePath, UninstallScope scope)
    {
        var prefixPath = GameRuntimeConfiguration.FromSettings(snapshot.Settings.GameRuntime).PrefixPath;
        if (string.IsNullOrWhiteSpace(prefixPath) || DirectoryTreeDeleter.IsUnder(prefixPath, gamePath))
        {
            return null;
        }

        var (_, managedPrefixRoot) = ResolveCleanupTargets(gamePath);
        return scope == UninstallScope.GameDirectoryAndManagedCompatibility
            && DirectoryTreeDeleter.IsUnder(prefixPath, managedPrefixRoot) ? null : prefixPath;
    }

    private async Task DeleteDesktopShortcutAsync(LauncherStatusSnapshot snapshot)
    {
        // 只有桌面宿主能识别由旧版本本地化资源生成的快捷方式名。
        if (shortcutService is null)
        {
            return;
        }

        try
        {
            var result = await shortcutService.DeleteDesktopShortcutAsync(snapshot).ConfigureAwait(false);
            if (result.Status is GameShortcutStatus.Deleted or GameShortcutStatus.NotFound)
            {
                await diagnostics.MessageAsync(
                    "GameUninstall",
                    $"Desktop shortcut removal: {result.Status} ({result.Detail})",
                    CancellationToken.None).ConfigureAwait(false);
                return;
            }

            await diagnostics.WarningAsync(
                "GameUninstall",
                $"Desktop shortcut removal did not complete: {result.Status} ({result.Detail})").ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync(
                "GameUninstall",
                $"Desktop shortcut removal failed: {exception.Message}").ConfigureAwait(false);
        }
    }

    /// <summary>卸载的本地预检；损坏的元数据不会指导删除，整目录范围由确认框明确告知。</summary>
    public async Task<GameUninstallResult> ValidateAsync(string gamePath, CancellationToken cancellationToken = default)
    {
        var (failure, state) = await ValidateLocalInstallationAsync(gamePath, cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        var gameRunning = await FindRunningGameFailureAsync(state!.GameConfig, gamePath, cancellationToken)
            .ConfigureAwait(false);
        return gameRunning ?? new GameUninstallResult.Validated();
    }

    private async Task<(GameUninstallResult? Failure, LocalInstallationState? LocalGame)> ValidateLocalInstallationAsync(
        string gamePath,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(gamePath))
        {
            return (new GameUninstallResult.PathMissing(gamePath), null);
        }

        if (IsSystemProtectPath(gamePath))
        {
            return (new GameUninstallResult.PathProtected(gamePath), null);
        }

        try
        {
            GamePathValidator.EnsureGameDirectoryName(gamePath, gameProfile.GameFolderName);
        }
        catch (InvalidOperationException)
        {
            return (new GameUninstallResult.InvalidDirectoryName(gameProfile.GameFolderName), null);
        }

        var localGame = await localInstallationStateStore.ReadAsync(gamePath, cancellationToken).ConfigureAwait(false);
        if (localGame.Kind == LocalInstallationStateKind.IoFailure)
        {
            return (new GameUninstallResult.StateReadFailed(), null);
        }

        if (localGame.Kind == LocalInstallationStateKind.Corrupted)
        {
            return (null, localGame);
        }

        if (localGame.Kind != LocalInstallationStateKind.Valid
            || string.IsNullOrWhiteSpace(localGame.GameConfig?.Version)
            || string.IsNullOrWhiteSpace(localGame.GameConfig?.Name))
        {
            return (new GameUninstallResult.MetadataMissing(LauncherPaths.GameConfigFileName), null);
        }

        return (null, localGame);
    }

    /// <summary>
    /// 「游戏是不是在跑」这道闸门（ADR-032）在本类的入口：预检与删除前的复查共用它，正文在
    /// <see cref="BoundedProcessScan"/>，与下载／安装／修复侧的判据、报法不会分叉。返回 null 表示
    /// 放行；本地配置不可用时从游戏档案取得已知家族，不依赖联网也不跳过检查。
    /// </summary>
    private async Task<GameUninstallResult?> FindRunningGameFailureAsync(
        GameLauncherConfig? gameConfig,
        string installDirectory,
        CancellationToken cancellationToken)
    {
        // 元数据损坏时也要能离线检查整族进程；可信的游戏档案提供已知宿主与客户端名，
        // 不从损坏的 JSON 猜名字，更不能因取不到远端配置而跳过运行检查。
        var launchConfig = string.IsNullOrWhiteSpace(gameConfig?.Name)
            ? new GameLauncherConfig
            {
                Name = gameProfile.GameLauncherExecutableFileName,
                Params = [gameProfile.GameExecutableFileName]
            }
            : gameConfig;
        var query = RunningGameQuery.FromInstallation(launchConfig, null, installDirectory);
        var block = await BoundedProcessScan.FindBlockAsync(gameProcessTracker, query, cancellationToken).ConfigureAwait(false);
        return block is null ? null : new GameUninstallResult.ProcessBlocked(block);
    }

    private static bool IsSystemProtectPath(string path) =>
        IsSystemProtectPath(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>系统保护路径判定；userProfile 可注入以覆盖 HOME 指向根目录等容器边界。</summary>
    internal static bool IsSystemProtectPath(string path, string? userProfile)
    {
        // Port of v1.7.2 isSystemProtectPath (out/main/index.js:612-658).
        var fullPath = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // v1.7.2: statSync fails → path does not exist → protect (index.js:645-648).
        if (!Directory.Exists(fullPath) && !File.Exists(fullPath))
        {
            return true;
        }

        // v1.7.2: drive root regex /^[a-zA-Z]:\\$/ → protect (index.js:651-653).
        var root = Path.GetPathRoot(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var protectedPaths = new[]
        {
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("SystemDrive") ?? "",
            Environment.GetEnvironmentVariable("SystemRoot") ?? "",
        };

        // v1.7.2: app.getPath("home") parent dir (line 627).
        // HOME="/"（或空 HOME）时没有可保护的父目录；userProfile 本身仍由上面的列表保护。
        var userProfileParent = string.IsNullOrWhiteSpace(userProfile)
            ? null
            : Path.GetDirectoryName(userProfile);

        return protectedPaths
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => Path.GetFullPath(item).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .Any(item => string.Equals(fullPath, item, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(userProfileParent)
                && string.Equals(
                    fullPath,
                    Path.GetFullPath(userProfileParent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase));
    }
}
