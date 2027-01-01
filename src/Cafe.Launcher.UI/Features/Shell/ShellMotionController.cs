using System;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 负责减弱动效偏好的解析、系统偏好复核，以及向感知动效的壳层呈现模型扇出同步。
/// </summary>
internal sealed class ShellMotionController
{
    private readonly SystemAnimationSettingsProvider systemAnimationSettingsProvider;
    private readonly SettingsViewModel settings;
    private readonly RemoteContentViewModel remoteContent;
    private readonly SnackbarHostViewModel snackbars;
    private readonly BackgroundViewModel background;
    private bool isMotionReduced = true;
    private bool motionSettingsApplied;

    /// <summary>当实际生效的减弱动效状态变化时触发。</summary>
    public event Action? MotionChanged;

    public ShellMotionController(
        SystemAnimationSettingsProvider systemAnimationSettingsProvider,
        SettingsViewModel settings,
        RemoteContentViewModel remoteContent,
        SnackbarHostViewModel snackbars,
        BackgroundViewModel background)
    {
        this.systemAnimationSettingsProvider = systemAnimationSettingsProvider;
        this.settings = settings;
        this.remoteContent = remoteContent;
        this.snackbars = snackbars;
        this.background = background;
    }

    /// <summary>获取当前是否生效减弱动效。</summary>
    public bool IsMotionReduced => isMotionReduced;

    /// <summary>根据已保存设置解析并应用实际生效的减弱动效偏好。</summary>
    public void Apply(LauncherSettings savedSettings)
    {
        var systemAnimationsEnabled = savedSettings.MotionMode == MotionModes.System
            ? systemAnimationSettingsProvider.GetSystemAnimationsEnabled()
            : null;
        var reduceMotion = MotionSettingsResolver.ShouldReduceMotion(
            savedSettings.MotionMode,
            systemAnimationsEnabled);
        if (motionSettingsApplied && reduceMotion == isMotionReduced)
        {
            return;
        }

        motionSettingsApplied = true;
        if (isMotionReduced != reduceMotion)
        {
            isMotionReduced = reduceMotion;
            MotionChanged?.Invoke();
        }

        remoteContent.ApplyMotionPreference(reduceMotion);
        snackbars.ApplyMotionPreference(reduceMotion);
        background.ApplyMotionPreference(reduceMotion);
    }

    /// <summary>当用户选择跟随系统动效时重新应用系统动效偏好。</summary>
    public void RefreshSystemPreference()
    {
        if (!motionSettingsApplied || !settings.Editor.HasSnapshot)
        {
            return;
        }

        var savedSettings = settings.Editor.GetSavedSnapshot();
        if (savedSettings.MotionMode != MotionModes.System)
        {
            return;
        }

        Apply(savedSettings);
    }
}
