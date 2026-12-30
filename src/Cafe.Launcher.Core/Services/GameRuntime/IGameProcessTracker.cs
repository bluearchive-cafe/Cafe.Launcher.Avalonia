using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 跟踪当前启动器会话拉起的游戏宿主进程。进程句柄是运行状态的权威来源；
/// 进程名扫描仅作为补充手段，用于识别在当前会话之外启动的游戏（例如重启启动器前
/// 通过桌面快捷方式启动的游戏）。
/// </summary>
public interface IGameProcessTracker
{
    /// <summary>开始跟踪由游戏运行时模块返回的宿主进程。</summary>
    void Register(GameProcess process);

    /// <summary>
    /// 每次 <see cref="Register"/> 对应的宿主进程退出时触发一次（无论是通过退出事件触发，
    /// 还是在挂接监听时进程已提前退出）。触发时 <see cref="LastExit"/> 已更新为最新值。
    /// 若订阅方在 <see cref="Register"/> 之后才挂载监听，需同时检查 <see cref="LastExit"/>，
    /// 因为在此间隙发生的退出会记录在属性中而不会再次触发事件。
    /// </summary>
    event Action? TrackedProcessExited;

    /// <summary>当前会话中已注册的宿主进程是否仍在运行。</summary>
    bool HasLiveTrackedProcess { get; }

    /// <summary>
    /// 最近一次 <see cref="Register"/> 所注册进程的退出详情；若仍在运行则为 null
    /// （新的注册会清空上一次的退出记录）。
    /// </summary>
    GameLaunchExitInfo? LastExit { get; }

    /// <summary>
    /// 返回当前正在运行的游戏进程名列表（不含扩展名）；为空表示游戏未运行。
    /// <paramref name="query"/> 携带游戏进程家族名及安装目录（供 Linux 扫描识别映射到安装目录的进程）。
    /// </summary>
    /// <remarks>
    /// 当名称扫描未发现结果而受跟踪的宿主句柄仍存活时，以宿主句柄为准；否则扫描可覆盖在当前会话之外
    /// 启动的游戏。返回的名称应直接展示给用户，以便在反作弊宿主等子进程占用安装目录时如实提示。
    /// 本接口采用破坏性操作闸门策略：全量枚举失败时（除非受跟踪宿主仍存活）按空结果处理，取消异常正常传播。
    /// 会话监控直接调用 <c>ProcessService</c>，以便区分扫描失败与确认未运行。
    /// </remarks>
    Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 尝试终止当前受跟踪的宿主进程（若仍存活）以及所有匹配 <paramref name="query"/> 的运行中进程。
    /// 绝不终止启动器自身进程。
    /// </summary>
    Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default);
}
