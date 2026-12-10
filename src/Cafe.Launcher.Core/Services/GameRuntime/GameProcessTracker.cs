using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Default <see cref="IGameProcessTracker"/> over live Process handles.</summary>
internal sealed class GameProcessTracker : IGameProcessTracker
{
    private readonly object gate = new();
    private readonly Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> exeRunningProbe;
    private readonly Func<RunningGameQuery, CancellationToken, Task<GameProcessTerminationResult>> terminateProbe;
    private readonly Func<Process, ITrackedProcess> processAdapter;

    private ITrackedProcess? trackedProcess;
    private Action? trackedProcessExitedHandler;
    private string trackedProcessName = "";
    private string trackedRunnerId = "";
    private DateTimeOffset startedAt;
    private GameLaunchExitInfo? lastExit;

    public GameProcessTracker()
        : this(ProcessService.FindRunningGameProcessesAsync, ProcessService.TerminateGameProcessesAsync)
    {
    }

    internal GameProcessTracker(Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> exeRunningProbe)
        : this(exeRunningProbe, ProcessService.TerminateGameProcessesAsync, static process => new SystemTrackedProcess(process))
    {
    }

    internal GameProcessTracker(
        Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> exeRunningProbe,
        Func<RunningGameQuery, CancellationToken, Task<GameProcessTerminationResult>> terminateProbe)
        : this(exeRunningProbe, terminateProbe, static process => new SystemTrackedProcess(process))
    {
    }

    /// <summary>
    /// Test seam: the exit-observation sequence runs against an injected
    /// <see cref="ITrackedProcess"/> so register→exit→duration timing can be
    /// verified without spawning a real process.
    /// </summary>
    internal GameProcessTracker(
        Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> exeRunningProbe,
        Func<Process, ITrackedProcess> processAdapter)
        : this(exeRunningProbe, ProcessService.TerminateGameProcessesAsync, processAdapter)
    {
    }

    internal GameProcessTracker(
        Func<RunningGameQuery, CancellationToken, Task<IReadOnlyList<string>>> exeRunningProbe,
        Func<RunningGameQuery, CancellationToken, Task<GameProcessTerminationResult>> terminateProbe,
        Func<Process, ITrackedProcess> processAdapter)
    {
        this.exeRunningProbe = exeRunningProbe;
        this.terminateProbe = terminateProbe;
        this.processAdapter = processAdapter;
    }

    public void Register(GameProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);

        var tracked = processAdapter(process.HostProcess);
        Action? exitedHandler = null;
        exitedHandler = () => CaptureExit(tracked, exitedHandler!);
        ITrackedProcess? previous;
        Action? previousExitedHandler;
        lock (gate)
        {
            previous = trackedProcess;
            previousExitedHandler = trackedProcessExitedHandler;
            trackedProcess = tracked;
            trackedProcessExitedHandler = exitedHandler;
            trackedProcessName = ProcessService.TryReadProcessName(process.HostProcess);
            trackedRunnerId = process.RunnerId;
            startedAt = DateTimeOffset.Now;
            // LastExit 归属当前被跟踪的进程：重开即清零。订阅方（会话看护）据此把
            // 「Register 与订阅之间已退出」读成一次即时终态，而不是上一局的旧账。
            lastExit = null;
            tracked.Exited += exitedHandler;
            tracked.StartObserving();
        }

        ReleaseTracking(previous, previousExitedHandler);

