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

    /// <summary>获取或设置最近一次加载完成的启动器状态快照。</summary>
    public LauncherStatusSnapshot? CurrentSnapshot { get; set; }

    /// <summary>获取或设置壳层生命周期是否已释放。</summary>
    public bool IsDisposed { get; set; }

    /// <summary>当当前快照已加载时，用已持久化的设置替换其中的设置载荷。</summary>
    public void UpdateSnapshotSettings(LauncherSettings persisted)
    {
        if (CurrentSnapshot is not null)
        {
            CurrentSnapshot.Settings = persisted;
        }
    }

    /// <summary>在壳层及其支持语言切换的呈现组件上应用指定语言。</summary>
    public void ApplyLanguage(string language)
    {
        shell.ApplyLanguage(language, CurrentSnapshot is not null);
    }
}
