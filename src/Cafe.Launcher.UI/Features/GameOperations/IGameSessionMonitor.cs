using System;
using System.Collections.Generic;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 由当前启动器拉起的游戏会话的可观测生命周期。启动成功仅表示宿主进程（原生启动时为游戏本体，
/// Wine/UMU 下为运行器）已创建；本枚举用于把启动之后的真实进展映射为 UI 可展示的状态。
/// </summary>
internal enum GameSessionState
{
    /// <summary>当前启动器会话尚未执行过游戏启动。</summary>
    Idle,

    /// <summary>宿主进程已创建，但尚未观测到游戏自身的进程家族。</summary>
    Starting,

    /// <summary>已观测到游戏进程家族中的进程正在运行。</summary>
    Running,

    /// <summary>被跟踪的宿主进程已退出，且游戏进程家族从未出现。</summary>
    StartFailed,

    /// <summary>
    /// 游戏曾被观测到正在运行，现已结束：要么被跟踪宿主在进程家族出现后退出（此时由
    /// <see cref="IGameSessionMonitor.LastSessionExit"/> 携带宿主退出信息），要么宿主退出后连续多轮扫描均不再可见游戏进程家族
    /// （无退出信息——宿主的退出码属于宿主，不归属于此刻）。
    /// </summary>
    Exited
}

/// <summary>
/// 监视成功启动后产生的游戏会话。仅凭被跟踪宿主进程的退出无法判断游戏是否真正运行过
/// （通过运行器启动时退出的是运行器进程），因此需要结合进程家族扫描区分
/// <see cref="GameSessionState.StartFailed"/> 与 <see cref="GameSessionState.Exited"/>。
/// </summary>
internal interface IGameSessionMonitor
{
    /// <summary>获取当前游戏会话状态。</summary>
    GameSessionState State { get; }

    /// <summary>获取当前会话宿主进程退出后的退出详情。</summary>
    Cafe.Launcher.Core.Services.GameRuntime.GameLaunchExitInfo? LastSessionExit { get; }

    /// <summary>
    /// 会话进入值得上报的状态时在后台线程触发；单次 <see cref="BeginSession"/> 周期内的快速连续状态切换会合并，
    /// 仅在状态离开上一次已通知的值时引发。
    /// </summary>
    event Action? StateChanged;

    /// <summary>
    /// 开始监视一次新启动的游戏会话。<paramref name="knownExeNames"/> 为游戏进程家族名称集合（与破坏性操作闸门同源）；
    /// <paramref name="runnerId"/> 用于区分原生启动（被跟踪宿主即游戏本体）与运行器启动（需等待游戏进程家族现身）；
    /// <paramref name="installDirectory"/> 在可用时用于将进程快照匹配限定到当前安装目录。
    /// </summary>
    void BeginSession(string runnerId, IReadOnlyList<string> knownExeNames, string? installDirectory = null);

    /// <summary>
    /// 在用户主动触发终止游戏期间暂停会话看护，防止将强制终止导致的宿主退出误判为
    /// <see cref="GameSessionState.StartFailed"/>。
    /// </summary>
    void BeginTermination();

    /// <summary>
    /// 结束一次主动终止尝试：当 <paramref name="terminated"/> 为 <see langword="true"/> 时将活动会话直接置为
    /// <see cref="GameSessionState.Exited"/>；若终止失败或未完全终止，则恢复会话看护。
    /// </summary>
    void EndTermination(bool terminated);

    /// <summary>
    /// 当权威进程扫描已确认被跟踪宿主与游戏进程家族均未运行时，立即将
    /// <see cref="GameSessionState.Running"/> 会话收敛为 <see cref="GameSessionState.Exited"/>。
    /// </summary>
    void MarkExitedIfRunning();
}
