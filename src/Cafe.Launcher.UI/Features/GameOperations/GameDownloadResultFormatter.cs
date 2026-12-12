using System;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>Maps manual and resumed download outcomes to task text, counts and retry categories.</summary>
internal sealed class GameDownloadResultFormatter(LocalizationService localizer)
{
    public GameOperationResult Format(GameDownloadResult result) => result switch
    {
        GameDownloadResult.NoChanges => new GameOperationResult
        {
            Success = true,
            Message = localizer.T(result.Operation == GameOperation.Repair
                ? LocalizationKeys.RepairNoChanges : LocalizationKeys.GameAlreadyCurrent)
        },
        GameDownloadResult.Completed completed => new GameOperationResult
        {
            Success = true,
            Message = localizer.T(result.Operation == GameOperation.Repair
                ? LocalizationKeys.RepairCompleted : LocalizationKeys.InstallUpdateCompleted),
            AffectedFileCount = completed.AffectedFileCount
        },
        GameDownloadResult.Rejected => GameOperationRejections.UnavailableResult(localizer),
        GameDownloadResult.Stopped => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.OperationStopped), GameOperationErrorCode.Stopped),
        GameDownloadResult.RemoteConfigurationIncomplete => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.DownloadRemoteConfigIncomplete), GameOperationErrorCode.RemoteConfiguration),
        GameDownloadResult.PathMissing => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.GameInstallPathNotConfigured), GameOperationErrorCode.PathMissing),
        GameDownloadResult.CdnConfigurationIncomplete => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.CdnConfigIncomplete), GameOperationErrorCode.CdnConfiguration),
        GameDownloadResult.ProcessBlocked blocked =>
            RunningGameGate.FormatFailure(blocked.Block, localizer, LocalizationKeys.GameExecutableRunning),
        GameDownloadResult.InsufficientDiskSpace disk => GameOperationOutcomes.Failed(
            disk.Check is { } check
                ? localizer.F(LocalizationKeys.DiskSpaceInsufficientDetail, FileSizeFormatter.Format(check.RequiredBytes),
                    check.AvailableBytes is long available ? FileSizeFormatter.Format(available) : "--")
                : localizer.T(LocalizationKeys.DiskSpaceInsufficient),
            GameOperationErrorCode.InsufficientDiskSpace, disk.AffectedFileCount),
        GameDownloadResult.AccessDenied denied => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.FileAccessDenied, denied.GamePath), GameOperationErrorCode.System, denied.AffectedFileCount),
        GameDownloadResult.FileOperationFailed file => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.FileOperationFailed, file.Detail), GameOperationErrorCode.System),
        GameDownloadResult.NetworkFailed network => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.NetworkErrorDetail, network.Detail), GameOperationErrorCode.Network),
        GameDownloadResult.UnexpectedFailure unexpected => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.UnexpectedError, unexpected.Detail), GameOperationErrorCode.System),
        GameDownloadResult.VerificationFailed failed => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.VerificationFailed, failed.FailedFileCount), GameOperationErrorCode.Network,
            failed.AffectedFileCount, failed.FailedFileCount),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };
}
