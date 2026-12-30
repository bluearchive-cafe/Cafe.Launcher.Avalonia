using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 在游戏启动后对其顶层窗口应用配置的窗口状态。
/// 仅调用操作系统窗口 API，不注入或修改游戏进程。
/// </summary>
public interface IGameWindowStateService
{
    /// <summary>
    /// 短暂等待匹配 <paramref name="query"/> 的游戏主窗口出现，并按 <paramref name="windowMode"/>
    /// 应用最大化或最小化状态；其他模式不执行操作。
    /// </summary>
    Task ApplyAsync(string windowMode, RunningGameQuery query, CancellationToken cancellationToken = default);
}
