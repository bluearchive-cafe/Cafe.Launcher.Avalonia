using System;

namespace Cafe.Launcher.Core.Models;

/// <summary>Operations evaluated against the installation state before execution.</summary>
public enum GameOperation
{
    Launch,
    InstallOrUpdate,
    Repair,
    Uninstall
}

/// <summary>Whether an installation state admits the requested operation.</summary>
public enum GameOperationDecision
{
    Allowed,
    RejectedForCurrentState
}

/// <summary>
/// Admission for one execution attempt. Only this module asks the state policy; the executor
/// carries the admitted attempt into pipelines without asking again. A confirmation or retry
/// starts a fresh attempt, while path and running-process checks remain at the I/O boundary.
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

    /// <summary>Evaluates the installation state once and issues an attempt only when the operation is allowed.</summary>
    public static GameOperationAdmission Evaluate(GameOperation operation, LauncherStatusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var decision = GameOperationPolicy.Decide(operation, snapshot.RuntimeState);
        return new GameOperationAdmission(decision,
            decision == GameOperationDecision.Allowed ? new GameOperationAttempt(operation, snapshot) : null);
    }

    /// <summary>Prevents an admitted repair from being reused as an uninstall or launch.</summary>
    public LauncherStatusSnapshot SnapshotFor(GameOperation expected) => operation == expected
        ? snapshot : throw new InvalidOperationException("An operation attempt cannot authorize another operation.");
}

/// <summary>A rejected request has no executable attempt; callers must present the decision.</summary>
public sealed record GameOperationAdmission(GameOperationDecision Decision, GameOperationAttempt? Attempt);
