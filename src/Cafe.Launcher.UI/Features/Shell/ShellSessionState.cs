using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 壳层共享会话状态：持有当前快照与生命周期终止标志，并提供统一的语言应用入口，
/// 让快照应用、设置跟进与启动编排直接协作而不必向宿主索取状态回调委托。
/// </summary>
internal sealed class ShellSessionState
{
    private readonly ShellViewModel shell;

    public ShellSessionState(ShellViewModel shell)
    {
        this.shell = shell;
    }

    /// <summary>Gets or sets the most recently loaded launcher snapshot.</summary>
    public LauncherStatusSnapshot? CurrentSnapshot { get; set; }

    /// <summary>Gets or sets whether the shell lifecycle has been disposed.</summary>
    public bool IsDisposed { get; set; }

    /// <summary>Replaces the settings payload inside the active snapshot when one is loaded.</summary>
    public void UpdateSnapshotSettings(LauncherSettings persisted)
    {
        if (CurrentSnapshot is not null)
        {
            CurrentSnapshot.Settings = persisted;
        }
    }

    /// <summary>Applies the requested language across the shell and its language-aware presentations.</summary>
    public void ApplyLanguage(string language)
    {
        shell.ApplyLanguage(language, CurrentSnapshot is not null);
    }
}
