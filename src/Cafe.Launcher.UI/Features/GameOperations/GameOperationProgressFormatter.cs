using System;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// Formats progress details, task titles/icons, compact card copy, and game session
/// status text for <see cref="GameOperationsViewModel"/>.
/// </summary>
internal sealed class GameOperationProgressFormatter
{
    private readonly LocalizationService localizer;

    public GameOperationProgressFormatter(LocalizationService localizer)
    {
        this.localizer = localizer;
    }

    public string FormatProgressDetail(GameOperationProgress progress) => progress.Stage switch
    {
        GameOperationStage.RepairConfirmation => progress.AffectedFileCount > 0
            ? localizer.F(
                LocalizationKeys.RepairFilesNeeded,
                progress.AffectedFileCount,
                FileSizeFormatter.Format(progress.DownloadedSize))
            : localizer.T(LocalizationKeys.RepairNoFilesNeeded),
        GameOperationStage.Paused => localizer.T(LocalizationKeys.Paused),
        GameOperationStage.RepairCheck => localizer.T(LocalizationKeys.RepairCheckingFiles),
        GameOperationStage.UpdateCheck => localizer.T(LocalizationKeys.UpdateCheckingFiles),
        GameOperationStage.FileCheck => localizer.T(LocalizationKeys.VerifyingDownloadedFiles),
        GameOperationStage.ApplyingFiles => localizer.T(LocalizationKeys.TaskFinishing),
        GameOperationStage.DiskCheck => localizer.F(
            LocalizationKeys.DiskSpaceCheck,
            FileSizeFormatter.Format(progress.RequiredDiskBytes),
            InstallationDiskSpace.FormatAvailable(progress.AvailableDiskBytes)),
        GameOperationStage.VerificationRetry => localizer.F(
            LocalizationKeys.VerificationRetry,
            progress.FailedFileCount,
            progress.RetryAttempt,
            progress.RetryLimit),
        GameOperationStage.VerificationFailed => localizer.F(LocalizationKeys.VerificationFailed, progress.FailedFileCount),
        GameOperationStage.RepairCompleted => localizer.T(LocalizationKeys.RepairCompleted),
        GameOperationStage.DownloadCompleted => localizer.T(LocalizationKeys.InstallUpdateCompleted),
        GameOperationStage.Stopped => localizer.T(LocalizationKeys.OperationStopped),
        GameOperationStage.Downloading => localizer.T(progress.IsCheckingDownload
            ? LocalizationKeys.VerifyingDownloadedFiles : LocalizationKeys.Downloading),
        GameOperationStage.UninstallScanning => localizer.T(LocalizationKeys.UninstallScanning),
        GameOperationStage.UninstallCleanup => localizer.T(LocalizationKeys.UninstallCleanupDescription),
        GameOperationStage.Uninstalling => progress.TotalEntryCount > 0
            ? localizer.F(LocalizationKeys.UninstallProgress, progress.ProcessedEntryCount, progress.TotalEntryCount)
            : localizer.T(LocalizationKeys.Uninstalling),
        GameOperationStage.Idle => localizer.T(LocalizationKeys.Working),
        _ => throw new ArgumentOutOfRangeException(nameof(progress), progress.Stage, null)
    };

    public (string Title, string IconKind) ResolveProgressPresentation(GameOperationKind operationKind) =>
        operationKind switch
        {
            GameOperationKind.Repair => (localizer.T(LocalizationKeys.Repairing), "Tools"),
            GameOperationKind.Uninstall => (localizer.T(LocalizationKeys.Uninstalling), "DeleteOutline"),
            GameOperationKind.Download => (localizer.T(LocalizationKeys.Downloading), "Download"),
            GameOperationKind.Idle => (localizer.T(LocalizationKeys.Working), "Sync"),
            _ => throw new ArgumentOutOfRangeException(nameof(operationKind), operationKind, null)
        };

    public string FormatTaskActionText(
        bool isTaskStopping,
        bool isPaused,
        bool isTaskStalled,
        GameOperationStage displayedProgressStage,
        GameOperationKind taskKind,
        bool taskIsInstall,
        GameOperationProgress? taskProgress) =>
        localizer.T(isTaskStopping ? LocalizationKeys.TaskStopping
            : isPaused ? LocalizationKeys.TaskDownloadPaused
            : isTaskStalled ? LocalizationKeys.TaskWaitingProgress
            : displayedProgressStage switch
            {
                GameOperationStage.UpdateCheck or GameOperationStage.RepairCheck => LocalizationKeys.TaskChecking,
                GameOperationStage.Downloading when taskProgress?.IsCheckingDownload == true => LocalizationKeys.TaskChecking,
                GameOperationStage.FileCheck => LocalizationKeys.TaskVerifying,
                GameOperationStage.VerificationRetry => LocalizationKeys.TaskRetrying,
                GameOperationStage.Idle or GameOperationStage.DiskCheck or GameOperationStage.RepairConfirmation => LocalizationKeys.Preparing,
                GameOperationStage.ApplyingFiles or GameOperationStage.DownloadCompleted or GameOperationStage.RepairCompleted =>
                    taskKind == GameOperationKind.Repair ? LocalizationKeys.Repairing : taskIsInstall ? LocalizationKeys.TaskInstalling : LocalizationKeys.TaskUpdating,
                _ => taskKind == GameOperationKind.Repair ? LocalizationKeys.Repairing
                    : taskIsInstall ? LocalizationKeys.Downloading : LocalizationKeys.TaskUpdating
            });

