using System;
using System.Collections.Generic;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Models;

/// <summary>解析本地已安装游戏启动目标的结果状态。</summary>
public enum GameLaunchTargetStatus
{
    Resolved,
    ExecutableNameEmpty,
    ExecutableNameInvalid,
    ExecutableMissing
}

/// <summary>启动前校验的结果状态：通过、免检放行或阻止启动。</summary>
public enum ManifestValidationStatus
{
    Skipped,
    Passed,
    RemoteUnavailable,
    LocalMetadataMissing,
    LocalManifestMissing,
    LocalManifestUnreadable,
    FilesDamaged
}

/// <summary>启动前校验结果及用于说明原因的明细信息。</summary>
public sealed record ManifestValidationResult(
    ManifestValidationStatus Status,
    string? ManifestPath = null,
    int MissingFileCount = 0,
    int SizeMismatchFileCount = 0)
{
    public bool Success => Status is ManifestValidationStatus.Skipped
        or ManifestValidationStatus.Passed or ManifestValidationStatus.RemoteUnavailable;

    public int DamagedFileCount => MissingFileCount + SizeMismatchFileCount;

    public bool HasDamagedFiles => DamagedFileCount > 0;
}

/// <summary>展示层渲染前的单次启动结果，包含可用的校验与运行时证据。</summary>
public abstract record GameLaunchResult
{
    private GameLaunchResult() { }

    public bool Success => this is RuntimeCompleted { Outcome.Success: true };

    public sealed record Rejected(LauncherRuntimeState State) : GameLaunchResult;

    public sealed record TargetUnavailable(GameLaunchTargetStatus Status, string ExpectedExecutablePath) : GameLaunchResult;

    public sealed record ValidationFailed(ManifestValidationResult Validation) : GameLaunchResult;

    public sealed record RuntimeCompleted(
        ManifestValidationResult Validation,
        GameLaunchRequest Request,
        string? PreferredRunnerId,
        GameRuntimeLaunchResult Outcome,
        IReadOnlyList<string> KnownExeNames) : GameLaunchResult;

    public sealed record RuntimeThrew(
        ManifestValidationResult Validation,
        GameLaunchRequest Request,
        string? PreferredRunnerId,
        Exception Exception) : GameLaunchResult;
}
