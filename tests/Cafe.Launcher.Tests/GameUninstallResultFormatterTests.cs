using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameUninstallResultFormatterTests
{
    private readonly LocalizationService localizer = new();

    private string CompletionMessage(IReadOnlyList<string> leftovers, string? prefix) =>
        new GameUninstallResultFormatter(localizer).Format(new GameUninstallResult.Completed(new(0, 0, leftovers), prefix)).Message;

    [Fact]
    public void Format_WithLeftoversAndKeptPrefix_StatesBoth()
    {
        var message = CompletionMessage([@"C:\game\StreamingAssets\Xigncode:{GUID}"], @"D:\shared-wine-prefix");
        Assert.Contains("Xigncode:{GUID}", message, StringComparison.Ordinal);
        Assert.Contains(@"D:\shared-wine-prefix", message, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", message, StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_ForEveryCombination_ReportsOnlyWhatHappened()
    {
        string[] leftovers = [@"C:\game\stuck.bin"];
        const string prefix = @"D:\shared-wine-prefix";

        Assert.Equal(localizer.T(LocalizationKeys.UninstallCompleted), CompletionMessage([], null));
        Assert.Equal(localizer.F(LocalizationKeys.UninstallCompletedKeptPrefix, prefix), CompletionMessage([], prefix));
        Assert.Equal(localizer.F(LocalizationKeys.UninstallCompletedWithLeftovers, leftovers[0]), CompletionMessage(leftovers, null));
        Assert.Equal(localizer.F(LocalizationKeys.UninstallCompletedWithLeftoversKeptPrefix, leftovers[0], prefix), CompletionMessage(leftovers, prefix));
        Assert.DoesNotContain(prefix, CompletionMessage(leftovers, null), StringComparison.Ordinal);
        Assert.DoesNotContain(leftovers[0], CompletionMessage([], prefix), StringComparison.Ordinal);
    }

    [Fact]
    public void Format_WithMoreLeftoversThanTheCap_NamesOnlyTheFirstFew()
    {
        var leftovers = Enumerable.Range(0, 6).Select(i => $@"C:\game\leftover-{i}.bin").ToArray();
        var message = CompletionMessage(leftovers, null);
        Assert.Contains("leftover-4.bin", message, StringComparison.Ordinal);
        Assert.DoesNotContain("leftover-5.bin", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_MapsUninstallFailuresToTheirOriginalMessagesAndErrorCodes()
    {
        var formatter = new GameUninstallResultFormatter(localizer);
        void Check(GameUninstallResult outcome, GameOperationErrorCode code, string message)
        {
            var result = formatter.Format(outcome);
            Assert.False(result.Success);
            Assert.Equal(code, result.ErrorCode);
            Assert.Equal(message, result.Message);
            Assert.Null(result.UninstallDetails);
        }

        Check(new GameUninstallResult.Rejected(), GameOperationErrorCode.InvalidState,
            localizer.T(LocalizationKeys.OperationUnavailableForCurrentState));
        Check(new GameUninstallResult.PathMissing("missing"), GameOperationErrorCode.Uninstall,
            localizer.F(LocalizationKeys.GamePathMissing, "missing"));
        Check(new GameUninstallResult.PathProtected("protected"), GameOperationErrorCode.Uninstall,
            localizer.F(LocalizationKeys.GamePathProtected, "protected"));
        Check(new GameUninstallResult.InvalidDirectoryName("expected"), GameOperationErrorCode.Uninstall,
            localizer.F(LocalizationKeys.GameDirectoryNameInvalid, "expected"));
        Check(new GameUninstallResult.MetadataMissing("config.json"), GameOperationErrorCode.Uninstall,
            localizer.F(LocalizationKeys.GameConfigMetadataMissing, "config.json"));
        Check(new GameUninstallResult.PathGuardRefused("guarded"), GameOperationErrorCode.System,
            localizer.F(LocalizationKeys.UninstallRefusedByPathGuard, "guarded"));
        Check(new GameUninstallResult.StateReadFailed(), GameOperationErrorCode.System,
            localizer.T(LocalizationKeys.GameInstallationStateReadFailed));
        Check(new GameUninstallResult.StorageFailed(), GameOperationErrorCode.System,
            localizer.T(LocalizationKeys.UninstallFailureGeneric));
    }
}
