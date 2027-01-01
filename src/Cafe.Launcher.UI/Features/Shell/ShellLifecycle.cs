using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 壳层生命周期协调器：负责刷新闸门、关键/补充快照加载、关窗停机排空与跨功能接线启停。
/// 会话状态、动效、快照应用、启动更新检查、自更新与设置写入分别由独立的 DI 协作者承担。
/// </summary>
internal sealed class ShellLifecycle : IDisposable
{
    /// <summary>当壳层呈现状态发生变化时触发。</summary>
    public event Action? PresentationChanged;

    /// <summary>当保存的状态详情设置改变了壳层呈现模式后触发。</summary>
    public event Action? StatusDetailModeChanged;

    private static readonly TimeSpan SelfUpdateShutdownWaitTimeout = TimeSpan.FromSeconds(5);

    private readonly ILauncherStatusSnapshotService launcherStatusSnapshotService;
    private readonly ILauncherSettingsService settingsService;
    private readonly LocalizationService localizer;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly IErrorDiagnostics errorHandling;
    private readonly ShellSessionState sessionState;
    private readonly ShellMotionController motionController;
    private readonly ShellSnapshotApplier snapshotApplier;
    private readonly ShellStartupUpdateChecker startupUpdateChecker;
    private readonly ShellSelfUpdateFlow selfUpdateFlow;
    private readonly ShellSettingsCoordinator settingsCoordinator;
    private readonly ShellViewModel shell;
    private readonly BackgroundViewModel background;
    private readonly RemoteContentViewModel remoteContent;
    private readonly GameOperationsViewModel operations;
    private readonly SettingsViewModel settings;
    private readonly WindowChromeViewModel windowChrome;

    private readonly ShellRefreshCoordinator refreshCoordinator;
    private readonly SavedSettingsFollowThrough savedSettingsFollowThrough;
    private readonly ShellStartup startup;
    private readonly ShellPresentationWiring presentationWiring;
    private bool isBusy;

    /// <summary>获取正在进行的启动更新检查任务，便于测试无需依赖延时即可同步等待。</summary>
    public Task PendingStartupUpdateCheck => refreshCoordinator.PendingAfterLoadWork;

    /// <summary>初始化壳层生命周期依赖，并订阅本地化失败与动效变更回调。</summary>
    public ShellLifecycle(
        ILauncherStatusSnapshotService launcherStatusSnapshotService,
        ILauncherSettingsService settingsService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics,
        IErrorDiagnostics errorHandling,
        ShellSessionState sessionState,
        ShellMotionController motionController,
        ShellSnapshotApplier snapshotApplier,
        ShellStartupUpdateChecker startupUpdateChecker,
        ShellSelfUpdateFlow selfUpdateFlow,
        ShellSettingsCoordinator settingsCoordinator,
        ShellPresentationFamily family)
    {
        this.launcherStatusSnapshotService = launcherStatusSnapshotService;
        this.settingsService = settingsService;
        this.localizer = localizer;
        this.diagnostics = diagnostics;
        this.errorHandling = errorHandling;
        this.sessionState = sessionState;
        this.motionController = motionController;
        this.snapshotApplier = snapshotApplier;
        this.startupUpdateChecker = startupUpdateChecker;
        this.selfUpdateFlow = selfUpdateFlow;
        this.settingsCoordinator = settingsCoordinator;
        shell = family.Shell;
        background = family.Background;
        remoteContent = family.RemoteContent;
        operations = family.Operations;
        settings = family.Settings;
        windowChrome = family.WindowChrome;

        localizer.LocalizationFailure += OnLocalizationFailure;
        motionController.MotionChanged += OnMotionStateChanged;

        refreshCoordinator = new ShellRefreshCoordinator(
            LoadHostStateAsync,
            AfterLoadAsync,
            LoadSupplementalAsync);
        savedSettingsFollowThrough = new SavedSettingsFollowThrough(
            family,
            localizer,
            sessionState,
            motionController,
            cancellationToken => RefreshAsync(cancellationToken));
        startup = new ShellStartup(
            RefreshAsync,
            sessionState,
            motionController,
            settingsCoordinator,
            savedSettingsFollowThrough,
            family.Dialogs);
        presentationWiring = new ShellPresentationWiring(
            family,
            savedSettingsFollowThrough,
            startup,
            localizer,
            new ShellWiringActions(
                snapshotApplier.PreviewAppearanceAsync,
                HandleOperationsRefreshRequestedAsync,
                SwitchSourceThenOpenPanelAsync,
                ResetSettingsFromSettingsPageAsync,
                ConfirmCloseBehaviorAsync,
                OnStatusDetailModeChanged,
                OnDecemberEighthEasterEggChanged,
                selfUpdateFlow.Begin,
                selfUpdateFlow.Apply,
                selfUpdateFlow.Cancel));

        presentationWiring.Wire();
        ApplyInitialLanguage();
    }