    public string FormatCompactTaskTitle(
        bool hasTaskResult,
        string taskTitle,
        bool isTaskStopping,
        bool isPaused,
        bool isTaskStalled,
        GameOperationStage displayedProgressStage,
        GameOperationProgress? taskProgress) =>
        hasTaskResult ? taskTitle
            : isTaskStopping ? localizer.T(LocalizationKeys.TaskStopping)
            : isPaused ? localizer.T(LocalizationKeys.TaskDownloadPaused)
            : isTaskStalled ? localizer.T(LocalizationKeys.TaskWaitingProgress)
            : localizer.T(displayedProgressStage switch
            {
                GameOperationStage.Downloading => taskProgress?.IsCheckingDownload == true ? LocalizationKeys.TaskVerifying : LocalizationKeys.Downloading,
                GameOperationStage.UpdateCheck or GameOperationStage.RepairCheck => LocalizationKeys.TaskChecking,
                GameOperationStage.FileCheck => LocalizationKeys.TaskVerifying,
                GameOperationStage.VerificationRetry => LocalizationKeys.TaskRetrying,
                GameOperationStage.ApplyingFiles or GameOperationStage.DownloadCompleted or GameOperationStage.RepairCompleted => LocalizationKeys.TaskFinishing,
                _ => LocalizationKeys.Preparing
            });

    public string FormatCompactTaskSummary(
        bool hasTaskResult,
        string taskMessage,
        bool isTaskStopping,
        bool isTaskStalled,
        bool isPaused,
        GameOperationProgress? taskProgress,
        string progressSize,
        string progressDetail) =>
        hasTaskResult ? taskMessage
            : isTaskStopping ? localizer.T(LocalizationKeys.TaskFinishing)
            : isTaskStalled ? localizer.T(LocalizationKeys.TaskNoProgress)
            : isPaused || taskProgress is { Stage: GameOperationStage.Downloading, IsCheckingDownload: false } ? progressSize
            : taskProgress is { TotalFileCount: > 0 } progress
                ? localizer.F(LocalizationKeys.TaskProcessedFiles, progress.ProcessedFileCount, progress.TotalFileCount)
            : progressDetail;

    public string FormatTaskTitle(
        bool isInstallPreparing,
        bool isTaskStopping,
        GameOperationResult? taskResult,
        bool isTaskFailed,
        GameOperationKind taskKind,
        bool taskIsInstall,
        string progressTitle) =>
        isInstallPreparing ? localizer.T(LocalizationKeys.InstallGame)
            : isTaskStopping ? localizer.T(LocalizationKeys.TaskStopping)
            : taskResult is { Success: true } ? localizer.T(taskKind == GameOperationKind.Repair ? LocalizationKeys.RepairCompleted
                : taskIsInstall ? LocalizationKeys.TaskInstallCompleted : LocalizationKeys.TaskUpdateCompleted)
            : taskResult?.ErrorCode == GameOperationErrorCode.Stopped ? localizer.T(taskKind == GameOperationKind.Repair ? LocalizationKeys.TaskRepairStopped
                : taskIsInstall ? LocalizationKeys.TaskInstallStopped : LocalizationKeys.TaskUpdateStopped)
            : isTaskFailed ? localizer.T(taskKind == GameOperationKind.Repair ? LocalizationKeys.TaskRepairFailed
                : taskIsInstall ? LocalizationKeys.TaskInstallFailed : LocalizationKeys.TaskUpdateFailed)
            : progressTitle;

    public static string ResolveTaskIcon(
        bool isInstallPreparing,
        bool isTaskStopping,
        GameOperationResult? taskResult,
        bool isTaskFailed,
        bool isPaused,
        bool isTaskStalled,
        GameOperationStage displayedProgressStage,
        GameOperationProgress? taskProgress,
        string progressIconKind) =>
        isInstallPreparing ? "Download"
            : isTaskStopping ? "Stop"
            : taskResult?.Success == true ? "Check"
            : isTaskFailed ? "AlertCircleOutline"
            : taskResult?.ErrorCode == GameOperationErrorCode.Stopped ? "Stop"
            : isPaused ? "Pause"
            : isTaskStalled ? "ClockOutline"
            : taskProgress?.IsCheckingDownload == true || displayedProgressStage is GameOperationStage.UpdateCheck or GameOperationStage.RepairCheck or GameOperationStage.FileCheck ? "Magnify"
            : displayedProgressStage == GameOperationStage.VerificationRetry ? "Refresh"
            : progressIconKind;

    public string FormatSessionStateText(GameSessionState state, GameLaunchExitInfo? exit) =>
        state switch
        {
            GameSessionState.Starting => localizer.T(LocalizationKeys.GameSessionStarting),
            GameSessionState.Running => localizer.T(LocalizationKeys.GameSessionRunning),
            GameSessionState.StartFailed => localizer.F(LocalizationKeys.GameSessionStartFailed, exit?.ExitCode ?? -1),
            // 轮询判定的退出没有可归属的退出码（宿主的退出码属于宿主），不硬凑数字。
            GameSessionState.Exited => exit is null
                ? localizer.T(LocalizationKeys.GameSessionExitedNoCode)
                : localizer.F(LocalizationKeys.GameSessionExited, exit.ExitCode),
            _ => ""
        };
}
