using System;
using System.Collections.Generic;
using System.Linq;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>预检警告与卸载结果页共用同一套原因、文案与错误码映射。</summary>
internal sealed class GameUninstallResultFormatter(LocalizationService localizer)
{
    private const int MaxReportedLeftovers = 5;

    public GameOperationResult Format(GameUninstallResult result) => result switch
    {
        GameUninstallResult.Validated => new GameOperationResult { Success = true },
        GameUninstallResult.Completed(var removal, var prefix) => new GameOperationResult
        {
            Success = true,
            Message = BuildCompletionMessage(removal.Leftovers, prefix),
            AffectedFileCount = removal.RemovedFiles,
            AffectedBytes = removal.RemovedBytes,
            UninstallDetails = new UninstallResultDetails(removal.Leftovers, prefix)
        },
        GameUninstallResult.Rejected => GameOperationRejections.UnavailableResult(localizer),
        GameUninstallResult.PathMissing missing => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.GamePathMissing, missing.GamePath), GameOperationErrorCode.Uninstall),
        GameUninstallResult.PathProtected protectedPath => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.GamePathProtected, protectedPath.GamePath), GameOperationErrorCode.Uninstall),
        GameUninstallResult.InvalidDirectoryName invalid => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.GameDirectoryNameInvalid, invalid.ExpectedName), GameOperationErrorCode.Uninstall),
        GameUninstallResult.MetadataMissing metadata => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.GameConfigMetadataMissing, metadata.FileName), GameOperationErrorCode.Uninstall),
        GameUninstallResult.StateReadFailed => GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.GameInstallationStateReadFailed), GameOperationErrorCode.System),
        GameUninstallResult.ProcessBlocked blocked =>
            RunningGameGate.FormatFailure(blocked.Block, localizer, LocalizationKeys.GameIsRunning),
        GameUninstallResult.PathGuardRefused refused => GameOperationOutcomes.Failed(
            localizer.F(LocalizationKeys.UninstallRefusedByPathGuard, refused.GamePath), GameOperationErrorCode.System),
        GameUninstallResult.StorageFailed => GenericFailure(),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

    public GameOperationResult GenericFailure() => GameOperationOutcomes.Failed(
        localizer.T(LocalizationKeys.UninstallFailureGeneric), GameOperationErrorCode.System);

    /// <summary>短文案最多列出五条残留，结果页保留完整列表，主动保留的 Prefix 单独说明。</summary>
    private string BuildCompletionMessage(IReadOnlyList<string> leftovers, string? keptPrefixPath)
    {
        if (leftovers.Count > 0)
        {
            var listed = string.Join(Environment.NewLine, leftovers.Take(MaxReportedLeftovers));
            return keptPrefixPath is null
                ? localizer.F(LocalizationKeys.UninstallCompletedWithLeftovers, listed)
                : localizer.F(LocalizationKeys.UninstallCompletedWithLeftoversKeptPrefix, listed, keptPrefixPath);
        }

        return keptPrefixPath is null
            ? localizer.T(LocalizationKeys.UninstallCompleted)
            : localizer.F(LocalizationKeys.UninstallCompletedKeptPrefix, keptPrefixPath);
    }
}
