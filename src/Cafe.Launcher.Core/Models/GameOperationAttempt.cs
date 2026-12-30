using System;

namespace Cafe.Launcher.Core.Models;

/// <summary>执行前需依据安装状态进行评估的游戏操作类型。</summary>
public enum GameOperation
{
    Launch,
    InstallOrUpdate,
    Repair,
    Uninstall
}

/// <summary>当前安装状态是否允许执行所请求的操作。</summary>
public enum GameOperationDecision
{
    Allowed,
    RejectedForCurrentState
}

/// <summary>
/// 单次执行尝试的准入凭证。仅由本模块向状态策略表询问准入结果；执行器携带已准入的尝试
/// 进入管线，不再重复判断。用户重新确认或重试会发起新的尝试，而路径与运行中进程检查仍
/// 保留在 I/O 边界执行。
/// </summary>
public sealed class GameOperationAttempt
{
    private readonly GameOperation operation;
    private readonly LauncherStatusSnapshot snapshot;

    private GameOperationAttempt(GameOperation operation, LauncherStatusSnapshot snapshot)
    {
        this.operation = operation;
        this.snapshot = snapshot;
    }

    /// <summary>对安装状态做一次评估，仅在允许执行时签发操作尝试凭证。</summary>
    public static GameOperationAdmission Evaluate(GameOperation operation, LauncherStatusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var decision = GameOperationPolicy.Decide(operation, snapshot.RuntimeState);
        return new GameOperationAdmission(decision,
            decision == GameOperationDecision.Allowed ? new GameOperationAttempt(operation, snapshot) : null);
    }

    /// <summary>防止已准入的某类操作凭证被复用于其他操作（例如将修复凭证用于卸载或启动）。</summary>
    public LauncherStatusSnapshot SnapshotFor(GameOperation expected) => operation == expected
        ? snapshot : throw new InvalidOperationException("An operation attempt cannot authorize another operation.");
}

/// <summary>被拒绝的请求不包含可执行尝试；调用方必须向用户呈现拒绝结果。</summary>
public sealed record GameOperationAdmission(GameOperationDecision Decision, GameOperationAttempt? Attempt);
