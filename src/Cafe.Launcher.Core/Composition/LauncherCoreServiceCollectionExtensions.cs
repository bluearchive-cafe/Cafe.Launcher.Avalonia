using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Core.Composition;

/// <summary>宿主在登记表现层服务前调用此入口，集中登记 Core 服务。</summary>
/// <remarks>
/// 宿主首先解析表现层会话，容器先创建其依赖，再创建使用它们的对象。
/// 容器按捕获可释放对象的逆序清理，因此使用者先于其依赖释放。
/// </remarks>
public static class LauncherCoreServiceCollectionExtensions
{
    /// <param name="launcherDataRoot">
    /// The single process data root, resolved once by the composition root and injected here.
    /// Core never resolves it itself: <c>TestUserDataIsolationTests</c> keeps that resolution
    /// confined to the declared pre-DI sites (ADR-025).
    /// </param>
    /// <param name="gameProfile">
    /// 本构建面向的游戏档案。宿主显式登记它——「这是哪款游戏」是宿主的知识，
    /// Core 不提供静态兜底（写错游戏标识只会被服务端拒绝，本地不会报错）。
    /// </param>
    /// <param name="productProfile">
    /// 本构建的产品档案（产品名、发行通道、自有服务地址）。
    /// </param>
    public static IServiceCollection AddLauncherCore(
        this IServiceCollection services,
        LauncherBuildIdentity buildIdentity,
        LauncherDataRoot launcherDataRoot,
        YostarGameProfile gameProfile,
        LauncherProductProfile productProfile)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(buildIdentity);
        ArgumentNullException.ThrowIfNull(launcherDataRoot);
        ArgumentNullException.ThrowIfNull(gameProfile);
        ArgumentNullException.ThrowIfNull(productProfile);

        services.TryAddSingleton(buildIdentity);
        services.TryAddSingleton(launcherDataRoot);
        services.TryAddSingleton(gameProfile);
        services.TryAddSingleton(productProfile);
        // These services already have a stable, presentation-free dependency
        // closure. Keeping their registration here is significant: UI services
        // registered afterwards are disposed first by the Microsoft DI container.
        // 实现与接口映射到同一实例：这三个服务都持有状态（磁盘空间缓存、按路径的引用计数信号量），
        // 各自注册两份会让表现层拿到另一个实例。
        // 诊断门面：实现从容器里的 UnifiedLogger 惰性构造（宿主/表现层在各自登记阶段把它放进来），
        // 共享静态缝的唯一登记所有方也在这里——AddLauncherCore 是整张对象图的起点，只调用一次。
        services.TryAddSingleton(sp =>
        {
            // 进程日志器通常由组合根在 pre-DI 阶段建好并登记；Core-only 容器（测试、幂等性守卫）
            // 没有它，此时按数据根与身份自建一个，语义与表现层的兜底一致——并由门面持有所有权，
            // 容器释放门面时把这条 Serilog 管道一起关掉。
            if (sp.GetService<UnifiedLogger>() is { } registered)
            {
                LocalDiagnostics.RegisterSharedLogger(registered);
                return new LocalDiagnostics(registered);
            }

            var fallback = new UnifiedLogger(
                sp.GetRequiredService<LauncherDataRoot>().LogDirectory,
                sp.GetRequiredService<LauncherBuildIdentity>());
            LocalDiagnostics.RegisterSharedLogger(fallback);
            return LocalDiagnostics.Owning(fallback);
        });
        services.TryAddSingleton<ILauncherDiagnostics>(sp => sp.GetRequiredService<LocalDiagnostics>());

        // ── HTTP 族（连接池、代理感知传输与官方 API 客户端）─────────────────
        // 偏好闭包按使用时机直接读 Core 持有的已保存快照（ADR-028 / ADR-063）：调用方不必「记得推」，
        // Core-only 容器（测试、辅助宿主）也能在首次访问时惰性水合 settings.json，不依赖表现层。
        services.TryAddSingleton(sp =>
        {
            return new HttpClientFactory(
                sp.GetRequiredService<ProxySettingsService>(),
                () => SavedSettingsSnapshot(sp).EnableHttp2);
        });
        services.TryAddSingleton<IRemoteHttpTransport>(sp =>
            new RemoteHttpTransport(
                sp.GetRequiredService<HttpClientFactory>(),
                sp.GetRequiredService<RemoteHttpUrlValidator>(),
                () => SavedSettingsSnapshot(sp).ProxyMode));
        services.TryAddSingleton<LauncherApiClient>();
        services.TryAddSingleton<RemoteManifestService>();

