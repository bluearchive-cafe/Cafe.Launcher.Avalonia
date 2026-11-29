using System.Collections.Generic;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Outcome of attempting to terminate running game processes.</summary>
public enum GameProcessTerminationStatus
{
    /// <summary>No matching game processes (nor a live tracked host) were found.</summary>
    NotRunning,

    /// <summary>Every targeted game process was terminated or had already exited.</summary>
    Terminated,

    /// <summary>At least one targeted process was terminated, while one or more could not be terminated.</summary>
    PartiallyTerminated,

    /// <summary>Matching processes were found, but none could be terminated.</summary>
    Failed
}

/// <summary>Structured result of terminating a game's tracked host and process family.</summary>
public sealed record GameProcessTerminationResult(
    GameProcessTerminationStatus Status,
    IReadOnlyList<string> TerminatedProcessNames,
    IReadOnlyList<string> FailedProcessNames,
    string? DiagnosticDetail = null);
