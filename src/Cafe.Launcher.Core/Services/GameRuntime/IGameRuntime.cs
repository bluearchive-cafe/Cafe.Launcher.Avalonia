using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 启动未能拉起进程的原因。选择失败时无进程返回并附带候选探测证据；
/// 启动失败时附带引发异常。
/// </summary>
public enum GameRuntimeLaunchFailure
{
    None,
    NoRunnerSelected,
    StartFailed,

    /// <summary>在选择运行器之前可用性探测已失败。</summary>
    AvailabilityCheckFailed,

    /// <summary>兼容前缀未通过启动前环境预检。</summary>
    EnvironmentPrecheckFailed
}

/// <summary>单个运行器当前的可用性状态（供设置页状态展示）。</summary>
public sealed record GameRuntimeStatusEntry(string RunnerId, GameRunnerAvailability Availability);

/// <summary>
/// 阻断游戏启动的单条兼容环境预检发现：包含发现类别与需处理的前缀路径，
/// 内部报告中保留更详细的信息。
/// </summary>
public sealed record GameEnvironmentFailure(CompatibilityFindingCode Code, string Path);

/// <summary>
/// 单次运行时启动尝试的结果：选中的运行器（若有）、已启动的宿主进程、
/// 供诊断使用的有效环境快照，以及选择过程中收集的候选可用性证据。
/// </summary>
public sealed record GameRuntimeLaunchResult(
    bool Success,
    string? RunnerId,
    GameProcess? Process,
    GameRuntimeDiagnosticSnapshot Diagnostic,
    IReadOnlyList<GameRuntimeStatusEntry> Candidates,
    GameRuntimeLaunchFailure Failure = GameRuntimeLaunchFailure.None,
    Exception? FailureException = null,
    IReadOnlyList<GameEnvironmentFailure>? EnvironmentFailures = null);

/// <summary>
/// 游戏运行时核心接口：统一负责运行器解析、可用性检查、游戏启动、进程跟踪注册
/// 及诊断快照生成，并将运行器规则（自定义路径作用域、有效前缀与 Proton 决策）
/// 封装在同一模块内供启动与状态查询共用。
/// </summary>
public interface IGameRuntime
{
    /// <summary>
    /// 使用配置的运行器或首个可用运行器启动游戏。配置负责运行器选择与路径；
    /// 自定义运行器路径仅作用于显式选中的运行器。
    /// </summary>
    Task<GameRuntimeLaunchResult> LaunchAsync(
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default);

    /// <summary>按给定配置收集全部运行器的可用性状态（供设置页状态行展示）。</summary>
    Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default);
}
