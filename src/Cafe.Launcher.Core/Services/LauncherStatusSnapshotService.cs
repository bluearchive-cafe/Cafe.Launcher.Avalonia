using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

public interface ILauncherStatusSnapshotService
{
    /// <summary>
    /// 聚合启动器状态：读取本地设置、安装状态并请求远程 API，产出驱动壳层刷新的
    /// 单一快照。网络失败不抛出——快照内以降级状态表达（详见实现）。
    /// </summary>
    Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 只读取决定游戏状态与可启动性的关键数据（本地设置、本地安装状态、game/config 与 cdn/config），
    /// 不等待公告、运营横幅与社媒等补充展示端点；这些补充内容由
    /// <see cref="LoadSupplementalRemoteAsync"/> 随后补齐。
    /// </summary>
    Task<LauncherStatusSnapshot> LoadEssentialAsync(CancellationToken cancellationToken = default) =>
        LoadAsync(cancellationToken);

    /// <summary>
    /// 并发读取补充展示端点（base/config、运营资源、社媒资源、installation/config），
    /// 合并进已加载的 <paramref name="snapshot"/>；网络失败只清空对应远端字段。
    /// </summary>
    Task LoadSupplementalRemoteAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

internal sealed class LauncherStatusSnapshotService : ILauncherStatusSnapshotService
{
    /// <summary>
    /// Overall deadline for the concurrent remote reads of each load phase. Each API
    /// call alone retries 3 attempts at a 30s timeout plus backoff (worst case ~92s
    /// before degrading); this budget caps each fan-out so a degraded network surfaces
    /// quickly. Essential and supplemental budgets run independently so a slow
    /// operations/announcement endpoint never delays the essential launch decision.
    /// </summary>
    internal static readonly TimeSpan DefaultRemoteStateBudget = TimeSpan.FromSeconds(30);

    private readonly LauncherApiClient apiClient;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly IGameInstallationPath installationPath;
    private readonly ILauncherSettingsService settingsService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly TimeSpan remoteStateBudget;

    public LauncherStatusSnapshotService(
        LauncherApiClient apiClient,
        ILocalInstallationStateStore localInstallationStateStore,
        IGameInstallationPath installationPath,
        ILauncherSettingsService settingsService,
        ILauncherDiagnostics diagnostics)
        : this(
            apiClient,
            localInstallationStateStore,
            installationPath,
            settingsService,
            diagnostics,
            DefaultRemoteStateBudget)
    {
    }

    internal LauncherStatusSnapshotService(
        LauncherApiClient apiClient,
        ILocalInstallationStateStore localInstallationStateStore,
        IGameInstallationPath installationPath,
        ILauncherSettingsService settingsService,
        ILauncherDiagnostics diagnostics,
        TimeSpan remoteStateBudget)
    {
        this.apiClient = apiClient;
        this.localInstallationStateStore = localInstallationStateStore;
        this.installationPath = installationPath;
        this.settingsService = settingsService;
        this.diagnostics = diagnostics;
        this.remoteStateBudget = remoteStateBudget;
    }

    public async Task<LauncherStatusSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await LoadEssentialAsync(cancellationToken).ConfigureAwait(false);
        await LoadSupplementalRemoteAsync(snapshot, cancellationToken).ConfigureAwait(false);
        return snapshot;
    }

    public async Task<LauncherStatusSnapshot> LoadEssentialAsync(CancellationToken cancellationToken = default)
    {
        var settings = await settingsService.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(settings.GamePath))
        {
            settings.GamePath = installationPath.GetDefaultGamePath();
        }

        using var remoteBudget = CreateRemoteBudget(cancellationToken);
        await diagnostics.DebugAsync("LauncherCore", "LoadEssentialAsync started", CancellationToken.None).ConfigureAwait(false);
        var gameConfigTask = ReadRemoteAsync(
            "game-config",
            () => apiClient.GetGameConfigAsync(remoteBudget.Token),
            cancellationToken);
        var cdnConfigTask = ReadRemoteAsync(
            "cdn-config",
            () => apiClient.GetCdnConfigAsync(
                settings.PatchUrlGroup,
                remoteBudget.Token),
            cancellationToken);
        var localGameTask = localInstallationStateStore.ReadAsync(
            installationPath.NormalizeGamePath(settings.GamePath),
            cancellationToken);

