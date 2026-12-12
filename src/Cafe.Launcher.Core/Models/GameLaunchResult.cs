using System;
using System.Collections.Generic;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Models;

/// <summary>Outcome of resolving the locally installed launch target.</summary>
public enum GameLaunchTargetStatus
{
    Resolved,
    ExecutableNameEmpty,
    ExecutableNameInvalid,
    ExecutableMissing
}

/// <summary>Whether launch verification passed, allowed launch without a check, or blocked it.</summary>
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

/// <summary>Launch verification outcome and the evidence needed to explain it.</summary>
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

/// <summary>One launch outcome before presentation, including verification and runtime evidence when available.</summary>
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
