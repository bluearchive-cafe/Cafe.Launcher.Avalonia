using System;
using System.IO;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 启动器受管兼容环境的文件系统布局。兼容前缀独立存放在游戏目录之外，
/// 以保持游戏清单、修复流程与兼容层状态彼此解耦。
/// 根目录在所有平台上均取自注入的 <see cref="LauncherDataRoot"/>，本类型不再自行解析进程级路径。
/// </summary>
public sealed class GameCompatibilityPaths
{
    private readonly LauncherDataRoot dataRoot;

    public GameCompatibilityPaths(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.dataRoot = dataRoot;
    }

    /// <summary>启动器受管兼容数据的根目录。</summary>
    public string GetDefaultCompatibilityRoot() =>
        Path.Combine(dataRoot.Root, LauncherDataRoot.CompatibilityFolderName);

    /// <summary>
    /// 某个游戏在受管兼容根下的整棵子树：&lt;compatibilityRoot&gt;/&lt;gameId&gt;，
    /// 覆盖该游戏所有运行器的默认前缀。彻底清除兼容数据时删除该子树即可；
    /// 用户自定义到其他位置的前缀不在其中，因此不会被连带删除。
    /// </summary>
    public string GetDefaultGameCompatibilityRoot(string gameId) =>
        Path.Combine(GetDefaultCompatibilityRoot(), gameId);

    /// <summary>
    /// 游戏按运行器隔离的默认 Wine 前缀路径，例如
    /// &lt;dataRoot&gt;/compatibility/&lt;gameId&gt;/&lt;runnerId&gt;/prefix。
    /// UMU 与 Wine 各自使用独立前缀，避免切换运行器时损坏另一套环境。
    /// 早期共享布局（compatibility/&lt;gameId&gt;/prefix）的已有前缀不会自动迁移，
    /// 因为迁移兼容层状态需要用户显式确认；既有前缀保留原位，新默认路径仅对后续创建生效。
    /// </summary>
    public string GetDefaultPrefixPath(string gameId, string runnerId) =>
        Path.Combine(GetDefaultCompatibilityRoot(), gameId, runnerId, "prefix");
}
