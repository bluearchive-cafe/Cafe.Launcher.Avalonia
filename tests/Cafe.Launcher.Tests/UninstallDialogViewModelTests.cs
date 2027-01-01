using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class UninstallDialogViewModelTests
{
    private static UninstallDialogViewModel Create(Func<Task>? confirm = null, Func<Task>? logs = null)
    {
        return new UninstallDialogViewModel(new LocalizationService(), confirm ?? (() => Task.CompletedTask),
            logs ?? (() => Task.CompletedTask), _ => true, _ => Task.FromResult<UninstallFootprint?>(default));
    }

    [Fact]
    public void Open_WhileTheSizeIsPending_ShowsTheCalculatingPlaceholderOnlyOnce()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());

        Assert.Equal(new LocalizationService().T(LocalizationKeys.UninstallCalculating), vm.TotalSizeText);
        Assert.True(vm.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public void Open_WhenAnOldMeasurementReturns_OnlyUsesTheCurrentConfirmation()
    {
        var vm = Create();
        var first = vm.Open(new LauncherStatusSnapshot());
        vm.CloseCommand.Execute(null);
        var second = vm.Open(new LauncherStatusSnapshot());
        vm.ApplyFootprint(first, new UninstallFootprint(999, 999));
        var pending = vm.TotalSizeText;
        vm.ApplyFootprint(second, new UninstallFootprint(2048, 1024));
        Assert.NotEqual(pending, vm.TotalSizeText);
        Assert.Equal(FileSizeFormatter.Format(2048), vm.TotalSizeText);
        vm.IsCompatibilitySelected = true;
        Assert.Equal(FileSizeFormatter.Format(3072), vm.TotalSizeText);
    }

    [Fact]
    public void BeginExecution_WhenSizeIsPending_FreezesConfirmationAndBlocksClose()
    {
        var vm = Create();
        var version = vm.Open(new LauncherStatusSnapshot());
        var pending = vm.TotalSizeText;
        Assert.True(vm.BeginExecution());
        Assert.False(vm.BeginExecution());
        Assert.False(vm.ConfirmCommand.CanExecute(null));
        Assert.False(vm.CloseCommand.CanExecute(null));
        vm.CloseCommand.Execute(null);
        vm.ApplyFootprint(version, new UninstallFootprint(100, 10));
        Assert.True(vm.IsVisible);
        Assert.True(vm.IsExecuting);
        Assert.Equal(pending, vm.TotalSizeText);
    }

    [Fact]
    public void ApplyProgress_WhenCallbacksArriveOutOfOrder_DoesNotRegressPercentageOrReplaceTheResult()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());
        vm.BeginExecution();
        Assert.True(vm.IsIndeterminate);
        vm.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.Uninstalling, Progress = 70, ProcessedEntryCount = 74, TotalEntryCount = 100 });
        var detail = vm.ProgressDetail;
        vm.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.Uninstalling, Progress = 30, ProcessedEntryCount = 32, TotalEntryCount = 100 });
        Assert.Equal(70, vm.ProgressValue);
        Assert.Equal(detail, vm.ProgressDetail);
        vm.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.UninstallCleanup, Progress = 95 });
        vm.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.UninstallScanning, Progress = 0 });
        Assert.Equal(UninstallDialogState.Cleanup, vm.State);
        Assert.Equal(95, vm.ProgressValue);
        vm.Complete(new GameOperationResult { Success = true });
        vm.ApplyProgress(new GameOperationProgress { Stage = GameOperationStage.Uninstalling, Progress = 80 });
        Assert.True(vm.IsResult);
        Assert.False(vm.IsExecuting);
        Assert.True(vm.CloseCommand.CanExecute(null));
    }

    [Fact]
    public async Task Complete_WhenThereAreManyLeftovers_ShowsAllPathsAndClosesBeforeOpeningLogs()
    {
        UninstallDialogViewModel? vm = null;
        var logsOpened = false;
        vm = Create(logs: () =>
        {
            Assert.False(vm!.IsVisible);
            logsOpened = true;
            return Task.CompletedTask;
        });
        vm.Open(new LauncherStatusSnapshot());
        vm.BeginExecution();
        var leftovers = Enumerable.Range(0, 20).Select(index => $"C:\\Game\\{index}.bin").ToArray();
        vm.Complete(new GameOperationResult
        {
            Success = true, AffectedFileCount = 30, AffectedBytes = 2048,
            UninstallDetails = new UninstallResultDetails(leftovers, "E:\\CustomPrefix")
        });
        Assert.True(vm.IsVisible);
        Assert.True(vm.HasMetrics);
        Assert.True(vm.HasLeftovers);
        Assert.Equal(20, vm.Leftovers.Count);
        Assert.True(vm.HasKeptPrefix);
        Assert.Equal("E:\\CustomPrefix", vm.KeptPrefixPath);
        await vm.ViewLogsCommand.ExecuteAsync(null);
        Assert.True(logsOpened);
    }

    [Fact]
    public async Task CopyLeftoversAsync_WhenClipboardFails_KeepsTheFullListAvailableAndResetsOnCollapse()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());
        vm.BeginExecution();
        string[] paths = [@"C:\Game\a.bin", @"C:\Game\b.bin"];
        vm.Complete(new GameOperationResult { Success = true, UninstallDetails = new UninstallResultDetails(paths, null) });
        Assert.False(vm.IsLeftoversExpanded);
        Assert.Empty(vm.LeftoverPathsText);
        vm.IsLeftoversExpanded = true;

        await vm.CopyLeftoversAsync(null);
        Assert.True(vm.Copy.Failed);
        await vm.CopyLeftoversAsync(_ => throw new InvalidOperationException());
        Assert.True(vm.Copy.Failed);
        Assert.False(vm.Copy.Copied);
        Assert.Equal(string.Join(Environment.NewLine, paths), vm.LeftoverPathsText);
        vm.IsLeftoversExpanded = false;
        Assert.False(vm.Copy.Failed);
    }

    [Fact]
    public async Task CopyLeftoversAsync_WhenClosedDuringWrite_IgnoresLateFeedback()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());
        vm.BeginExecution();
        vm.Complete(new GameOperationResult { Success = true, UninstallDetails = new UninstallResultDetails(["a", "b"], "kept") });
        vm.IsLeftoversExpanded = true;
        var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? copied = null;
        var task = vm.CopyLeftoversAsync(text => { copied = text; return write.Task; });
        Assert.Equal($"a{Environment.NewLine}b", copied);
        vm.CloseCommand.Execute(null);
        vm.Open(new LauncherStatusSnapshot());
        write.SetResult();
        await task;
        Assert.False(vm.Copy.Copied);
        Assert.False(vm.Copy.Failed);
        Assert.False(vm.IsLeftoversExpanded);
    }

    [Fact]
    public void Complete_WhenTheWorkflowFails_PreservesItsReasonWithoutInventingDeletionMetrics()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());
        vm.BeginExecution();
        vm.Complete(new GameOperationResult { Message = "access denied" });
        Assert.True(vm.IsVisible);
        Assert.True(vm.IsFailed);
        Assert.False(vm.HasMetrics);
        Assert.Equal("access denied", vm.ResultMessage);
        Assert.True(vm.HasLogAction);
    }

    [Fact]
    public void Open_WhenReopened_ResetsTheCompatibilitySelectionAndPreviousResult()
    {
        var vm = Create();
        vm.Open(new LauncherStatusSnapshot());
        vm.IsCompatibilitySelected = true;
        vm.BeginExecution();
        vm.Complete(new GameOperationResult { Success = true });
        vm.CloseCommand.Execute(null);
        vm.Open(new LauncherStatusSnapshot());
        Assert.True(vm.IsConfirmation);
        Assert.False(vm.IsCompatibilitySelected);
        Assert.False(vm.HasMetrics);
        Assert.False(vm.HasLeftovers);
    }
}