        await Task.WhenAll(gameConfigTask, cdnConfigTask, localGameTask).ConfigureAwait(false);

        var localGame = await localGameTask.ConfigureAwait(false);
        var gameConfig = await gameConfigTask.ConfigureAwait(false);
        var cdnConfig = await cdnConfigTask.ConfigureAwait(false);
        var runtimeState = RuntimeStatePolicy.Resolve(localGame, gameConfig);
        await diagnostics.DebugAsync(
            "LauncherCore",
            $"Essential API outcomes: gameConfig={gameConfig is not null}, cdnConfig={cdnConfig is not null}; RuntimeState resolved: {runtimeState}",
            CancellationToken.None).ConfigureAwait(false);

        return new LauncherStatusSnapshot
        {
            Settings = settings,
            LocalGame = localGame,
            Remote = new LauncherRemoteState
            {
                GameConfig = gameConfig,
                CdnConfig = cdnConfig
            },
            RuntimeState = runtimeState,
            CheckedAt = DateTimeOffset.Now
        };
    }

    public async Task LoadSupplementalRemoteAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        using var remoteBudget = CreateRemoteBudget(cancellationToken);
        var baseConfigTask = ReadRemoteAsync(
            "base-config",
            () => apiClient.GetBaseConfigAsync(remoteBudget.Token),
            cancellationToken);
        var operationsResourceTask = ReadRemoteAsync(
            "operations-resource",
            () => apiClient.GetOperationsResourceAsync(remoteBudget.Token),
            cancellationToken);
        var socialMediaResourceTask = ReadRemoteAsync(
            "social-media-resource",
            () => apiClient.GetSocialMediaResourceAsync(remoteBudget.Token),
            cancellationToken);
        var installationConfigTask = ReadRemoteAsync(
            "installation-config",
            () => apiClient.GetInstallationConfigAsync(remoteBudget.Token),
            cancellationToken);

        await Task.WhenAll(
            baseConfigTask,
            operationsResourceTask,
            socialMediaResourceTask,
            installationConfigTask).ConfigureAwait(false);

        snapshot.Remote.BaseConfig = await baseConfigTask.ConfigureAwait(false);
        snapshot.Remote.OperationsResource = await operationsResourceTask.ConfigureAwait(false);
        snapshot.Remote.SocialMediaResource = await socialMediaResourceTask.ConfigureAwait(false);
        snapshot.Remote.InstallationConfig = await installationConfigTask.ConfigureAwait(false);
        await diagnostics.DebugAsync(
            "LauncherCore",
            $"Supplemental API outcomes: baseConfig={snapshot.Remote.BaseConfig is not null}, operations={snapshot.Remote.OperationsResource is not null}, socialMedia={snapshot.Remote.SocialMediaResource is not null}, installation={snapshot.Remote.InstallationConfig is not null}",
            CancellationToken.None).ConfigureAwait(false);
    }

    private CancellationTokenSource CreateRemoteBudget(CancellationToken cancellationToken)
    {
        var remoteBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        remoteBudget.CancelAfter(remoteStateBudget);
        return remoteBudget;
    }

    private async Task<T?> ReadRemoteAsync<T>(
        string operation,
        System.Func<Task<T>> read,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // title 是 [LogTitle] 标签：这里必须稳定且单一模块，具体的某一项远程读取放进信息里，
            // 同一模块不要混上多个标题（PROJECT_CONVENTIONS §5.2）。
            await diagnostics.ErrorAsync(
                "LauncherCore",
                $"Launcher remote state read failed: {operation}.",
                exception,
                CancellationToken.None).ConfigureAwait(false);
            return default;
        }
    }
}