        TryAddSingletonWithInterface<ICrc64Service, Crc64Service>(services);
        services.TryAddSingleton<DiskSpaceService>();
        TryAddSingletonWithInterface<ILocalInstallationStateStore, LocalInstallationStateStore>(services);
        services.TryAddSingleton<AuthorizationHeaderFactory>();
        services.TryAddSingleton<BestHttpCookieLibraryService>();
        services.TryAddSingleton<PatchUrlGroupService>();
        // 「允许本机/内网地址」同样按使用时机读取已保存快照（ADR-028）；按类型注册会让
        // 容器回退到可选参数的默认值，开关将永远读不到设置。
        services.TryAddSingleton(RemoteHttpUrlValidator.SystemHostResolver);
        services.TryAddSingleton(sp => new RemoteHttpUrlValidator(
            sp.GetRequiredService<RemoteHttpUrlValidator.HostResolver>(),
            allowBlockedNetworkAddresses: () => SavedSettingsSnapshot(sp).AllowBlockedNetworkAddresses));
        services.TryAddSingleton(sp => new LauncherSettingsService(
            sp.GetRequiredService<LauncherDataRoot>(),
            sp.GetService<ILauncherDiagnostics>(),
            buildIdentity: buildIdentity));
        // 已保存设置的唯一写入方（ADR-024 / ADR-063）：权威快照由 Core 的 LauncherSettingsService
        // 持有；表现层按需登记 ISavedSettingsObserver 同步编辑器，Core-only 宿主零观察者也可运行。
        services.TryAddSingleton<ISavedSettingsWriter, SavedSettingsWriter>();
        services.TryAddSingleton<ILauncherSettingsService>(sp => sp.GetRequiredService<LauncherSettingsService>());
        // 代理解析属于后端；连接池（HttpClientFactory）与其传输登记在本文件上方的 HTTP 族里，
        // 偏好闭包按使用时机拉取 Core 持有的已保存快照（ADR-028 / ADR-063）。
        services.TryAddSingleton<ProxySettingsService>();
        services.TryAddSingleton<IActivityStore, ActivityStore>();
        services.TryAddSingleton<NoticeStateService>();
        services.TryAddSingleton<SystemAnimationSettingsProvider>();
        services.TryAddSingleton<GraphicsInfoProbe>();
        services.TryAddSingleton<IProtonBuildDiscovery, ProtonBuildDiscovery>();
        services.TryAddSingleton(sp => new LogExportService(
            sp.GetRequiredService<ILauncherDiagnostics>(),
            sp.GetRequiredService<LauncherDataRoot>(),
            sp.GetService<ICrashReportLocator>(),
            sp.GetService<GraphicsInfoProbe>(),
            sp.GetService<IProtonBuildDiscovery>(),
            sp.GetService<LauncherBuildIdentity>()));
        services.TryAddSingleton<ILauncherStatusSnapshotService, LauncherStatusSnapshotService>();
        services.TryAddSingleton(sp => new RemoteImageStore(
            sp.GetRequiredService<IRemoteHttpTransport>(),
            sp.GetRequiredService<ICrc64Service>(),
            sp.GetRequiredService<LauncherDataRoot>(),
            sp.GetService<ILauncherDiagnostics>(),
            sp.GetService<LauncherBuildIdentity>()));

        // 自更新：检查、宿主信息、下载器、应用器与自更新服务。应用器先于自更新服务注册：
        // 可用性判定（本机是否带 helper）由应用器回答。
        services.TryAddSingleton<ILauncherUpdateService, LauncherUpdateService>();
        services.TryAddSingleton<ILauncherUpdateHostInfoProvider, LauncherUpdateHostInfoProvider>();
        services.TryAddSingleton<LauncherUpdateDownloader>();
        services.TryAddSingleton<ILauncherUpdateApplier, LauncherUpdateApplier>();
        services.TryAddSingleton<ILauncherSelfUpdateService, LauncherSelfUpdateService>();
        services.TryAddSingleton<IFileDownloadService, FileDownloadService>();
        services.TryAddSingleton<IDownloadTransportSource>(sp => new LeaseBackedDownloadTransportSource(
            sp.GetRequiredService<HttpClientFactory>(),
            sp.GetRequiredService<RemoteHttpUrlValidator>(),
            LeaseBackedDownloadTransportSource.DefaultHeaderTimeout));
        // 游戏运行时：进程启动、跟踪、兼容预检、前缀元数据与会话运行器定义。
        services.TryAddSingleton<IGameInstallationPath, GameInstallationPath>();
        services.TryAddSingleton<IProcessLauncher, DefaultProcessLauncher>();
        services.TryAddSingleton<RunnerOutputCapture>();
        services.TryAddSingleton<CompatibilityEnvironmentPrecheck>();
        services.TryAddSingleton<PrefixMetadataStore>();
        services.TryAddSingleton<IGameProcessTracker, GameProcessTracker>();
        services.TryAddSingleton<GameCompatibilityPaths>();
        services.TryAddSingleton<IGameRuntime>(sp => new GameRuntime(
            [GameRunnerDefinition.Native, GameRunnerDefinition.Umu, GameRunnerDefinition.Wine],
            sp.GetRequiredService<IProcessLauncher>(),
            sp.GetRequiredService<IGameProcessTracker>(),
            sp.GetRequiredService<GameCompatibilityPaths>(),
            sp.GetRequiredService<RunnerOutputCapture>(),
            sp.GetRequiredService<CompatibilityEnvironmentPrecheck>(),
            sp.GetRequiredService<PrefixMetadataStore>()));
        services.TryAddSingleton<ManifestValidationService>();
        services.TryAddSingleton<IGameLaunchService, GameLaunchService>();
        services.TryAddSingleton<IGameWindowStateService>(sp =>
            new GameWindowStateService(sp.GetService<ILauncherDiagnostics>()));
        // 下载写入、续传读取与卸载清理必须使用同一份检查点。
        services.TryAddSingleton<DownloadCheckpointStore>();
        services.TryAddSingleton<IGameShortcutService, GameShortcutService>();
        services.TryAddSingleton<DownloadSessionContext>();
        services.TryAddSingleton<IGameDownloadService, GameDownloadService>();
        services.TryAddSingleton<IGameUninstallService, GameUninstallService>();
        return services;
    }

    private static void TryAddSingletonWithInterface<TService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
    {
        services.TryAddSingleton<TImplementation>();
        services.TryAddSingleton<TService>(sp => sp.GetRequiredService<TImplementation>());
    }

    /// <summary>
    /// 偏好闭包共用的一次求值（ADR-028 / ADR-063）：直接读取 Core 持有的已保存快照，
    /// 首次访问时惰性从 settings.json 水合，不再依赖表现层。
    /// </summary>
    private static LauncherSettings SavedSettingsSnapshot(IServiceProvider services) =>
        services.GetRequiredService<LauncherSettingsService>().GetSavedSnapshot();
}
