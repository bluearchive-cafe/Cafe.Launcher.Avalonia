namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 将已校验并暂存的更新包移交给独立辅助进程或包管理器终端执行安装。
/// 返回 true 后调用方应关闭启动器；返回 false 表示未能启动更新流程，当前版本保持不变。
/// </summary>
public interface ILauncherUpdateApplier
{
    /// <summary>
    /// 当前安装环境是否具备应用已校验更新包所需的工具。
    /// </summary>
    bool IsAvailable { get; }

    bool TryStartApply(LauncherSelfUpdatePreparation preparation);

    /// <summary>
    /// 尽最大努力清理先前更新在临时根目录下遗留的 Windows 辅助程序副本目录。
    /// </summary>
    void CleanupAbandonedHelperDirectories();
}
