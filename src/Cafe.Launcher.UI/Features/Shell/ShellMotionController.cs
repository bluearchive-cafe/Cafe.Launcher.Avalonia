using System;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// Owns reduced-motion resolution, system preference re-evaluation, and fan-out
/// to motion-aware shell presentation models.
/// </summary>
internal sealed class ShellMotionController
{
    private readonly ISystemAnimationSettingsProvider systemAnimationSettingsProvider;
    private readonly SettingsViewModel settings;
    private readonly RemoteContentViewModel remoteContent;
    private readonly ToastHostViewModel toasts;
    private readonly BackgroundViewModel background;
    private readonly Action onMotionStateChanged;
    private bool isMotionReduced = true;
    private bool motionSettingsApplied;

    public ShellMotionController(
        ISystemAnimationSettingsProvider systemAnimationSettingsProvider,
        SettingsViewModel settings,
        RemoteContentViewModel remoteContent,
        ToastHostViewModel toasts,
        BackgroundViewModel background,
        Action onMotionStateChanged)
    {
        this.systemAnimationSettingsProvider = systemAnimationSettingsProvider;
        this.settings = settings;
        this.remoteContent = remoteContent;
        this.toasts = toasts;
        this.background = background;
        this.onMotionStateChanged = onMotionStateChanged;
    }

    /// <summary>Gets whether reduced motion is currently effective.</summary>
    public bool IsMotionReduced => isMotionReduced;

    /// <summary>Resolves and applies the effective reduced-motion preference from settings.</summary>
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
            onMotionStateChanged();
        }

        remoteContent.ApplyMotionPreference(reduceMotion);
        toasts.ApplyMotionPreference(reduceMotion);
        background.ApplyMotionPreference(reduceMotion);
    }

    /// <summary>Reapplies the system motion preference when the user chose the system option.</summary>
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