        // The process may have exited between registration and observation hookup.
        if (tracked.HasExited)
        {
            CaptureExit(tracked, exitedHandler);
        }
    }

    public bool HasLiveTrackedProcess
    {
        get
        {
            lock (gate)
            {
                return trackedProcess is not null && !trackedProcess.HasExited;
            }
        }
    }

    public GameLaunchExitInfo? LastExit
    {
        get
        {
            lock (gate)
            {
                return lastExit;
            }
        }
    }

    /// <inheritdoc />
    public event Action? TrackedProcessExited;

    public async Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        IReadOnlyList<string> scanned;
        try
        {
            scanned = await exeRunningProbe(query, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (ProcessService.IsEnumerationFailure(exception))
        {
            // 本接口服务于破坏性操作闸门：保留 ADR-032 的枚举失败放行策略，
            // 但已知仍存活的宿主继续优先。会话监控直接消费扫描器，不继承此策略。
            scanned = [];
        }
        if (scanned.Count > 0)
        {
            return scanned;
        }

        string trackedName;
        lock (gate)
        {
            if (trackedProcess is null || trackedProcess.HasExited)
            {
                return scanned;
            }

            trackedName = trackedProcessName;
        }

        // 句柄还活着但名字扫描没看见：宿主进程在本会话里由我们启动，句柄比扫描权威。
        var name = trackedName.Length > 0
            ? trackedName
            : query.KnownExeNames.Count > 0 ? query.KnownExeNames[0] : "";
        return name.Length > 0 ? [name] : [];
    }

    public async Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        ITrackedProcess? host;
        string hostName;
        lock (gate)
        {
            host = trackedProcess;
            hostName = trackedProcessName;
        }

        var terminatedFamilyNames = new List<string>();
        var terminatedOtherNames = new List<string>();
        var failedNames = new List<string>();
        var seenTerminatedFamily = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenTerminatedOther = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<string>();
        var terminatedCount = 0;
        var failedCount = 0;
        var hostWasAlive = host is not null && !host.HasExited;

        if (hostWasAlive)
        {
            var resolvedHostName = hostName.Length > 0
                ? hostName
                : query.KnownExeNames.Count > 0 ? query.KnownExeNames[0] : "game";
            var hostInFamily = query.KnownExeNames.Count > 0
                && GameProcessNames.BelongsToFamily(resolvedHostName, query.KnownExeNames);

            // 先终止本会话跟踪的宿主进程树，避免运行器或加载器在后续扫描期间继续拉起子进程。
            if (host!.TryKill(out var failureReason))
            {
                terminatedCount++;
                if (hostInFamily)
                {
                    if (seenTerminatedFamily.Add(resolvedHostName))
                    {
                        terminatedFamilyNames.Add(resolvedHostName);
                    }
                }
                else if (seenTerminatedOther.Add(resolvedHostName))
                {
                    terminatedOtherNames.Add(resolvedHostName);
                }
            }
            else
            {
                failedCount++;
                if (seenFailed.Add(resolvedHostName))
                {
                    failedNames.Add(resolvedHostName);
                }

                if (!string.IsNullOrWhiteSpace(failureReason))
                {
                    diagnostics.Add($"{resolvedHostName}: {failureReason}");
                }
            }
        }

        GameProcessTerminationResult? scanned = null;
        try
        {
            scanned = await terminateProbe(query, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (hostWasAlive && ProcessService.IsEnumerationFailure(exception))
        {
            diagnostics.Add($"Process scan failed after terminating host: {exception.Message}");
        }

        if (scanned is not null)
        {
            foreach (var name in scanned.TerminatedProcessNames)
            {
                terminatedCount++;
                if (query.KnownExeNames.Count > 0 && GameProcessNames.BelongsToFamily(name, query.KnownExeNames))
                {
                    if (seenTerminatedFamily.Add(name))
                    {
                        terminatedFamilyNames.Add(name);
                    }
                }
                else if (seenTerminatedOther.Add(name))
                {
                    terminatedOtherNames.Add(name);
                }
            }

            foreach (var name in scanned.FailedProcessNames)
            {
                failedCount++;
                if (seenFailed.Add(name))
                {
                    failedNames.Add(name);
                }
            }

            if (!string.IsNullOrWhiteSpace(scanned.DiagnosticDetail))
            {
                diagnostics.Add(scanned.DiagnosticDetail);
            }
        }

        var terminatedNames = terminatedFamilyNames.Count > 0 ? terminatedFamilyNames : terminatedOtherNames;
        return ProcessService.BuildTerminationResult(
            terminatedCount,
            failedCount,
            terminatedNames,
            failedNames,
            diagnostics);
    }

    private void CaptureExit(ITrackedProcess process, Action exitedHandler)
    {
        var exitCode = process.ExitCode;
        var exitedAt = DateTimeOffset.Now;

        lock (gate)
        {
            if (!ReferenceEquals(trackedProcess, process))
            {
                return;
            }

            trackedProcess = null;
            trackedProcessExitedHandler = null;
            lastExit = new GameLaunchExitInfo(
                exitCode,
                exitedAt - startedAt,
                exitedAt,
                trackedRunnerId);
        }

        ReleaseTracking(process, exitedHandler);
        TrackedProcessExited?.Invoke();
    }

    private static void ReleaseTracking(ITrackedProcess? process, Action? exitedHandler)
    {
        if (process is null)
        {
            return;
        }

        if (exitedHandler is not null)
        {
            process.Exited -= exitedHandler;
        }

        process.Dispose();
    }
}
