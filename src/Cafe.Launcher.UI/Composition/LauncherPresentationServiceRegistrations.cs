using System;
using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Composition;

/// <summary>
/// 表现层（UI 程序集）的服务登记入口。宿主只调用本方法与 Core 的 <c>AddLauncherCore</c>，
/// 不再逐个命名表现层内部类型——那些类型对宿主保持 <c>internal</c>，
/// 「宿主引用 UI 内部实现」这类耦合在编译期就不可能再出现。
/// </summary>
public static class LauncherPresentationServiceRegistrations
{
    /// <summary>
    /// 登记表现层服务。调用顺序：宿主先 <c>AddLauncherCore</c>，再调用本方法；
    /// 容器构建后最先解析 <see cref="LauncherPresentationSession"/>，由它拉入 UI 与 Core 依赖，
    /// 从而在 Microsoft DI 按解析逆序释放时先析构表现层、再析构 Core。
    /// </summary>
    /// <param name="services">目标 DI 服务集合。</param>
    /// <param name="launcherDataRoot">组合根解析一次的数据根。</param>
    /// <param name="buildIdentity">宿主注入的构建标识（版本/提交/构建时间/配置）。</param>
    /// <param name="existingLogger">pre-DI 阶段建立的日志器：整进程共用同一条 Serilog 管道。</param>
    /// <returns>当前服务集合，便于链式调用。</returns>
    public static IServiceCollection AddLauncherPresentationServices(
        this IServiceCollection services,
        LauncherDataRoot launcherDataRoot,
        LauncherBuildIdentity buildIdentity,
        UnifiedLogger? existingLogger = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(launcherDataRoot);
        ArgumentNullException.ThrowIfNull(buildIdentity);

        var dataRoot = launcherDataRoot;

        // ── 叶子服务（无参构造、无外部依赖） ──────────
        services.AddSingleton<SystemCultureSnapshot>();
        services.AddSingleton<LocalizationService>();
        services.AddSingleton<ToastService>();
        services.AddSingleton<PresentationEnvironment>();

        // 若外部已传入 pre-DI 阶段的日志器则直接复用，确保整进程（崩溃处理与应用日志）
        // 共用同一条 Serilog 管道。
        if (existingLogger is not null)
            services.AddSingleton(existingLogger);
        else
            services.AddSingleton(_ => new UnifiedLogger(dataRoot.LogDirectory, buildIdentity));
        services.AddSingleton<LogViewerDialogViewModel>();
        services.AddSingleton<LogExportDialogViewModel>();

        services.AddSingleton(_ => new CrashReportStore(
            dataRoot,
            CrashReportStore.DefaultFallbackDirectory,
            buildIdentity));
        services.AddSingleton<ICrashReportLocator>(sp => sp.GetRequiredService<CrashReportStore>());
        services.AddSingleton<SetupWizardViewModel>();
        services.AddSingleton<ResourcePanelService>();

        services.AddSingleton<WindowFilePickerService>();
        services.AddSingleton<VideoThumbnailService>();
        services.AddSingleton<IFilePickerService>(sp =>
            sp.GetRequiredService<WindowFilePickerService>());
        services.AddSingleton<WindowMetricsService>();
        services.AddSingleton<IWindowMetricsService>(sp =>
            sp.GetRequiredService<WindowMetricsService>());

        // ── 含依赖的服务 ────────────────────────────────────
        services.AddSingleton<ResourcePanelUidService>();
        services.AddSingleton<SettingsEditor>();
        // 已保存设置落盘后的观察者：Core 的写入协调器在事务锁内等待它把归一化值
        // 同步到编辑器（UI 线程编排留在编辑器里）。
        services.AddSingleton<ISavedSettingsObserver>(sp => sp.GetRequiredService<SettingsEditor>());
        services.AddSingleton<SettingsOptionsViewModel>();
        // 主题应用器由 SettingsAppearanceViewModel 构造依赖，按解析逆序释放时会晚于消费它的 VM 退订。
        services.AddSingleton<ThemeApplier>();
        services.AddSingleton<SettingsAppearanceViewModel>();
        services.AddSingleton<SettingsGameRuntimeViewModel>();
        // 会话看护构造依赖 IGameProcessTracker 并订阅其退出事件：跟踪器先于看护被解析，
        // 容器按解析逆序释放时看护先于跟踪器析构，退订不会落在已释放的订阅源上。诊断缝用来记录扫描超时。
        services.AddSingleton<IGameSessionMonitor, GameSessionMonitor>();
        // 快捷方式本地化显示名由表现层提供给 Core 的 GameShortcutService。
        services.AddSingleton(sp =>
        {
            var localizer = sp.GetRequiredService<LocalizationService>();
            return new GameShortcutDisplayNames(
                () => localizer.T(LocalizationKeys.GameDisplayName),
                () =>
                [
                    localizer.LookupForLanguage(LauncherLanguages.English, LocalizationKeys.GameDisplayName) ?? "",
                    localizer.LookupForLanguage(LauncherLanguages.SimplifiedChinese, LocalizationKeys.GameDisplayName) ?? "",
                    localizer.LookupForLanguage(LauncherLanguages.TraditionalChinese, LocalizationKeys.GameDisplayName) ?? "",
                    localizer.LookupForLanguage(LauncherLanguages.Japanese, LocalizationKeys.GameDisplayName) ?? ""
                ]);
        });
        services.AddSingleton<IGameOperationExecutor, GameOperationExecutor>();

        services.AddSingleton<IErrorHandlingService, ErrorHandlingService>();
        // 更新结果的呈现只有这一个实现：手动检查与启动检查都用它，差异只由 trigger 决定。
        services.AddSingleton<LauncherUpdatePresenter>();

        // ── 需释放的服务（IDisposable） ─────────────────────────────────
        // 容器按解析逆序释放已创建的服务，从而保证 HttpClientFactory 在所有客户端与下载服务释放完毕前保持存活。
        services.AddSingleton<ResourcePanelApiClient>();

        // ── ViewModel（单窗口桌面应用，全部注册为单例） ─────────
        services.AddSingleton<SettingsCoreServices>();
        services.AddSingleton<SettingsFeatureChildren>();
        services.AddSingleton<SettingsPresentationServices>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ResourcePanelViewModel>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<BackgroundViewModel>();
        services.AddSingleton<RemoteContentViewModel>();
        services.AddSingleton(sp => new DialogsViewModel(
            sp.GetRequiredService<LauncherProductProfile>(),
            sp.GetRequiredService<LocalizationService>(),
            sp.GetRequiredService<NoticeStateService>(),
            sp.GetRequiredService<SetupWizardViewModel>(),
            sp.GetRequiredService<ILauncherDiagnostics>(),
            sp.GetRequiredService<PresentationEnvironment>().InvokeOnUiAsync,
            sp.GetRequiredService<ISponsorPromptStateService>()));
        services.AddSingleton(sp => new GameOperationsViewModel(
            new GameOperationBackends(
                sp.GetRequiredService<IGameOperationExecutor>(),
                sp.GetRequiredService<IGameShortcutService>(),
                sp.GetRequiredService<IGameSessionMonitor>(),
                sp.GetRequiredService<ILauncherSettingsService>(),
                sp.GetRequiredService<IGameWindowStateService>(),
                sp.GetRequiredService<GameMigrationService>(),
                sp.GetRequiredService<SettingsEditor>()),
            new GameOperationPresentationServices(
                sp.GetRequiredService<LocalizationService>(),
                sp.GetRequiredService<ToastService>(),
                sp.GetRequiredService<ILauncherDiagnostics>(),
                sp.GetRequiredService<ShellViewModel>(),
                sp.GetRequiredService<DialogsViewModel>(),
                sp.GetRequiredService<IErrorHandlingService>(),
                sp.GetRequiredService<IWindowMetricsService>(),
                sp.GetRequiredService<PresentationEnvironment>().DelayBeforeWindowActionAsync)));
        services.AddSingleton<IGameOperationActivity>(sp =>
            sp.GetRequiredService<GameOperationsViewModel>());
        services.AddSingleton(sp => new ToastHostViewModel(
            sp.GetRequiredService<ToastService>(),
            sp.GetRequiredService<LocalizationService>(),
            sp.GetRequiredService<ILauncherDiagnostics>(),
            sp.GetRequiredService<PresentationEnvironment>().InvokeOnUiAsync,
            sp.GetRequiredService<PresentationEnvironment>().DelayAsync));
        services.AddSingleton(sp => new WindowChromeViewModel(
            sp.GetRequiredService<LauncherProductProfile>(),
            sp.GetRequiredService<YostarGameProfile>(),
            sp.GetRequiredService<LauncherDataRoot>(),
            sp.GetRequiredService<SettingsViewModel>(),
            sp.GetRequiredService<DialogsViewModel>(),
            sp.GetRequiredService<IGameOperationActivity>(),
            sp.GetRequiredService<PresentationEnvironment>().OpenExternalUrl,
            sp.GetRequiredService<PresentationEnvironment>().OpenDirectory));
        services.AddSingleton<ModalHostViewModel>();
        services.AddSingleton<ShellPresentationFamily>();
        services.AddSingleton<ShellSessionState>();
        services.AddSingleton<ShellMotionController>();
        services.AddSingleton<ShellSnapshotApplier>();
        services.AddSingleton<ShellStartupUpdateChecker>();
        services.AddSingleton<ShellSelfUpdateFlow>();
        services.AddSingleton<ShellSettingsCoordinator>();
        services.AddSingleton<ShellLifecycle>();
        services.AddSingleton(sp => new MaintenanceNotificationScheduler(
            sp.GetRequiredService<LauncherDataRoot>(),
            sp.GetRequiredService<LocalizationService>(),
            TimeProvider.System));
        services.AddSingleton<IMaintenanceNotificationCoordinator>(sp => new MaintenanceNotificationCoordinator(
            new EventCalendarService(sp.GetRequiredService<IRemoteHttpTransport>(), sp.GetRequiredService<LauncherDataRoot>()),
            sp.GetRequiredService<MaintenanceNotificationScheduler>(),
            TimeProvider.System));
        services.AddSingleton<LauncherToolsViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<SystemTrayActions>();

        // 生命周期门面：宿主只通过它与表现层交互（窗口/VM/托盘由它自己构造）。
        // 构造函数保持 internal，因此由本程序集的登记入口完成装配。
        services.AddSingleton(sp => new LauncherPresentationSession(
            sp.GetRequiredService<LauncherProductProfile>(),
            sp.GetRequiredService<MainWindowViewModel>(),
            sp.GetRequiredService<WindowFilePickerService>(),
            sp.GetRequiredService<WindowMetricsService>(),
            sp.GetRequiredService<ILauncherDiagnostics>(),
            sp.GetRequiredService<ILauncherSettingsService>(),
            sp.GetRequiredService<ISavedSettingsWriter>(),
            sp.GetRequiredService<LocalizationService>(),
            sp.GetRequiredService<IErrorHandlingService>(),
            sp.GetRequiredService<SystemTrayActions>()));

        return services;
    }
}
