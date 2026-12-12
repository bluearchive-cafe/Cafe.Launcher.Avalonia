using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Models;

/// <summary>Terminal evidence for installation, update or repair, including resumed sessions.</summary>
public abstract record GameDownloadResult(GameOperation Operation)
{
    public bool Success => this is NoChanges or Completed;

    public sealed record NoChanges(GameOperation Operation) : GameDownloadResult(Operation);
    public sealed record Completed(GameOperation Operation, int AffectedFileCount) : GameDownloadResult(Operation);
    public sealed record Rejected(GameOperation Operation) : GameDownloadResult(Operation);
    public sealed record Stopped(GameOperation Operation) : GameDownloadResult(Operation);

    public sealed record RemoteConfigurationIncomplete(GameOperation Operation) : GameDownloadResult(Operation);
    public sealed record PathMissing(GameOperation Operation) : GameDownloadResult(Operation);
    public sealed record CdnConfigurationIncomplete(GameOperation Operation) : GameDownloadResult(Operation);
    public sealed record ProcessBlocked(GameOperation Operation, GameProcessBlock Block) : GameDownloadResult(Operation);

    /// <summary>An OS disk-full error has no preflight measurements. A measured check can have unknown available bytes.</summary>
    public sealed record InsufficientDiskSpace(
        GameOperation Operation, DiskSpaceCheckResult? Check = null, int AffectedFileCount = 0) : GameDownloadResult(Operation);

    public sealed record AccessDenied(
        GameOperation Operation, string? GamePath, int AffectedFileCount = 0) : GameDownloadResult(Operation);

    public sealed record VerificationFailed(
        GameOperation Operation, int AffectedFileCount, int FailedFileCount) : GameDownloadResult(Operation);

    public sealed record FileOperationFailed(GameOperation Operation, string Detail) : GameDownloadResult(Operation);
    public sealed record NetworkFailed(GameOperation Operation, string Detail) : GameDownloadResult(Operation);
    public sealed record UnexpectedFailure(GameOperation Operation, string Detail) : GameDownloadResult(Operation);
}
