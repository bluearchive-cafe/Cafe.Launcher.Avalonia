using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Desktop hosts supply their shortcut naming and removal rules to the uninstall workflow.</summary>
public interface IGameShortcutCleanup
{
    /// <summary>
    /// 删除桌面快捷方式。卸载的一部分（标准路径与彻底清除都删，ADR-030）：删除稳定文件名，
    /// 并清理旧版本按任一支持语言生成的本地化入口，因此切换界面语言后卸载也不会残留；
    /// 不依赖游戏文件是否还在，找不到不算失败（AUD-GAME-002）。
    /// </summary>
    Task<GameShortcutResult> DeleteDesktopShortcutAsync(LauncherStatusSnapshot snapshot);
}
