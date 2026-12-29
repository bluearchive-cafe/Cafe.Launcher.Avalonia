using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 启动编排子模块:持有开始动作的规则 —— 一次性初始化、首启动动效偏好、初始语言,
/// 以及首次向导完成序列(保存 → 应用派生效果 → 隐藏向导 → 跟进完成)。向导订阅由本模块
/// 自接线(Wire/Unwire),因此「首启发生什么」就近可读,不散落在壳协调者中。
/// </summary>
internal sealed class ShellStartup
{
    private readonly Func<CancellationToken, Task> refreshAsync;
    private readonly Action<LauncherSettings> applyMotionSettings;
    private readonly Action<string> applyLanguage;
    private readonly Func<LauncherSettings, Task<LauncherSettings>> saveSettingsAsync;
    private readonly ISavedSettingsFollowThrough followThrough;
    private readonly Action hideSetupWizard;
    private readonly Func<bool> isSetupWizardVisible;
    private readonly SetupWizardViewModel setupWizard;
    private int initialized;

    public ShellStartup(
        Func<CancellationToken, Task> refreshAsync,
        ShellSessionState sessionState,
        ShellMotionController motionController,
        ShellSettingsCoordinator settingsCoordinator,
        ISavedSettingsFollowThrough followThrough,
        DialogsViewModel dialogs)
        : this(
            refreshAsync,
            motionController.Apply,
            sessionState.ApplyLanguage,
            settingsCoordinator.ReplaceAsync,
            followThrough,
            () => dialogs.IsSetupWizardVisible = false,
            () => dialogs.IsSetupWizardVisible,
            dialogs.SetupWizard)
    {
    }

    internal ShellStartup(
        Func<CancellationToken, Task> refreshAsync,
        Action<LauncherSettings> applyMotionSettings,
        Action<string> applyLanguage,
        Func<LauncherSettings, Task<LauncherSettings>> saveSettingsAsync,
        ISavedSettingsFollowThrough followThrough,
        Action hideSetupWizard,
        Func<bool> isSetupWizardVisible,
        SetupWizardViewModel setupWizard)
    {
        this.refreshAsync = refreshAsync;
        this.applyMotionSettings = applyMotionSettings;
        this.applyLanguage = applyLanguage;
        this.saveSettingsAsync = saveSettingsAsync;
        this.followThrough = followThrough;
        this.hideSetupWizard = hideSetupWizard;
        this.isSetupWizardVisible = isSetupWizardVisible;
        this.setupWizard = setupWizard;
    }

    /// <summary>Initializes the shell once by loading settings and launcher state.</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref initialized, 1) == 1)
        {
            return Task.CompletedTask;
        }

        return refreshAsync(cancellationToken);
    }

    /// <summary>
    /// 首启分支不执行 RefreshAsync(设置快照由向导驱动后再加载),但动效偏好必须
    /// 在向导显示前按默认配置(System 档跟随 Windows 动画开关)先行应用,
    /// 否则 IsMotionReduced 停留在字段默认的 true,首启向导全程处于降动效。
    /// </summary>
    public void ApplyFirstLaunchMotionPreference()
    {
        applyMotionSettings(LauncherSettings.CreateDefaults());
    }

    /// <summary>Applies the initial automatic language before a launcher snapshot exists.</summary>
    public void ApplyInitialLanguage() => applyLanguage(LauncherLanguages.Auto);

    /// <summary>Saves completed wizard settings, applies their effects, hides the wizard, and completes the follow-through.</summary>
    public async Task HandleSetupWizardCompletedAsync(LauncherSettings newSettings)
    {
        var savedSettings = await saveSettingsAsync(newSettings);
        var handoff = followThrough.Apply(savedSettings);
        hideSetupWizard();
        await followThrough.CompleteAsync(handoff);
    }

    /// <summary>Subscribes the first-run wizard events this module owns.</summary>
    public void Wire()
    {
        setupWizard.LanguagePreviewRequested += HandleLanguagePreviewRequested;
        setupWizard.SettingsApplied += HandleSettingsApplied;
    }

    /// <summary>Removes the first-run wizard subscriptions established by <see cref="Wire"/>.</summary>
    public void Unwire()
    {
        setupWizard.LanguagePreviewRequested -= HandleLanguagePreviewRequested;
        setupWizard.SettingsApplied -= HandleSettingsApplied;
    }

    private void HandleLanguagePreviewRequested(string language)
    {
        if (isSetupWizardVisible())
        {
            applyLanguage(language);
        }
    }

    private Task HandleSettingsApplied(LauncherSettings newSettings) =>
        HandleSetupWizardCompletedAsync(newSettings);
}
