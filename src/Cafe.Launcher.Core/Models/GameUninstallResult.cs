using System.Collections.Generic;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Models;

/// <summary>Why a process check blocked a file operation. Names are the actual matches before display formatting.</summary>
public abstract record GameProcessBlock
{
    private GameProcessBlock() { }

    public sealed record ScanUnavailable : GameProcessBlock;
    public sealed record Running(IReadOnlyList<string> Names) : GameProcessBlock;
}

/// <summary>Unlocalized outcomes of uninstall preflight and execution. Only completion carries deletion metrics.</summary>
public abstract record GameUninstallResult
{
    private GameUninstallResult() { }

    public bool Success => this is Validated or Completed;

    public sealed record Validated : GameUninstallResult;
    public sealed record Completed(DirectoryDeletionResult Removal, string? KeptPrefixPath) : GameUninstallResult;

    public sealed record Rejected : GameUninstallResult;
    public sealed record PathMissing(string GamePath) : GameUninstallResult;
    public sealed record PathProtected(string GamePath) : GameUninstallResult;
    public sealed record InvalidDirectoryName(string ExpectedName) : GameUninstallResult;
    public sealed record MetadataMissing(string FileName) : GameUninstallResult;
    public sealed record StateReadFailed : GameUninstallResult;
    public sealed record ProcessBlocked(GameProcessBlock Block) : GameUninstallResult;
    public sealed record PathGuardRefused(string GamePath) : GameUninstallResult;
    public sealed record StorageFailed : GameUninstallResult;
}
