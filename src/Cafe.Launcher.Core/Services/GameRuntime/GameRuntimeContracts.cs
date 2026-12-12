using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Outcome of a tracked game process that has exited.</summary>
public sealed record GameLaunchExitInfo(
    int ExitCode,
    TimeSpan Duration,
    DateTimeOffset ExitedAt,
    string RunnerId);

/// <summary>「游戏是不是在跑」一次扫描的输入（P0-B）：已知家族名与可选安装目录。</summary>
public sealed record RunningGameQuery(
    IReadOnlyList<string> KnownExeNames,
    string? InstallDirectory = null)
{
    /// <summary>Uses the local launch configuration when present and falls back to the remote launch fields.</summary>
    public static RunningGameQuery FromInstallation(
        GameLauncherConfig? localConfig,
        GameConfigResponse? remoteConfig,
        string? installDirectory)
    {
        var names = localConfig?.Name is { Length: > 0 } hostExeName
            ? GameProcessNames.FromLaunchConfiguration(hostExeName, localConfig.Params)
            : GameProcessNames.FromLaunchConfiguration(remoteConfig?.GameStartExeName, remoteConfig?.GameStartParams);
        return new RunningGameQuery(names, installDirectory);
    }
}

/// <summary>Platform-agnostic description of a single game launch.</summary>
public sealed record GameLaunchRequest(
    string GameId,
    string ExecutablePath,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments);

/// <summary>Trackable handle to a launched game host process.</summary>
public sealed record GameProcess(Process HostProcess, string RunnerId)
{
    public int ProcessId => HostProcess.Id;

    public Task WaitForExitAsync(CancellationToken cancellationToken = default) =>
        HostProcess.WaitForExitAsync(cancellationToken);
}

/// <summary>Outcome of attempting to terminate running game processes.</summary>
public enum GameProcessTerminationStatus
{
    NotRunning,
    Terminated,
    PartiallyTerminated,
    Failed
}

/// <summary>Structured result of terminating a game's tracked host and process family.</summary>
public sealed record GameProcessTerminationResult(
    GameProcessTerminationStatus Status,
    IReadOnlyList<string> TerminatedProcessNames,
    IReadOnlyList<string> FailedProcessNames,
    string? DiagnosticDetail = null);

/// <summary>Complete game runtime configuration for launch and availability checks.</summary>
public sealed record GameRuntimeConfiguration(
    string? PreferredRunnerId = null,
    string? RunnerPath = null,
    string? PrefixPath = null,
    string? ProtonPath = null,
    bool EnableMangoHud = false)
{
    public static GameRuntimeConfiguration FromSettings(GameRuntimeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new GameRuntimeConfiguration(
            PreferredRunnerId: settings.Runner is GameRuntimeRunners.Auto or "" ? null : settings.Runner,
            RunnerPath: settings.RunnerPath,
            PrefixPath: settings.PrefixPath,
            ProtonPath: settings.ProtonPath,
            EnableMangoHud: settings.EnableMangoHud);
    }
}

/// <summary>Distinguishes why a runner's runtime environment is or is not usable.</summary>
public enum GameRunnerAvailabilityStatus
{
    Unsupported,
    NotFound,
    Broken,
    Available
}

/// <summary>Evidence collected while checking a runner's runtime environment.</summary>
public sealed record GameRunnerAvailability(
    GameRunnerAvailabilityStatus Status,
    string? Version = null,
    string? ExecutablePath = null,
    string? Message = null,
    string? TechnicalDetail = null)
{
    public bool Available => Status == GameRunnerAvailabilityStatus.Available;
}

/// <summary>Complete picture of the runtime environment chosen for one launch.</summary>
public sealed record GameRuntimeDiagnosticSnapshot(
    string RunnerId,
    string? RunnerVersion,
    string? RunnerExecutable,
    string? PrefixPath,
    string? ProtonPath,
    string GameId,
    string GameExecutable,
    string WorkingDirectory)
{
    public string Describe()
    {
        var lines = new List<string>
        {
            "[GameRuntime]",
            $"Runner: {RunnerId}"
        };
        DiagnosticLines.Optional(lines, "RunnerVersion", RunnerVersion);
        DiagnosticLines.Optional(lines, "Executable", RunnerExecutable);
        lines.Add($"GameId: {GameId}");
        lines.Add($"GameExecutable: {GameExecutable}");
        lines.Add($"WorkingDirectory: {WorkingDirectory}");
        DiagnosticLines.Optional(lines, "Prefix", PrefixPath);
        DiagnosticLines.Optional(lines, "Proton", ProtonPath);

        return string.Join(Environment.NewLine, lines);
    }
}
