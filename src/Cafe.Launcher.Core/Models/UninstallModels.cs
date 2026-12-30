namespace Cafe.Launcher.Core.Models;

/// <summary>
/// 卸载始终删除整个游戏目录；额外选择决定是否删除受管兼容环境。
/// </summary>
public enum UninstallScope
{
    /// <summary>默认删除整个游戏目录，包括清单外资源、状态文件和用户放入的文件。</summary>
    GameDirectory,

    /// <summary>删除整个游戏目录，并额外清除本启动器托管的兼容 Prefix 子树。</summary>
    GameDirectoryAndManagedCompatibility
}

/// <summary>
/// 游戏目录与可选受管兼容环境的实测大小，单位字节；展示层用
/// <c>FileSizeFormatter.Format</c> 格式化。测量与删除共用同一段目标计算，所以对话框里
/// 显示的是同一组目标；目录内容在测量后变化时，执行结果仍以实际删除为准。
/// </summary>
public readonly record struct UninstallFootprint(
    long InstallDirectoryBytes,
    long PrefixBytes,
    string? KeptPrefixPath = null,
    string? KeptPrefixWithCompatibilityPath = null);

/// <summary>卸载流程的各个阶段，包含目录删除后的收尾清理。</summary>
public enum UninstallStage
{
    Scanning,
    Deleting,
    Cleanup
}

/// <summary>卸载进度快照；条目计数对应实际删除计划，而非仅限清单中列出的文件。</summary>
public readonly record struct UninstallProgress(
    UninstallStage Stage, int Progress, int ProcessedEntryCount = 0, int TotalEntryCount = 0);
