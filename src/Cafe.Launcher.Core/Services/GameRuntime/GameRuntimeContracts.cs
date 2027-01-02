using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>已退出的受跟踪游戏进程的退出信息。</summary>
public sealed record GameLaunchExitInfo(
    int ExitCode,
    TimeSpan Duration,
    DateTimeOffset ExitedAt,
    string RunnerId);

/// <summary>游戏运行状态扫描的查询输入：已知进程家族名与可选安装目录。</summary>
public sealed record RunningGameQuery(
    IReadOnlyList<string> KnownExeNames,
    string? InstallDirectory = null)
{
    /// <summary>优先使用本地启动配置，缺失时回退到远端启动字段构建查询。</summary>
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

/// <summary>平台无关的单次游戏启动请求。</summary>
public sealed record GameLaunchRequest(
    string GameId,
    string ExecutablePath,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments)
{
    internal string WindowMode { get; init; } = string.Empty;
    internal (int Width, int Height)? WindowSize { get; init; }
}

/// <summary>已启动游戏宿主进程的可跟踪句柄。</summary>
public sealed record GameProcess(Process HostProcess, string RunnerId)
{
    public int ProcessId => HostProcess.Id;

    public Task WaitForExitAsync(CancellationToken cancellationToken = default) =>
        HostProcess.WaitForExitAsync(cancellationToken);
}

/// <summary>尝试终止正在运行的游戏进程的结果状态。</summary>
public enum GameProcessTerminationStatus
{
    NotRunning,
    Terminated,
    PartiallyTerminated,
    Failed
}

/// <summary>终止受跟踪宿主及其进程家族后的结构化结果。</summary>
public sealed record GameProcessTerminationResult(
    GameProcessTerminationStatus Status,
    IReadOnlyList<string> TerminatedProcessNames,
    IReadOnlyList<string> FailedProcessNames,
    string? DiagnosticDetail = null);

/// <summary>用于游戏启动与可用性检查的完整运行时配置。</summary>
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

/// <summary>区分运行器环境可用或不可用的具体原因。</summary>
public enum GameRunnerAvailabilityStatus
{
    Unsupported,
    NotFound,
    Broken,
    Available
}

/// <summary>检查运行器环境可用性时收集的证据信息。</summary>
public sealed record GameRunnerAvailability(
    GameRunnerAvailabilityStatus Status,
    string? Version = null,
    string? ExecutablePath = null,
    string? Message = null,
    string? TechnicalDetail = null)
{
    public bool Available => Status == GameRunnerAvailabilityStatus.Available;
}

/// <summary>单次启动所选运行环境的完整诊断快照。</summary>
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
