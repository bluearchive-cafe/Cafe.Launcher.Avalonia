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
    /// <summary>Raised when shell presentation state changes.</summary>
    public event Action? PresentationChanged;

    /// <summary>Raised after a saved status-detail setting changes the shell presentation mode.</summary>
    public event Action? StatusDetailModeChanged;

    private static readonly TimeSpan SelfUpdateShutdownWaitTimeout = TimeSpan.FromSeconds(5);

    private readonly ILauncherStatusSnapshotService launcherStatusSnapshotService;
    private readonly ILauncherSettingsService settingsService;
    private readonly LocalizationService localizer;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly IErrorHandlingService errorHandling;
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

    private readonly ShellRefreshCoordinator refreshCoordinator;
    private readonly SavedSettingsFollowThrough savedSettingsFollowThrough;
    private readonly ShellStartup startup;
    private readonly ShellPresentationWiring presentationWiring;
    private bool isBusy;

    /// <summary>Gets the active startup update check so tests can coordinate without timing delays.</summary>
    public Task PendingStartupUpdateCheck => refreshCoordinator.PendingAfterLoadWork;

    /// <summary>Initializes shell lifecycle dependencies and subscribes localization failure callbacks.</summary>
    public ShellLifecycle(
        ILauncherStatusSnapshotService launcherStatusSnapshotService,
        ILauncherSettingsService settingsService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics,
        IErrorHandlingService errorHandling,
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
                OnStatusDetailModeChanged,
                OnDecemberEighthEasterEggChanged,
                selfUpdateFlow.Begin,
                selfUpdateFlow.Apply,
                selfUpdateFlow.Cancel));

        presentationWiring.Wire();
        ApplyInitialLanguage();
    }

    /// <summary>Gets whether the shell is currently processing an operation.</summary>
    public bool IsBusy => isBusy;

    /// <summary>Gets whether reduced motion is currently effective.</summary>
    public bool IsMotionReduced => motionController.IsMotionReduced;

    /// <summary>Initializes the shell once by loading settings and launcher state.</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // 上一次自更新残留在 %TEMP% 的 helper 副本此刻没有属主(helper 只在主
        // 进程退出后短暂存活),启动时清掉;仍在运行的例外靠文件锁幸免。
        selfUpdateFlow.CleanupAbandonedHelpers();
        StartDecemberEighthDateWatch();
        return startup.InitializeAsync(cancellationToken);
    }

    /// <summary>Starts the idempotent local-midnight date watch for the December 8 Easter egg.</summary>
    public void StartDecemberEighthDateWatch() =>
        shell.StartDecemberEighthDateWatch(refreshCoordinator.LifetimeToken, OnDecemberEighthDateWatchError);

    /// <summary>Reapplies the system motion preference when the user chose the system option.</summary>
    public void RefreshSystemMotionPreference() => motionController.RefreshSystemPreference();

    /// <summary>Re-checks the local calendar date for the December 8 Easter egg.</summary>
    public void RefreshDecemberEighthEasterEggDate() =>
        shell.RefreshDecemberEighthEasterEggDate();

    /// <summary>Applies the initial automatic language before a launcher snapshot exists.</summary>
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

    /// <summary>Reloads launcher state and updates all dependent presentation models.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await refreshCoordinator.RefreshAsync(resumePersistedDownload: true, cancellationToken);
    }

    /// <summary>
    /// Loads settings and launcher state under the refresh gate and applies them
    /// to every dependent presentation model. Returns whether a snapshot loaded.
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
            await errorHandling.HandleErrorAsync("Launcher core refresh failed.", exception,
                new ErrorHandlingOptions { ToastMessage = localizer.F(LocalizationKeys.LauncherCoreRefreshFailed, exception.Message) });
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

    /// <summary>Loads non-critical remote content after the shell has already become interactive.</summary>
    private Task LoadSupplementalAsync(CancellationToken cancellationToken) =>
        snapshotApplier.LoadSupplementalAsync(cancellationToken, refreshCoordinator.LifetimeToken);

    /// <summary>Runs the after-load work and returns the startup update check task.</summary>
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

    /// <summary>Applies the follow-through of one persisted settings snapshot.</summary>
    public Task HandleSettingsSavedAsync(LauncherSettings savedSettings)
    {
        ArgumentNullException.ThrowIfNull(savedSettings);
        var handoff = savedSettingsFollowThrough.Apply(savedSettings);
        return savedSettingsFollowThrough.CompleteAsync(handoff);
    }

    /// <summary>Saves completed wizard settings, applies their language, and refreshes the shell.</summary>
    public Task HandleSetupWizardCompletedAsync(LauncherSettings newSettings) =>
        startup.HandleSetupWizardCompletedAsync(newSettings);

    /// <summary>Switches the confirmed resource-panel source and opens its panel.</summary>
    public Task SwitchSourceThenOpenPanelAsync() =>
        settingsCoordinator.SwitchSourceThenOpenPanelAsync(HandleSettingsSavedAsync);

    /// <summary>Restores default settings and keeps the accepted agreement version.</summary>
    public Task ResetSettingsFromSettingsPageAsync() =>
        settingsCoordinator.ResetSettingsFromSettingsPageAsync(HandleSettingsSavedAsync);

    /// <summary>Refreshes shell state after a game operation and records resume behavior.</summary>
    public async Task HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode mode)
    {
        await refreshCoordinator.RefreshAsync(
            resumePersistedDownload: mode != GameOperationsRefreshMode.SkipPersistedResume);
    }

    /// <summary>Subscribes cross-feature events once for the active shell lifecycle.</summary>
    public void Wire() => presentationWiring.Wire();

    /// <summary>Removes the cross-feature subscriptions established by <see cref="Wire"/>.</summary>
    public void Unwire() => presentationWiring.Unwire();

    /// <summary>Handles Escape for the active modal and returns whether a modal consumed it.</summary>
    public bool TryHandleEscape() => presentationWiring.TryDispatchEscape();

    /// <summary>Unsubscribes lifecycle callbacks and releases lifecycle-owned resources.</summary>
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
        _ = errorHandling.HandleErrorAsync(
            "Localization resources could not be loaded.",
            eventArgs.Exception,
            new ErrorHandlingOptions
            {
                ToastMessage = "Localization unavailable.",
                IncludeExceptionDetails = false
            });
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
            $"December 8 midnight watcher stopped unexpectedly: {ex.Message}",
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
            // Shutdown cancelled the bundled background swap.
        }
        catch (Exception ex)
        {
            await diagnostics.WarningAsync(
                "Background",
                $"Failed to refresh bundled background after date transition: {ex.Message}",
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
