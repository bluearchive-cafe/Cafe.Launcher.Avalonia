using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameDownloadResultFormatterTests
{
    private readonly LocalizationService localizer = new();

    [Theory]
    [InlineData(GameOperation.InstallOrUpdate, LocalizationKeys.GameAlreadyCurrent, LocalizationKeys.InstallUpdateCompleted)]
    [InlineData(GameOperation.Repair, LocalizationKeys.RepairNoChanges, LocalizationKeys.RepairCompleted)]
    public void Format_Success_DistinguishesNoChangesFromCompleted(
        GameOperation operation, LocalizationKeys noChangesKey, LocalizationKeys completedKey)
    {
        var formatter = new GameDownloadResultFormatter(localizer);
        var noChanges = formatter.Format(new GameDownloadResult.NoChanges(operation));
        var completed = formatter.Format(new GameDownloadResult.Completed(operation, 3));

        Assert.True(noChanges.Success);
        Assert.Equal(localizer.T(noChangesKey), noChanges.Message);
        Assert.Equal(0, noChanges.AffectedFileCount);
        Assert.True(completed.Success);
        Assert.Equal(localizer.T(completedKey), completed.Message);
        Assert.Equal(3, completed.AffectedFileCount);
        Assert.Equal(GameOperationErrorCode.None, completed.ErrorCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1024L)]
    public void Format_DiskCheck_PreservesUnknownSpaceAndAffectedCount(long? available)
    {
        var result = new GameDownloadResultFormatter(localizer).Format(new GameDownloadResult.InsufficientDiskSpace(
            GameOperation.InstallOrUpdate, new DiskSpaceCheckResult(4096, available), 7));

        Assert.False(result.Success);
        Assert.Equal(GameOperationErrorCode.InsufficientDiskSpace, result.ErrorCode);
        Assert.Equal(localizer.F(LocalizationKeys.DiskSpaceInsufficientDetail, FileSizeFormatter.Format(4096),
            available.HasValue ? FileSizeFormatter.Format(available.Value) : "--"), result.Message);
        Assert.Equal(7, result.AffectedFileCount);
    }

    [Fact]
    public void Format_Failures_PreservesRetryCategoriesAndEvidence()
    {
        const GameOperation operation = GameOperation.Repair;
        var formatter = new GameDownloadResultFormatter(localizer);
        void Check(GameDownloadResult outcome, GameOperationErrorCode code, string message, int affected = 0, int failed = 0)
        {
            var result = formatter.Format(outcome);
            Assert.False(result.Success);
            Assert.Equal(code, result.ErrorCode);
            Assert.Equal(message, result.Message);
            Assert.Equal(affected, result.AffectedFileCount);
            Assert.Equal(failed, result.FailedFileCount);
        }

        Check(new GameDownloadResult.Rejected(operation), GameOperationErrorCode.InvalidState,
            localizer.T(LocalizationKeys.OperationUnavailableForCurrentState));
        Check(new GameDownloadResult.Stopped(operation), GameOperationErrorCode.Stopped,
            localizer.T(LocalizationKeys.OperationStopped));
        Check(new GameDownloadResult.PathMissing(operation), GameOperationErrorCode.PathMissing,
            localizer.T(LocalizationKeys.GameInstallPathNotConfigured));
        Check(new GameDownloadResult.RemoteConfigurationIncomplete(operation), GameOperationErrorCode.RemoteConfiguration,
            localizer.T(LocalizationKeys.DownloadRemoteConfigIncomplete));
        Check(new GameDownloadResult.CdnConfigurationIncomplete(operation), GameOperationErrorCode.CdnConfiguration,
            localizer.T(LocalizationKeys.CdnConfigIncomplete));
        Check(new GameDownloadResult.ProcessBlocked(operation, new GameProcessBlock.ScanUnavailable()),
            GameOperationErrorCode.GameRunning, localizer.T(LocalizationKeys.GameProcessScanUnavailable));
        Check(new GameDownloadResult.ProcessBlocked(operation, new GameProcessBlock.Running(["BlueArchive"])),
            GameOperationErrorCode.GameRunning, localizer.F(LocalizationKeys.GameExecutableRunning, "BlueArchive.exe"));
        Check(new GameDownloadResult.InsufficientDiskSpace(operation), GameOperationErrorCode.InsufficientDiskSpace,
            localizer.T(LocalizationKeys.DiskSpaceInsufficient));
        Check(new GameDownloadResult.AccessDenied(operation, "game", 4), GameOperationErrorCode.System,
            localizer.F(LocalizationKeys.FileAccessDenied, "game"), affected: 4);
        Check(new GameDownloadResult.FileOperationFailed(operation, "locked"), GameOperationErrorCode.System,
            localizer.T(LocalizationKeys.GameTaskSystemFailure));
        Check(new GameDownloadResult.NetworkFailed(operation, "https://example.org/?token=private"), GameOperationErrorCode.Network,
            localizer.T(LocalizationKeys.ErrorNetworkUnavailable));
        Check(new GameDownloadResult.UnexpectedFailure(operation, "Cookie: private"), GameOperationErrorCode.System,
            localizer.T(LocalizationKeys.GameTaskUnexpectedFailure));
        Check(new GameDownloadResult.VerificationFailed(operation, 5, 2), GameOperationErrorCode.Network,
            localizer.F(LocalizationKeys.VerificationFailed, 2), affected: 5, failed: 2);
    }
}
