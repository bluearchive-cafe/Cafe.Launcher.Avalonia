using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed partial class GameOperationsViewModelTests
{
    private static LauncherStatusSnapshot StateSnapshot(LauncherRuntimeState state, string gamePath = "", string? decompressionSize = null) => new()
    {
        RuntimeState = state,
        LocalGame = new LocalInstallationState { GamePath = gamePath },
        Remote = decompressionSize is null ? new LauncherRemoteState()
            : new LauncherRemoteState { GameConfig = new GameConfigResponse { DecompressionSize = decompressionSize } }
    };

    [Theory]
    [InlineData(true, true, "target", 1)]
    [InlineData(false, true, "target", 0)]
    [InlineData(true, false, "target", 0)]
    [InlineData(true, true, "other", 0)]
    public async Task LaunchWhenFinished_RequiresOptInSuccessAndSamePath(bool selected, bool success, string path, int calls)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "target"));
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.InstallCompletion = completion;
        ctx.ViewModel.RefreshRequested += _ => { ctx.ViewModel.ApplySnapshot(ReadySnapshot(path)); return Task.CompletedTask; };
        var running = ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        ctx.ViewModel.LaunchWhenFinished = selected;
        completion.SetResult(success
            ? new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1)
            : new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline"));
        await running;
        Assert.Equal(calls, ctx.Backend.LaunchCallCount);
        Assert.False(ctx.ViewModel.LaunchWhenFinished);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ConfirmInstall_CreatesShortcutOnlyWhenSelectedAndSuccessful(bool selected, bool success)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "target"));
        ctx.ViewModel.CommitInstallPathAsync = _ => Task.FromResult(true);
        ctx.Backend.InstallResult = success
            ? new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1)
            : new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline");
        ctx.ViewModel.RefreshRequested += _ => { ctx.ViewModel.ApplySnapshot(ReadySnapshot("target")); return Task.CompletedTask; };
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        ctx.ViewModel.CreateInstallDesktopShortcut = selected;
        await ctx.ViewModel.ConfirmInstallCommand.ExecuteAsync(null);

        Assert.Equal(selected && success, ctx.ShortcutService.LastSnapshot is not null);
        Assert.Equal(success, ctx.ViewModel.CanLaunchTaskResult);
        if (selected && success) Assert.Equal("target", ctx.ShortcutService.LastSnapshot!.LocalGame.GamePath);
    }

    [Fact]
    public async Task InstallPreparation_FormatsSeparateSizesAndDiscardsShortcutDraft()
    {
        var ctx = CreateContext();
        ctx.Backend.InstallDownloadBytes = 1610612736;
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, decompressionSize: "2 GB"));
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);

        Assert.Equal(ctx.Localizer.F(LocalizationKeys.TaskInstallDownloadSize, $"{1.5:0.00} GB"), ctx.ViewModel.InstallDownloadSizeText);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.TaskInstallRequiredSize, $"{2:0.00} GB"), ctx.ViewModel.InstallRequiredSizeText);
        ctx.ViewModel.CreateInstallDesktopShortcut = false;
        ctx.ViewModel.CloseTaskCommand.Execute(null);
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.CreateInstallDesktopShortcut);
        Assert.Null(ctx.ShortcutService.LastSnapshot);
    }

    [Fact]
    public async Task InstallPreparation_ClosedPreviewCannotOverwriteNewPreparation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        var pending = new TaskCompletionSource<long?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.InstallSizeCompletion = pending;

        var opening = ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        ctx.ViewModel.CloseTaskCommand.Execute(null);
        pending.SetResult(1073741824);
        await opening;

        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.TaskInstallDownloadSize, "—"), ctx.ViewModel.InstallDownloadSizeText);
        ctx.Backend.InstallSizeCompletion = null;
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.TaskInstallRequiredSize, "—"), ctx.ViewModel.InstallRequiredSizeText);
    }

    [Fact]
    public async Task Task_WhenHidden_CompletesWithoutOpeningAndOffersResultOnce()
    {
        var ctx = CreateContext();
        var notices = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.InstallCompletion = completion;

        var running = ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsTaskCardVisible);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        ctx.ViewModel.SetTaskSurfaceVisibility(false, false);
        ctx.ViewModel.CloseTaskCommand.Execute(null);
        Assert.True(ctx.ViewModel.IsTaskExecuting);
        Assert.Equal(0, ctx.Backend.StopCallCount);

        completion.SetResult(new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1));
        await running;
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.True(ctx.ViewModel.HasTaskResult);
        Assert.Empty(notices);

        ctx.ViewModel.SetTaskSurfaceVisibility(true, false, awaitingDecision: true);
        Assert.Empty(notices);
        ctx.ViewModel.SetTaskSurfaceVisibility(true, false);
        var notice = Assert.Single(notices);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TaskViewResult), notice.Action!.Label);
        notice.Action.Invoke();
        Assert.True(ctx.ViewModel.IsTaskCardVisible);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.InstallUpdateCompleted), ctx.ViewModel.TaskMessage);
        Assert.Equal(0, ctx.Backend.LaunchCallCount);
    }

    [Fact]
    public async Task Task_StopWaitsForCleanupAndKeepsNewOperationsBlocked()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.RepairCompletion = completion;

        var running = ctx.ViewModel.RepairAsync();
        ctx.ViewModel.RequestStopCommand.Execute(null);
        Assert.True(ctx.Dialogs.StopConfirm.IsVisible);
        await ctx.Dialogs.StopConfirm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(ctx.ViewModel.IsTaskStopping);
        Assert.True(ctx.ViewModel.IsTaskExecuting);
        Assert.False(ctx.ViewModel.CanStopTask);
        Assert.False(ctx.ViewModel.CanRetryTask);
        Assert.False(ctx.ViewModel.CanManageGame);
        ctx.ViewModel.CloseTaskCommand.Execute(null);
        ctx.Shell.IsBusy = false;
        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);
        Assert.Equal(0, ctx.Backend.LaunchCallCount);

        completion.SetResult(new GameDownloadResult.Stopped(GameOperation.Repair));
        await running;
        Assert.False(ctx.ViewModel.IsTaskExecuting);
        Assert.False(ctx.ViewModel.IsTaskStopping);
        Assert.True(ctx.ViewModel.CanManageGame);
        Assert.False(ctx.ViewModel.IsTaskFailed);
    }

    [Fact]
    public async Task InstallPreparation_CancelKeepsSavedPathAndPreviousResult()
    {
        var ctx = CreateContext();
        var snapshot = StateSnapshot(LauncherRuntimeState.NotInstalled, "original");
        ctx.ViewModel.ApplySnapshot(snapshot);
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "old failure");
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        var writes = 0;
        ctx.ViewModel.CommitInstallPathAsync = _ => { writes++; return Task.FromResult(true); };
        ctx.ViewModel.PickInstallPathAsync = _ => Task.FromResult<string?>("draft");

        ctx.ViewModel.OpenInstallPreparationCommand.Execute(null);
        await ctx.ViewModel.ChooseInstallPathCommand.ExecuteAsync(null);
        Assert.Equal("draft", ctx.ViewModel.InstallPathDraft);
        ctx.ViewModel.CloseTaskCommand.Execute(null);
        Assert.Equal(0, writes);
        Assert.Equal("original", snapshot.LocalGame.GamePath);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ErrorNetworkUnavailable), ctx.ViewModel.TaskMessage);
        ctx.ViewModel.OpenInstallPreparationCommand.Execute(null);
        Assert.Equal("original", ctx.ViewModel.InstallPathDraft);
    }

    [Fact]
    public async Task ConfirmInstall_CommitsDraftBeforeUsingRefreshedSnapshot()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "old"));
        ctx.ViewModel.CommitInstallPathAsync = path =>
        {
            Assert.Equal(0, ctx.Backend.InstallCallCount);
            ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, path));
            return Task.FromResult(true);
        };
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsInstallPreparing);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        ctx.ViewModel.InstallPathDraft = "new";
        await ctx.ViewModel.ConfirmInstallCommand.ExecuteAsync(null);
        Assert.Equal("new", ctx.Backend.LastInstallSnapshot!.LocalGame.GamePath);
        Assert.False(ctx.ViewModel.IsInstallPreparing);
        Assert.True(ctx.ViewModel.HasTaskResult);
    }

    [Fact]
    public async Task IdentifyInstalledGame_PicksFolderBeforeCommittingWithoutStartingDownload()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "draft"));
        int picks = 0, commits = 0;
        ctx.ViewModel.PickInstallPathAsync = path => { Assert.Equal("draft", path); picks++; return Task.FromResult<string?>("existing"); };
        ctx.ViewModel.CommitInstallPathAsync = path => { Assert.Equal(1, picks); Assert.Equal("existing", path); commits++; return Task.FromResult(true); };

        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        await ctx.ViewModel.IdentifyInstalledGameCommand.ExecuteAsync(null);
        Assert.Equal((1, 1, 0), (picks, commits, ctx.Backend.InstallCallCount));
        Assert.Null(ctx.ShortcutService.LastSnapshot);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task IdentifyInstalledGame_CancelLeavesDraftAndPreparationUnchanged(string? picked)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "original"));
        ctx.ViewModel.PickInstallPathAsync = _ => Task.FromResult(picked);
        var commits = 0;
        ctx.ViewModel.CommitInstallPathAsync = _ => { commits++; return Task.FromResult(true); };

        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        ctx.ViewModel.InstallPathDraft = "draft";
        await ctx.ViewModel.IdentifyInstalledGameCommand.ExecuteAsync(null);

        Assert.Equal(0, commits);
        Assert.Equal("draft", ctx.ViewModel.InstallPathDraft);
        Assert.True(ctx.ViewModel.IsTaskDialogVisible);
        Assert.True(ctx.ViewModel.IsInstallPreparing);
        Assert.False(ctx.ViewModel.IsInstallPathBusy);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        Assert.Null(ctx.ShortcutService.LastSnapshot);
    }

    [Fact]
    public async Task IdentifyInstalledGame_EmptyDraftStillOpensPickerAndBlocksOtherActionsWhilePicking()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        var selection = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picks = 0;
        ctx.ViewModel.PickInstallPathAsync = _ => { picks++; return selection.Task; };
        ctx.ViewModel.CommitInstallPathAsync = _ => Task.FromResult(true);

        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        var locating = ctx.ViewModel.IdentifyInstalledGameCommand.ExecuteAsync(null);
        Assert.Equal(1, picks);
        Assert.True(ctx.ViewModel.IsInstallPathBusy);
        Assert.False(ctx.ViewModel.CanChooseInstallPath);
        Assert.False(ctx.ViewModel.CanStartInstall);
        Assert.False(ctx.ViewModel.CloseTaskCommand.CanExecute(null));

        selection.SetResult("existing");
        await locating;
        Assert.False(ctx.ViewModel.IsInstallPathBusy);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.Ready)]
    [InlineData(LauncherRuntimeState.Corrupted)]
    public async Task RetryTask_RechecksAdmissionAndRetainsOldResultWhenRejected(LauncherRuntimeState state)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline");
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        ctx.ViewModel.ApplySnapshot(Snapshot(state));
        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.InstallCallCount);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ErrorNetworkUnavailable), ctx.ViewModel.TaskMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryTask_UsesCurrentPreferencesButNeverRedirectsTarget(bool changePath)
    {
        var ctx = CreateContext();
        var original = StateSnapshot(LauncherRuntimeState.NotInstalled, "original");
        ctx.ViewModel.ApplySnapshot(original);
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline");
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        var latest = StateSnapshot(LauncherRuntimeState.NotInstalled, changePath ? "different" : "original");
        ctx.ViewModel.ApplySnapshot(latest);
        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);

        Assert.Equal(changePath ? 1 : 2, ctx.Backend.InstallCallCount);
        Assert.Same(changePath ? original : latest, ctx.Backend.LastInstallSnapshot);
    }

    [Fact]
    public async Task RetryTask_WhenOnlyStateRefreshFails_KeepsPreviousResult()
    {
        var ctx = CreateContext();
        var notices = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "original failure");
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.RemoteUnavailable));
        ctx.ViewModel.RefreshRequested += _ => throw new IOException("refresh failed");

        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.InstallCallCount);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ErrorNetworkUnavailable), ctx.ViewModel.TaskMessage);
        Assert.False(ctx.ViewModel.IsTaskExecuting);
        Assert.Empty(notices);
        Assert.Contains(nameof(IOException), ctx.ViewModel.OperationError!.TechnicalDetails, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GameOperationKind.Repair, LauncherRuntimeState.Ready, LocalizationKeys.TaskRepairFailed)]
    [InlineData(GameOperationKind.Download, LauncherRuntimeState.UpdateAvailable, LocalizationKeys.TaskUpdateFailed)]
    public async Task AutomaticResume_WhenPreparationFails_RetryKeepsOperationKind(
        GameOperationKind kind, LauncherRuntimeState runtimeState, LocalizationKeys failureTitle)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(runtimeState, "target"));
        ctx.Backend.ResumeProgress = new GameOperationProgress { OperationKind = kind, Stage = GameOperationStage.Idle, Progress = -1 };
        ctx.Backend.ResumeResult = new GameDownloadResult.FileOperationFailed(
            kind == GameOperationKind.Repair ? GameOperation.Repair : GameOperation.InstallOrUpdate, "Directory preparation failed.");

        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);
        Assert.Equal(ctx.Localizer.T(failureTitle), ctx.ViewModel.TaskTitle);
        Assert.True(ctx.ViewModel.HasTaskResult);
        Assert.True(ctx.ViewModel.CanRetryTask);
        Assert.False(ctx.ViewModel.IsTaskExecuting);

        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);
        Assert.Equal(kind == GameOperationKind.Repair ? 1 : 0, ctx.Backend.RepairCallCount);
        Assert.Equal(kind == GameOperationKind.Download ? 1 : 0, ctx.Backend.InstallCallCount);
    }

    [Fact]
    public async Task AutomaticResume_RepairResultWithoutProgress_RetriesRepairAndShowsNoChanges()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.Ready, "target"));
        ctx.Backend.ResumeResult = new GameDownloadResult.VerificationFailed(GameOperation.Repair, 4, 2);
        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TaskRepairFailed), ctx.ViewModel.TaskTitle);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.VerificationFailed, 2), ctx.ViewModel.TaskMessage);
        Assert.True(ctx.ViewModel.CanRetryTask);
        ctx.Backend.RepairResult = new GameDownloadResult.NoChanges(GameOperation.Repair);
        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);

        Assert.Equal(1, ctx.Backend.RepairCallCount);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.RepairNoChanges), ctx.ViewModel.TaskMessage);
        Assert.False(ctx.ViewModel.CanRetryTask);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallOrUpdate_WhenPreflightBlocks_ShowsReasonWithoutOfferingRetry(bool processRunning)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.UpdateAvailable, "target"));
        ctx.Backend.InstallResult = processRunning
            ? new GameDownloadResult.ProcessBlocked(GameOperation.InstallOrUpdate, new GameProcessBlock.Running(["BlueArchive"]))
            : new GameDownloadResult.InsufficientDiskSpace(GameOperation.InstallOrUpdate);

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.True(ctx.ViewModel.IsTaskFailed);
        Assert.False(ctx.ViewModel.CanRetryTask);
        Assert.Equal(processRunning ? ctx.Localizer.F(LocalizationKeys.GameExecutableRunning, "BlueArchive.exe")
            : ctx.Localizer.T(LocalizationKeys.DiskSpaceInsufficient), ctx.ViewModel.TaskMessage);
    }

    [Theory]
    [InlineData("Stopped", false, true)]
    [InlineData("AccessDenied", true, true)]
    [InlineData("UnexpectedFailure", true, true)]
    [InlineData("PathMissing", true, false)]
    [InlineData("CdnConfigurationIncomplete", true, false)]
    [InlineData("RemoteConfigurationIncomplete", true, false)]
    [InlineData("Rejected", true, false)]
    public async Task InstallOrUpdate_StructuredOutcome_ControlsRetryAvailability(string outcomeKind, bool expectedFailed, bool expectedCanRetry)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.UpdateAvailable, "target"));
        ctx.Backend.InstallResult = outcomeKind switch
        {
            "Stopped" => new GameDownloadResult.Stopped(GameOperation.InstallOrUpdate),
            "AccessDenied" => new GameDownloadResult.AccessDenied(GameOperation.InstallOrUpdate, "target"),
            "UnexpectedFailure" => new GameDownloadResult.UnexpectedFailure(GameOperation.InstallOrUpdate, "boom"),
            "PathMissing" => new GameDownloadResult.PathMissing(GameOperation.InstallOrUpdate),
            "CdnConfigurationIncomplete" => new GameDownloadResult.CdnConfigurationIncomplete(GameOperation.InstallOrUpdate),
            "RemoteConfigurationIncomplete" => new GameDownloadResult.RemoteConfigurationIncomplete(GameOperation.InstallOrUpdate),
            "Rejected" => new GameDownloadResult.Rejected(GameOperation.InstallOrUpdate),
            _ => throw new ArgumentOutOfRangeException(nameof(outcomeKind))
        };

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Equal(expectedFailed, ctx.ViewModel.IsTaskFailed);
        Assert.Equal(expectedCanRetry, ctx.ViewModel.CanRetryTask);
    }

    [Fact]
    public async Task AutomaticResume_ShowsOnlyPanelProgressAndDoesNotReopenOnCompletion()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.ResumeProgress = new GameOperationProgress { OperationKind = GameOperationKind.Repair, Stage = GameOperationStage.RepairCheck, Progress = 25 };
        var completion = new TaskCompletionSource<GameDownloadResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.ResumeCompletion = completion;

        var running = ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);
        Assert.True(ctx.ViewModel.IsTaskExecuting);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.Equal(25, ctx.ViewModel.ProgressValue);
        Assert.True(ctx.ViewModel.IsTaskCardVisible);

        completion.SetResult(new GameDownloadResult.Completed(GameOperation.Repair, 1));
        await running;
        Assert.True(ctx.ViewModel.HasTaskResult);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
    }

    [Fact]
    public async Task TaskResult_OldNotificationCannotOpenANewerResult()
    {
        var ctx = CreateContext();
        var notices = SubscribeSnackbars(ctx);
        ctx.ViewModel.SetTaskSurfaceVisibility(true, false);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.ResumeResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "old");
        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);
        var oldAction = Assert.Single(notices).Action!;

        ctx.Backend.ResumeResult = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1);
        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);
        var reveals = 0;
        ctx.ViewModel.TaskSurfaceRequested += () => reveals++;
        oldAction.Invoke();
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.Equal(0, reveals);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.InstallUpdateCompleted), ctx.ViewModel.TaskMessage);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.Corrupted, LocalizationKeys.Repair, "Tools")]
    [InlineData(LauncherRuntimeState.UpdateAvailable, LocalizationKeys.UpdateGame, "Update")]
    public async Task SuccessfulResult_WhenStateLaterRequiresAnotherAction_NamesPrimaryActionByState(
        LauncherRuntimeState state, LocalizationKeys label, string icon)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.RepairResult = new GameDownloadResult.Completed(GameOperation.Repair, 1);
        await ctx.ViewModel.RepairAsync();
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.RepairCompleted), ctx.ViewModel.TaskTitle);

        ctx.ViewModel.ApplySnapshot(Snapshot(state));
        Assert.Equal(ctx.Localizer.T(label), ctx.ViewModel.PrimaryActionText);
        Assert.Equal(icon, ctx.ViewModel.PrimaryActionIcon);
        Assert.True(ctx.ViewModel.HasTaskResult);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.RepairCompleted), ctx.ViewModel.TaskTitle);
    }

    [Fact]
    public async Task SuccessfulResult_WhenStateRequiresRepair_PrimaryActionRequestsRepairInsteadOfReopeningResult()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.RepairResult = new GameDownloadResult.Completed(GameOperation.Repair, 1);
        await ctx.ViewModel.RepairAsync();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.Corrupted));

        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.True(ctx.Dialogs.RepairConfirm.IsVisible);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
    }

    [Fact]
    public async Task PrimaryAction_WhenFailedResultIsRetained_RevealsItEvenWhileBusy()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.RepairResult = new GameDownloadResult.NetworkFailed(GameOperation.Repair, "offline");
        await ctx.ViewModel.RepairAsync();
        var failureTitle = ctx.ViewModel.TaskTitle;

        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.Corrupted));
        ctx.Shell.IsBusy = true;
        var reveals = 0;
        ctx.ViewModel.TaskSurfaceRequested += () => reveals++;

        Assert.Equal(failureTitle, ctx.ViewModel.PrimaryActionText);
        Assert.Equal("AlertCircleOutline", ctx.ViewModel.PrimaryActionIcon);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        Assert.True(ctx.ViewModel.IsTaskResultOnPrimary);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(1, reveals);
        Assert.False(ctx.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task ActiveGameSession_PrimaryActionSwitchesToTerminateAndRestoresStartGameAfterConfirmation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.FindRunningGameResult = ["BlueArchive"];
        ctx.Backend.TerminateGameResult = new GameProcessTerminationResult(GameProcessTerminationStatus.Terminated, ["BlueArchive"], []);
        ctx.SessionMonitor.Transition(GameSessionState.Running);

        Assert.True(ctx.ViewModel.IsGameSessionActive);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TerminateGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("StopCircleOutline", ctx.ViewModel.PrimaryActionIcon);

        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.True(ctx.Dialogs.TerminateGameConfirm.IsVisible);
        Assert.Equal(0, ctx.Backend.LaunchCallCount);

        await ctx.Dialogs.TerminateGameConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.TerminateGameCallCount);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.False(ctx.ViewModel.IsGameSessionActive);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.StartGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("PlayCircle", ctx.ViewModel.PrimaryActionIcon);
    }

    [Fact]
    public async Task BeginTask_FromInstallPreparation_NotifiesPresentationOnceInsteadOfPerFlag()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "target"));
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsInstallPreparing);

        int primaryChanges = 0, hasTaskChanges = 0;
        ctx.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GameOperationsViewModel.PrimaryActionText)) primaryChanges++;
            if (e.PropertyName == nameof(GameOperationsViewModel.HasTask)) hasTaskChanges++;
        };
        ctx.ViewModel.BeginTask(GameOperationKind.Download, automatic: false);
        Assert.True(ctx.ViewModel.IsTaskExecuting);
        Assert.False(ctx.ViewModel.IsInstallPreparing);
        Assert.Equal((1, 1), (primaryChanges, hasTaskChanges));
    }

    [Fact]
    public async Task CanStartInstall_WhenDiskSpaceBlocked_UnblocksForDifferentPathAndRechecksAfterCommit()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "C:/Games/Old"));
        ctx.Shell.IsInstallBlockedByDiskSpace = true;

        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.CanCommitInstall);
        Assert.False(ctx.ViewModel.CanStartInstall);

        ctx.ViewModel.InstallPathDraft = "D:/Games/New";
        Assert.True(ctx.ViewModel.CanStartInstall);
        ctx.ViewModel.CommitInstallPathAsync = _ => Task.FromResult(true);
        await ctx.ViewModel.ConfirmInstallCommand.ExecuteAsync(null);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
    }

    [Fact]
    public void TaskCapabilities_ReflectSnapshotAndShellBusyState()
    {
        var ctx = CreateContext();
        Assert.False(ctx.ViewModel.CanTerminateGame);
        Assert.False(ctx.ViewModel.CanRepairGame);
        Assert.False(ctx.ViewModel.CanUninstallGame);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.Close), ctx.ViewModel.TaskCloseText);

        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        Assert.True(ctx.ViewModel.CanTerminateGame);
        Assert.True(ctx.ViewModel.CanRepairGame);
        Assert.True(ctx.ViewModel.CanUninstallGame);

        ctx.Shell.IsBusy = true;
        Assert.False(ctx.ViewModel.CanManageGame);
        Assert.False(ctx.ViewModel.CanTerminateGame);
        Assert.False(ctx.ViewModel.CanRepairGame);
        Assert.False(ctx.ViewModel.CanUninstallGame);
        Assert.False(ctx.ViewModel.CanUsePrimaryAction);

        ctx.Shell.IsBusy = false;
        ctx.ViewModel.BeginTask(GameOperationKind.Download, automatic: false);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TaskHide), ctx.ViewModel.TaskCloseText);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, true, nameof(GameOperationErrorCode.None), LocalizationKeys.TaskInstallCompleted, "Check")]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, false, nameof(GameOperationErrorCode.Stopped), LocalizationKeys.TaskInstallStopped, "Stop")]
    [InlineData(LauncherRuntimeState.NotInstalled, GameOperationKind.Download, false, nameof(GameOperationErrorCode.Network), LocalizationKeys.TaskInstallFailed, "AlertCircleOutline")]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download, true, nameof(GameOperationErrorCode.None), LocalizationKeys.TaskUpdateCompleted, "Check")]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download, false, nameof(GameOperationErrorCode.Stopped), LocalizationKeys.TaskUpdateStopped, "Stop")]
    [InlineData(LauncherRuntimeState.UpdateAvailable, GameOperationKind.Download, false, nameof(GameOperationErrorCode.Network), LocalizationKeys.TaskUpdateFailed, "AlertCircleOutline")]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, true, nameof(GameOperationErrorCode.None), LocalizationKeys.RepairCompleted, "Check")]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, false, nameof(GameOperationErrorCode.Stopped), LocalizationKeys.TaskRepairStopped, "Stop")]
    [InlineData(LauncherRuntimeState.Ready, GameOperationKind.Repair, false, nameof(GameOperationErrorCode.Network), LocalizationKeys.TaskRepairFailed, "AlertCircleOutline")]
    public void TaskTitleAndIcon_ReflectOperationKindAndTerminalOutcome(
        LauncherRuntimeState runtimeState, GameOperationKind kind, bool success, string errorCodeName, LocalizationKeys expectedTitleKey, string expectedIcon)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(runtimeState, "target"));
        ctx.ViewModel.BeginTask(kind, automatic: false);
        ((IGameOperationJourneyHost)ctx.ViewModel).Present(new GameOperationPresentation.Completed(
            new GameOperationResult { Success = success, ErrorCode = Enum.Parse<GameOperationErrorCode>(errorCodeName), Message = "result" }));

        Assert.Equal(ctx.Localizer.T(expectedTitleKey), ctx.ViewModel.TaskTitle);
        Assert.Equal(expectedIcon, ctx.ViewModel.TaskIcon);
    }

    [Fact]
    public async Task TaskTitleAndIcon_ReflectPreparationStoppingAndActiveProgressStages()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "draft-path"));
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.InstallGame), ctx.ViewModel.TaskTitle);
        Assert.Equal("Download", ctx.ViewModel.TaskIcon);
        Assert.Equal("draft-path", ctx.ViewModel.TaskPath);

        ctx.ViewModel.BeginTask(GameOperationKind.Download, automatic: false);
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.UpdateCheck });
        Assert.Equal("Magnify", ctx.ViewModel.TaskIcon);
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.VerificationRetry });
        Assert.Equal("Refresh", ctx.ViewModel.TaskIcon);
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.Downloading, Progress = 10 });
        ctx.ViewModel.CheckTaskActivity(TimeSpan.FromSeconds(35));
        Assert.Equal("ClockOutline", ctx.ViewModel.TaskIcon);
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.Paused, IsPaused = true });
        Assert.Equal("Pause", ctx.ViewModel.TaskIcon);
        ctx.ViewModel.IsTaskStopping = true;
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TaskStopping), ctx.ViewModel.TaskTitle);
        Assert.Equal("Stop", ctx.ViewModel.TaskIcon);
    }

    [Fact]
    public async Task PrimaryActionAndLaunchTaskResult_WhenInstallSucceeds_ClosesTaskAndLaunchesGame()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "target"));
        ctx.Backend.InstallResult = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1);
        ctx.Backend.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.ViewModel.RefreshRequested += _ => { ctx.ViewModel.ApplySnapshot(ReadySnapshot("target")); return Task.CompletedTask; };

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.CanLaunchTaskResult);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.StartGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("PlayCircle", ctx.ViewModel.PrimaryActionIcon);

        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.False(ctx.ViewModel.HasTaskResult);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.Equal(1, ctx.Backend.LaunchCallCount);

        await ctx.ViewModel.LaunchTaskResultCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.LaunchCallCount);
    }

    [Fact]
    public async Task PrimaryAction_ReflectsSnapshotAndBusyStateInPresentationAndExecution()
    {
        var ctx = CreateContext();
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.InstallGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("Download", ctx.ViewModel.PrimaryActionIcon);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal((0, 0), (ctx.Backend.LaunchCallCount, ctx.Backend.InstallCallCount));
        Assert.False(ctx.ViewModel.IsInstallPreparing);

        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "target"));
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.InstallGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("Download", ctx.ViewModel.PrimaryActionIcon);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsInstallPreparing);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        ctx.ViewModel.CloseTaskCommand.Execute(null);

        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Shell.IsBusy = true;
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.StartGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("PlayCircle", ctx.ViewModel.PrimaryActionIcon);
        Assert.False(ctx.ViewModel.CanUsePrimaryAction);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(0, ctx.Backend.LaunchCallCount);

        ctx.Shell.IsBusy = false;
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.LaunchCallCount);

        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.UpdateAvailable, "target"));
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UpdateGame), ctx.ViewModel.PrimaryActionText);
        Assert.Equal("Update", ctx.ViewModel.PrimaryActionIcon);
        Assert.True(ctx.ViewModel.CanUsePrimaryAction);
        await ctx.ViewModel.PrimaryActionCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.InstallCallCount);
    }

    [Fact]
    public async Task OpenInstallPreparation_HandlesNullSnapshotCancellationAndPreviewFailure()
    {
        var ctx = CreateContext();
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsInstallPreparing);
        Assert.Equal(string.Empty, ctx.ViewModel.InstallPathDraft);

        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        var unknownText = ctx.Localizer.F(LocalizationKeys.TaskInstallDownloadSize, "—");

        var cancelled = new TaskCompletionSource<long?>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancelled.SetCanceled();
        ctx.Backend.InstallSizeCompletion = cancelled;
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.Equal(unknownText, ctx.ViewModel.InstallDownloadSizeText);

        var faulted = new TaskCompletionSource<long?>(TaskCreationOptions.RunContinuationsAsynchronously);
        faulted.SetException(new InvalidOperationException("remote unavailable"));
        ctx.Backend.InstallSizeCompletion = faulted;
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        Assert.Equal(unknownText, ctx.ViewModel.InstallDownloadSizeText);
    }

    [Fact]
    public async Task InstallPreparationAndShowTask_EnforcePreconditionGuards()
    {
        var ctx = CreateContext();
        var reveals = 0;
        ctx.ViewModel.TaskSurfaceRequested += () => reveals++;

        ctx.ViewModel.ShowTaskCommand.Execute(null);
        Assert.Equal(0, reveals);

        ctx.ViewModel.PickInstallPathAsync = _ => Task.FromResult<string?>("picked");
        await ctx.ViewModel.ChooseInstallPathCommand.ExecuteAsync(null);
        Assert.Equal(string.Empty, ctx.ViewModel.InstallPathDraft);

        ctx.ViewModel.ApplySnapshot(StateSnapshot(LauncherRuntimeState.NotInstalled, "original"));
        await ctx.ViewModel.OpenInstallPreparationCommand.ExecuteAsync(null);
        ctx.ViewModel.ShowTaskCommand.Execute(null);
        Assert.Equal(0, reveals);

        ctx.ViewModel.PickInstallPathAsync = _ => Task.FromResult<string?>("   ");
        await ctx.ViewModel.ChooseInstallPathCommand.ExecuteAsync(null);
        Assert.Equal("original", ctx.ViewModel.InstallPathDraft);

        ctx.ViewModel.CommitInstallPathAsync = null;
        await ctx.ViewModel.ConfirmInstallCommand.ExecuteAsync(null);
        ctx.ViewModel.CommitInstallPathAsync = _ => Task.FromResult(false);
        await ctx.ViewModel.ConfirmInstallCommand.ExecuteAsync(null);
        Assert.Equal(0, ctx.Backend.InstallCallCount);

        var commits = 0;
        ctx.ViewModel.PickInstallPathAsync = null;
        ctx.ViewModel.CommitInstallPathAsync = _ => { commits++; return Task.FromResult(true); };
        await ctx.ViewModel.IdentifyInstalledGameCommand.ExecuteAsync(null);
        Assert.Equal(0, commits);
    }

    [Fact]
    public async Task CompleteTask_WhenStopConfirmIsVisible_ClosesStopConfirmAndNotifiesResultSeverity()
    {
        var ctx = CreateContext();
        var notices = SubscribeSnackbars(ctx);
        ctx.ViewModel.SetTaskSurfaceVisibility(windowPresenting: true, unobscured: false);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.RepairCompletion = completion;

        var running = ctx.ViewModel.RepairAsync();
        ctx.ViewModel.RequestStopCommand.Execute(null);
        Assert.True(ctx.Dialogs.StopConfirm.IsVisible);

        completion.SetResult(new GameDownloadResult.Stopped(GameOperation.Repair));
        await running;
        Assert.False(ctx.Dialogs.StopConfirm.IsVisible);
        Assert.Equal(MessageSeverity.Warning, Assert.Single(notices).Severity);

        ctx.ViewModel.BeginTask(GameOperationKind.Repair, automatic: false);
        ((IGameOperationJourneyHost)ctx.ViewModel).Present(new GameOperationPresentation.Completed(
            new GameOperationResult { ErrorCode = GameOperationErrorCode.Network, Message = "network error" }));
        Assert.Equal(2, notices.Count);
        Assert.Equal(MessageSeverity.Error, notices[1].Severity);
    }
}