    /// <summary>获取壳层当前是否正在处理操作。</summary>
    public bool IsBusy => isBusy;

    /// <summary>获取当前是否生效减弱动效。</summary>
    public bool IsMotionReduced => motionController.IsMotionReduced;

    /// <summary>通过加载设置与启动器状态完成壳层的首次初始化。</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // 上一次自更新残留在 %TEMP% 的 helper 副本此刻没有属主(helper 只在主
        // 进程退出后短暂存活),启动时清掉;仍在运行的例外靠文件锁幸免。
        selfUpdateFlow.CleanupAbandonedHelpers();
        StartDecemberEighthDateWatch();
        return startup.InitializeAsync(cancellationToken);
    }

    /// <summary>启动幂等的本地午夜日期监听，用于 12 月 8 日彩蛋切换。</summary>
    public void StartDecemberEighthDateWatch() =>
        shell.StartDecemberEighthDateWatch(refreshCoordinator.LifetimeToken, OnDecemberEighthDateWatchError);

    /// <summary>当用户选择跟随系统动效时重新应用系统动效偏好。</summary>
    public void RefreshSystemMotionPreference() => motionController.RefreshSystemPreference();

    /// <summary>重新核对本地日历日期以更新 12 月 8 日彩蛋状态。</summary>
    public void RefreshDecemberEighthEasterEggDate() =>
        shell.RefreshDecemberEighthEasterEggDate();

    /// <summary>在启动器快照尚不存在前应用初始自动语言。</summary>
    public void ApplyInitialLanguage() => startup.ApplyInitialLanguage();

    /// <summary>
    /// 首启分支的动效偏好由 <see cref="ShellStartup"/> 在向导显示前按默认配置应用,
    /// 参见该模块的规则说明。
    /// </summary>
    public void ApplyFirstLaunchMotionPreference()
    {
        StartDecemberEighthDateWatch();
        startup.ApplyFirstLaunchMotionPreference();
    }

    /// <summary>重新加载启动器状态并更新所有依赖的呈现模型。</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await refreshCoordinator.RefreshAsync(resumePersistedDownload: true, cancellationToken);
    }

    /// <summary>
    /// 在刷新闸门内加载设置与启动器状态并应用到所有依赖呈现模型，返回快照是否加载成功。
    /// </summary>
    private async Task<bool> LoadHostStateAsync(CancellationToken refreshToken)
    {
        SetPresentationState(ref isBusy, true);
        shell.IsBusy = true;
        var supplementalOwnsRemoteLoading = false;
        try
        {
            var (settingsForLanguage, canEdit) = await settingsService.ReadForEditingAsync(refreshToken);
            refreshToken.ThrowIfCancellationRequested();
            var refreshedSettings = canEdit && settings.Editor.TryRefreshSnapshot(settingsForLanguage);
            motionController.Apply(settingsForLanguage);
            sessionState.ApplyLanguage(settingsForLanguage.Language);
            if (refreshedSettings)
            {
                settings.Appearance.Load(settingsForLanguage);
                settings.Appearance.ApplyFrom(settingsForLanguage);
            }

            shell.SetLoading();
            remoteContent.BeginLoading(settingsForLanguage.ShowRemoteContentCard);

            // 先只等关键状态（本地安装 + game/config + cdn/config），运营/公告/社媒在后台补齐。
            var snapshot = await launcherStatusSnapshotService.LoadEssentialAsync(refreshToken);
            refreshToken.ThrowIfCancellationRequested();
            sessionState.CurrentSnapshot = snapshot;
            await snapshotApplier.ApplyEssentialSnapshotAsync(snapshot, settingsForLanguage, refreshToken);
            shell.StartupError = null;
            supplementalOwnsRemoteLoading = true;
            return true;
        }
        catch (OperationCanceledException) when (refreshToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            shell.SetRefreshError(settings.Editor.GetSavedSnapshot().PatchUrlGroup);
            operations.SetIdlePanels(sessionState.CurrentSnapshot);
            shell.StartupError = new(localizer.T(LocalizationKeys.LauncherCoreRefreshFailed),
                ErrorDiagnostics.UserMessage(localizer, LocalizationKeys.LauncherCoreRefreshFailed, exception),
                localizer.T(LocalizationKeys.LauncherRecoveryAdvice), ErrorDiagnostics.Describe(exception));
            await errorHandling.RecordAsync("Launcher core refresh failed.", exception);
            return false;
        }
        finally
        {
            if (!sessionState.IsDisposed)
            {
                if (!supplementalOwnsRemoteLoading)
                {
                    remoteContent.EndLoading();
                }

                shell.IsBusy = false;
                SetPresentationState(ref isBusy, false);
            }
        }
    }

    /// <summary>在壳层可交互后加载非关键的远端补充内容。</summary>
    private Task LoadSupplementalAsync(CancellationToken cancellationToken) =>
        snapshotApplier.LoadSupplementalAsync(cancellationToken, refreshCoordinator.LifetimeToken);

    /// <summary>执行加载后收尾工作，并返回启动更新检查任务。</summary>
    private async Task<Task> AfterLoadAsync(bool resumePersistedDownload, CancellationToken refreshToken)
    {
        if (resumePersistedDownload)
        {
            await operations.ResumePersistedDownloadAsync(refreshToken);
        }

        return startupUpdateChecker.TryCheckAsync(refreshCoordinator.LifetimeToken);
    }

    /// <summary>封闭操作入口并取消生命周期工作，等待刷新、自更新准备与游戏操作收尾后才允许宿主释放依赖。</summary>
    public async Task PrepareForShutdownAsync()
    {
        Task pendingRefreshes = refreshCoordinator.BeginShutdown();
        Task pendingOperations = operations.PrepareForShutdownAsync();
        refreshCoordinator.CancelLifetime();
        selfUpdateFlow.Cancel();
        await Task.WhenAll(
            pendingOperations,
            refreshCoordinator.WaitForShutdownWorkAsync(pendingRefreshes),
            selfUpdateFlow.WaitForInFlightAsync(SelfUpdateShutdownWaitTimeout));
    }

    /// <summary>应用单份已持久化设置快照的派生效果。</summary>
    public Task HandleSettingsSavedAsync(LauncherSettings savedSettings)
    {
        ArgumentNullException.ThrowIfNull(savedSettings);
        var handoff = savedSettingsFollowThrough.Apply(savedSettings);
        return savedSettingsFollowThrough.CompleteAsync(handoff);
    }

    /// <summary>保存完成的安装向导设置、应用对应语言并刷新壳层。</summary>
    public Task HandleSetupWizardCompletedAsync(LauncherSettings newSettings) =>
        startup.HandleSetupWizardCompletedAsync(newSettings);

    /// <summary>切换已确认的资源面板下载源并打开资源面板。</summary>
    public Task SwitchSourceThenOpenPanelAsync() =>
        settingsCoordinator.SwitchSourceThenOpenPanelAsync(HandleSettingsSavedAsync);

    /// <summary>恢复默认设置并保留已同意的协议版本。</summary>
    public async Task ResetSettingsFromSettingsPageAsync()
    {
        try
        {
            await settingsCoordinator.ResetSettingsFromSettingsPageAsync(HandleSettingsSavedAsync);
            settings.SaveError = null;
        }
        catch (Exception exception)
        {
            settings.SaveError = localizer.T(LocalizationKeys.SettingsSaveFailed);
            await errorHandling.RecordAsync("Settings reset failed.", exception);
        }
    }

    /// <summary>处理首次关闭窗口弹窗的确认结果：按需保存偏好后执行所选关闭动作。</summary>
    public async Task ConfirmCloseBehaviorAsync(string closeBehavior, bool rememberChoice)
    {
        if (rememberChoice)
        {
            await settingsCoordinator.SaveCloseBehaviorAsync(closeBehavior);
        }

        windowChrome.ApplyCloseBehaviorChoice(closeBehavior);
    }

    /// <summary>在游戏操作结束后刷新壳层状态，并按模式决定是否恢复持久化下载。</summary>
    public async Task HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode mode)
    {
        await refreshCoordinator.RefreshAsync(
            resumePersistedDownload: mode != GameOperationsRefreshMode.SkipPersistedResume);
    }

    /// <summary>为当前壳层生命周期订阅一次跨功能事件。</summary>
    public void Wire() => presentationWiring.Wire();

    /// <summary>移除由 <see cref="Wire"/> 建立的跨功能事件订阅。</summary>
    public void Unwire() => presentationWiring.Unwire();

    /// <summary>将 Escape 键交给当前活动模态处理，返回是否有模态消费了该按键。</summary>
    public bool TryHandleEscape() => presentationWiring.TryDispatchEscape();

    /// <summary>取消订阅生命周期回调并释放由生命周期持有的资源。</summary>
    public void Dispose()
    {
        if (sessionState.IsDisposed) return;
        sessionState.IsDisposed = true;

        Task pendingRefreshes = refreshCoordinator.BeginShutdown();
        refreshCoordinator.CancelLifetime();
        selfUpdateFlow.Dispose();
        Unwire();
        operations.StopOperation(GameOperationStopIntent.ProcessExit);
        localizer.LocalizationFailure -= OnLocalizationFailure;
        motionController.MotionChanged -= OnMotionStateChanged;

        Task pendingWork = refreshCoordinator.WaitForShutdownWorkAsync(pendingRefreshes);
        if (pendingWork.IsCompleted)
        {
            DisposeLifetimeResources();
        }
        else
        {
            _ = pendingWork.ContinueWith(
                _ => DisposeLifetimeResources(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private void DisposeLifetimeResources() => refreshCoordinator.Dispose();

    private void OnMotionStateChanged() => PresentationChanged?.Invoke();

    private void OnLocalizationFailure(object? sender, LocalizationFailureEventArgs eventArgs)
    {
        // 资源加载本身失败，避免递归访问本地化服务。
        shell.StartupError = new("Localization unavailable", "Language resources could not be loaded.",
            "Restart the launcher or repair the installation.", ErrorDiagnostics.Describe(eventArgs.Exception));
        _ = errorHandling.RecordAsync(
            "Localization resources could not be loaded.",
            eventArgs.Exception);
    }

    private void OnStatusDetailModeChanged()
    {
        StatusDetailModeChanged?.Invoke();
    }

    private void OnDecemberEighthDateWatchError(Exception ex)
    {
        // 背景监听异常只做本地记录，避免未观察任务异常；窗口激活复核仍可兜底刷新日期。
        _ = diagnostics.WarningAsync(
            "Shell",
            $"December 8 midnight watcher stopped unexpectedly: {ErrorDiagnostics.Describe(ex)}",
            CancellationToken.None);
    }

    private void OnDecemberEighthEasterEggChanged()
    {
        _ = RefreshDecemberEighthBackgroundAsync();
    }

    private async Task RefreshDecemberEighthBackgroundAsync()
    {
        var cancellationToken = refreshCoordinator.LifetimeToken;
        try
        {
            await background.RefreshBundledBackgroundAsync(
                settings.Editor.Current,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 停机取消了内置壁纸切换。
        }
        catch (Exception ex)
        {
            await diagnostics.WarningAsync(
                "Background",
                $"Failed to refresh bundled background after date transition: {ErrorDiagnostics.Describe(ex)}",
                CancellationToken.None);
        }
    }

    private void SetPresentationState(ref bool field, bool value)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        PresentationChanged?.Invoke();
    }
}
