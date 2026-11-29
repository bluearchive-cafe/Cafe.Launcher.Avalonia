using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// Tracks the game host process launched by this launcher session. Process
/// handles are the authoritative running-state source; process-name scanning
/// is only a fallback for games started outside the current session (for
/// example via a desktop shortcut before the launcher was restarted).
/// </summary>
public interface IGameProcessTracker
{
    /// <summary>Starts tracking a host process returned by the game run-time module.</summary>
    void Register(GameProcess process);

    /// <summary>
    /// Raised once per <see cref="Register"/> when the registered host process has exited —
    /// either through the exit event or because it had already exited by the time observation
    /// hooked up. <see cref="LastExit"/> is current when this fires. A subscriber that attaches
    /// only after <see cref="Register"/> must therefore also check <see cref="LastExit"/>:
    /// an exit that happened in between is carried by the property, not by this event.
    /// </summary>
    event Action? TrackedProcessExited;

    /// <summary>Whether a process registered in this session is still alive.</summary>
    bool HasLiveTrackedProcess { get; }

    /// <summary>
    /// Exit details of the process registered by the most recent <see cref="Register"/>, or
    /// null while it is still running (a new registration clears a previous exit).
    /// </summary>
    GameLaunchExitInfo? LastExit { get; }

    /// <summary>
    /// The game's currently running processes, by name without extension; empty means the game is
    /// not running. <paramref name="query"/> carries the game's own process family plus the install
    /// directory the Linux scan uses to recognise a process mapped onto the install tree.
    /// </summary>
    /// <remarks>
    /// A live tracked process wins, because a handle stays authoritative where a name scan cannot
    /// see the process; otherwise the scan covers games started outside this session. The returned
    /// names are what the caller should put in front of the user: naming only the configured host
    /// would be a lie when it is the anti-cheat host that is still holding the install directory.
    /// This is the destructive-operation gate policy: whole-scan failures are treated as empty
    /// unless a tracked host is still alive. Cancellation propagates. Session monitoring consumes
    /// ProcessService directly so it can distinguish failed scans from confirmed absence.
    /// </remarks>
    Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to terminate the currently tracked host process (if alive) and every running
    /// process matching <paramref name="query"/>. Never terminates the launcher process itself.
    /// </summary>
    Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default);
}
