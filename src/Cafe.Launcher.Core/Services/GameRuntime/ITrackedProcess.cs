using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// Observed handle to a launched host process. <see cref="GameProcessTracker"/>
/// tracks through this seam so the authoritative register→exit→duration sequence
/// can be driven by a fake in tests instead of a real spawned process.
/// </summary>
internal interface ITrackedProcess : IDisposable
{
    /// <summary>Whether the host process has exited.</summary>
    bool HasExited { get; }

    /// <summary>The exit code, or -1 when it cannot be read.</summary>
    int ExitCode { get; }

    /// <summary>Raised when the observed process exits.</summary>
    event Action? Exited;

    /// <summary>Begins exit observation; must be called once after registration.</summary>
    void StartObserving();

    /// <summary>
    /// Attempts to terminate the observed process (and its process tree). Returns true when
    /// termination succeeded or the process had already exited; returns false with a diagnostic
    /// reason when the OS rejected termination.
    /// </summary>
    bool TryKill(out string? failureReason);
}

/// <summary>Default adapter over a live <see cref="System.Diagnostics.Process"/>.</summary>
internal sealed class SystemTrackedProcess : ITrackedProcess
{
    private readonly Process process;
    private bool observing;

    public SystemTrackedProcess(Process process)
    {
        this.process = process;
    }

    public bool HasExited
    {
        get
        {
            try
            {
                return process.HasExited;
            }
            catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
            {
                return true;
            }
        }
    }

    public int ExitCode
    {
        get
        {
            try
            {
                return process.ExitCode;
            }
            catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
            {
                return -1;
            }
        }
    }

    public event Action? Exited;

    public void StartObserving()
    {
        if (observing)
        {
            return;
        }

        observing = true;
        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += OnExited;
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
            // Exit observation is best-effort; the name-scan fallback stays authoritative.
        }
    }

    public bool TryKill(out string? failureReason)
    {
        var outcome = ProcessService.KillProcess(process);
        failureReason = outcome.FailureReason;
        return outcome.Succeeded;
    }

    public void Dispose()
    {
        try
        {
            process.Exited -= OnExited;
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
        }

        try
        {
            process.Dispose();
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
        }
    }

    private void OnExited(object? sender, EventArgs e) => Exited?.Invoke();
}
