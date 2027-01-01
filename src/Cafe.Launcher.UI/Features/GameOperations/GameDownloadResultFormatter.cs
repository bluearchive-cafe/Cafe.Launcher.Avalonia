using System;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>将手动或续传的下载结果映射为任务提示文本、文件计数与错误分类。</summary>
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
                ? InstallationDiskSpace.FormatShortage(localizer, check)
                : localizer.T(LocalizationKeys.DiskSpaceInsufficient),
            GameOperationErrorCode.InsufficientDiskSpace, disk.AffectedFileCount),
        GameDownloadResult.AccessDenied denied => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.FileAccessDenied, denied.GamePath), GameOperationErrorCode.System, denied.AffectedFileCount),
        // Detail 可能包含异常原文、请求地址或运行器输出，不传给卡片、工具提示或剪贴板。
        GameDownloadResult.FileOperationFailed => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.GameTaskSystemFailure), GameOperationErrorCode.System),
        GameDownloadResult.NetworkFailed => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.ErrorNetworkUnavailable), GameOperationErrorCode.Network),
        GameDownloadResult.UnexpectedFailure => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.GameTaskUnexpectedFailure), GameOperationErrorCode.System),
        GameDownloadResult.VerificationFailed failed => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.VerificationFailed, failed.FailedFileCount), GameOperationErrorCode.Network,
            failed.AffectedFileCount, failed.FailedFileCount),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };
}
