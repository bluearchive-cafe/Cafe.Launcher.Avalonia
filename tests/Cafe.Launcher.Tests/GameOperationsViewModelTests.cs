using System.Reflection;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed partial class GameOperationsViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose() => tempDir.Dispose();

    [Fact]
    public void LegacyDelegateProperties_AreRemoved()
    {
        var names = typeof(GameOperationsViewModel)
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(p => p.Name);

        foreach (var legacy in new[] { "GetSnapshot", "RequestRefreshAsync", "RequestRefreshAfterPersistedResumeAsync", "ApplySnapshotAsync", "MinimizeWindow" })
            Assert.DoesNotContain(legacy, names);
    }

    [Fact]
    public void ApplyProgress_ForUninstall_ShowsScanningThenProcessedEntries()
    {
        var ctx = CreateContext();
        ctx.ViewModel.Uninstall.Open(ReadySnapshot());
        ctx.ViewModel.Uninstall.BeginExecution();
        ctx.ViewModel.ApplyProgress(UninstallProgress(GameOperationStage.UninstallScanning));

        Assert.True(ctx.ViewModel.Uninstall.IsIndeterminate);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallScanning), ctx.ViewModel.Uninstall.ProgressDetail);

        ctx.ViewModel.ApplyProgress(UninstallProgress(GameOperationStage.Uninstalling, 47, 50, 100));

        Assert.False(ctx.ViewModel.Uninstall.IsIndeterminate);
        Assert.Equal(47, ctx.ViewModel.Uninstall.ProgressValue);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallProgress, 50, 100), ctx.ViewModel.Uninstall.ProgressDetail);
    }

    [Fact]
    public void UninstallProgress_PresentsOneCurrentStageAndItsDetail()
    {
        var ctx = CreateContext();
        var uninstall = ctx.ViewModel.Uninstall;
        uninstall.Open(ReadySnapshot());
        uninstall.BeginExecution();

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallScanStep), uninstall.ProgressTitle);
        Assert.True(uninstall.IsIndeterminate);

        ctx.ViewModel.ApplyProgress(UninstallProgress(GameOperationStage.Uninstalling, 47));
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallDeletingStep), uninstall.ProgressTitle);
        Assert.False(uninstall.IsIndeterminate);

        ctx.ViewModel.ApplyProgress(UninstallProgress(GameOperationStage.UninstallCleanup, 95));
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallCleanupStep), uninstall.ProgressTitle);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallCleanupDescription), uninstall.ProgressDetail);
        Assert.Equal(95, uninstall.ProgressValue);

        uninstall.Complete(new GameOperationResult { Success = true });
        Assert.False(uninstall.IsExecuting);
    }

    [Theory]
    [InlineData(true, LocalizationKeys.UninstallResultScopeWithCompatibility)]
    [InlineData(false, LocalizationKeys.UninstallResultScopeGameDirectory)]
    public void UninstallResultScope_ReportsTheScopeThatWasExecuted(bool withCompatibility, LocalizationKeys expectedKey)
    {
        var ctx = CreateContext();
        var uninstall = ctx.ViewModel.Uninstall;
        uninstall.Open(ReadySnapshot());
        uninstall.IsCompatibilitySelected = withCompatibility;
        uninstall.BeginExecution();
        if (withCompatibility) uninstall.IsCompatibilitySelected = false;
        uninstall.Complete(new GameOperationResult { Success = true, AffectedFileCount = 12, AffectedBytes = 2048 });

        Assert.Equal(ctx.Localizer.T(expectedKey), uninstall.ResultScopeText);
    }

    [Fact]
    public void UninstallTitle_IdentifiesTheGameWhenConfirmingExecutingAndReportingSuccess()
    {
        var ctx = CreateContext();
        var uninstall = ctx.ViewModel.Uninstall;
        var game = ctx.Localizer.T(LocalizationKeys.GameDisplayName);
        uninstall.Open(ReadySnapshot());
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallConfirmTitle, game), uninstall.Title);
        uninstall.BeginExecution();
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallRunningTitle, game), uninstall.Title);
        uninstall.Complete(new GameOperationResult { Success = true });
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallSuccessDescription, game), uninstall.ResultMessage);
    }

    [Fact]
    public async Task RefreshRequested_AwaitsSubscribersStrictlyInRegistrationOrder()
    {
        var ctx = CreateContext();
        var sequence = new List<string>();
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.RemoteUnavailable));
        ctx.ViewModel.RefreshRequested += async _ => { sequence.Add("first-start"); await firstRelease.Task; sequence.Add("first-end"); };
        ctx.ViewModel.RefreshRequested += _ => { sequence.Add("second"); return Task.CompletedTask; };

        var task = ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        await Task.Yield();

        Assert.Equal(["first-start"], sequence);
        firstRelease.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["first-start", "first-end", "second"], sequence);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, true, false)]
    [InlineData(LauncherRuntimeState.Ready, false, true)]
    [InlineData(LauncherRuntimeState.Corrupted, true, false)]
    [InlineData(LauncherRuntimeState.RemoteUnavailable, true, false)]
    public void ApplySnapshot_MapsIdlePanelVisibility(LauncherRuntimeState state, bool installVisible, bool controlVisible)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(state));

        Assert.Equal(installVisible, ctx.ViewModel.IsInstallPanelVisible);
        Assert.Equal(controlVisible, ctx.ViewModel.IsControlPanelVisible);
        Assert.False(ctx.ViewModel.IsProgressPanelVisible);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, "Download")]
    [InlineData(LauncherRuntimeState.Corrupted, "Tools")]
    [InlineData(LauncherRuntimeState.IoFailure, "Refresh")]
    [InlineData(LauncherRuntimeState.RemoteUnavailable, "Refresh")]
    [InlineData(LauncherRuntimeState.BelowLowestVersion, "Update")]
    [InlineData(LauncherRuntimeState.UpdateAvailable, "Update")]
    public void ApplySnapshot_MapsInstallButtonIconToAction(LauncherRuntimeState state, string expectedIconKind)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(state));
        Assert.Equal(expectedIconKind, ctx.ViewModel.InstallButtonIconKind);
    }

    [Fact]
    public void ApplySnapshot_WhenFreshInstallIsBlocked_DisablesCommandAndExplainsShortage()
    {
        var ctx = CreateContext();
        ctx.Shell.IsInstallBlockedByDiskSpace = true;
        ctx.Shell.InstallDiskSpaceMessage = "磁盘空间不足：需要 10GB，可用 6GB。";
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        Assert.False(ctx.ViewModel.InstallOrUpdateCommand.CanExecute(null));
        Assert.Equal(ctx.Shell.InstallDiskSpaceMessage, ctx.ViewModel.InstallButtonToolTip);
    }

    [Fact]
    public void ApplySnapshot_WhenInstallIsNotBlocked_LeavesCommandAvailableAndUsesActionTooltip()
    {
        var ctx = CreateContext();
        ctx.Shell.IsBusy = true;
        ctx.Shell.IsInstallBlockedByDiskSpace = false;
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        Assert.True(ctx.ViewModel.InstallOrUpdateCommand.CanExecute(null));
        Assert.Equal(ctx.ViewModel.InstallButtonText, ctx.ViewModel.InstallButtonToolTip);
    }

    [Fact]
    public void ApplySnapshot_WhenDiskSpaceBlockClears_NotifiesCommandAndRestoresInstallAction()
    {
        var ctx = CreateContext();
        var canExecuteChanged = 0;
        ctx.ViewModel.InstallOrUpdateCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;
        ctx.Shell.IsInstallBlockedByDiskSpace = true;
        ctx.Shell.InstallDiskSpaceMessage = "磁盘空间不足：需要 10GB，可用 6GB。";
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        Assert.False(ctx.ViewModel.InstallOrUpdateCommand.CanExecute(null));
        Assert.Equal(ctx.Shell.InstallDiskSpaceMessage, ctx.ViewModel.InstallButtonToolTip);

        canExecuteChanged = 0;
        ctx.Shell.IsInstallBlockedByDiskSpace = false;
        ctx.Shell.InstallDiskSpaceMessage = "";
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        Assert.True(canExecuteChanged > 0);
        Assert.True(ctx.ViewModel.InstallOrUpdateCommand.CanExecute(null));
        Assert.Equal(ctx.ViewModel.InstallButtonText, ctx.ViewModel.InstallButtonToolTip);
    }

    [Fact]
    public async Task StartGameCommand_WhenLaunchSucceeds_MinimizesWindowAndShowsSuccess()
    {
        var ctx = CreateContext();
        var minimized = false;
        var notifications = SubscribeSnackbars(ctx);
        ctx.Backend.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.ViewModel.MinimizeRequested += () => minimized = true;

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.True(minimized);
        Assert.False(ctx.Shell.IsBusy);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ManifestValidationPassed), ctx.Shell.LaunchCheckValueText);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Success);
    }

    [Fact]
    public async Task StartGameCommand_WhenSavedSettingsChanged_UsesLatestSavedSettingsForLaunch()
    {
        var saved = new LauncherSettings { GameWindowMode = GameWindowModes.Minimized };
        var ctx = CreateContext(settingsService: new StubLauncherSettingsService(saved));
        ctx.Backend.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.Equal(GameWindowModes.Minimized, ctx.Backend.LastLaunchSnapshot?.Settings.GameWindowMode);
    }

    [Fact]
    public async Task StartGameCommand_WhenSavedWindowModeDiffersFromSnapshot_ComputesSizeFromLatestSettings()
    {
        var saved = new LauncherSettings
        {
            GameWindowMode = GameWindowModes.Windowed,
            GameWindowSizeMode = GameWindowSizeModes.FollowLauncher
        };
        var ctx = CreateContext(
            settingsService: new StubLauncherSettingsService(saved),
            windowMetrics: new StubWindowMetricsService(new Avalonia.PixelSize(1440, 900)));
        ctx.Backend.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.Equal(GameWindowModes.Windowed, ctx.Backend.LastLaunchSnapshot?.Settings.GameWindowMode);
        Assert.Equal(1440, ctx.Backend.LastLaunchSnapshot?.LauncherClientWidth);
        Assert.Equal(900, ctx.Backend.LastLaunchSnapshot?.LauncherClientHeight);

        saved.GameWindowMode = GameWindowModes.Minimized;
        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.Equal(GameWindowModes.Minimized, ctx.Backend.LastLaunchSnapshot?.Settings.GameWindowMode);
        Assert.Null(ctx.Backend.LastLaunchSnapshot?.LauncherClientWidth);
        Assert.Null(ctx.Backend.LastLaunchSnapshot?.LauncherClientHeight);
    }

    [Fact]
    public async Task StartGameCommand_WhenAfterLaunchBehaviorExits_RaisesExitInsteadOfMinimize()
    {
        var ctx = CreateContext();
        var (minimized, exited) = (false, false);
        ctx.Backend.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(afterLaunchBehavior: AfterLaunchBehaviors.Exit));
        ctx.ViewModel.MinimizeRequested += () => minimized = true;
        ctx.ViewModel.ExitRequested += () => exited = true;

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.True(exited);
        Assert.False(minimized);
    }

    [Fact]
    public async Task StartGameCommand_WhenLaunchVerificationFindsDamagedFiles_OffersRepairThatRunsOnConfirm()
    {
        var ctx = CreateContext();
        ctx.Backend.LaunchResult = new GameLaunchResult.ValidationFailed(
            new ManifestValidationResult(ManifestValidationStatus.FilesDamaged, MissingFileCount: 1));
        ctx.Backend.RepairResult = new GameDownloadResult.Completed(GameOperation.Repair, 1);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);

        Assert.True(ctx.Dialogs.RepairConfirm.IsVisible);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.LaunchDamageRepairPrompt), ctx.Dialogs.RepairConfirm.Message);

        await ctx.Dialogs.RepairConfirm.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.RepairCallCount);
        Assert.False(ctx.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenInstallationStateIsCorrupted_ShowsRepairDialog()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.Corrupted));
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.True(ctx.Dialogs.RepairConfirm.IsVisible);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenRemoteStateIsUnavailable_RefreshesWithoutDownloading()
    {
        var ctx = CreateContext();
        GameOperationsRefreshMode? mode = null;
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.RemoteUnavailable));
        ctx.ViewModel.RefreshRequested += m => { mode = m; return Task.CompletedTask; };

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Equal(GameOperationsRefreshMode.Normal, mode);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenDownloadCompletes_RefreshesAndAppliesSnapshot()
    {
        var ctx = CreateContext();
        GameOperationsRefreshMode? mode = null;
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        ctx.Backend.InstallResult = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1);
        ctx.ViewModel.RefreshRequested += m => { mode = m; ctx.ViewModel.ApplySnapshot(ReadySnapshot()); return Task.CompletedTask; };

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Equal(1, ctx.Backend.InstallCallCount);
        Assert.Equal(GameOperationsRefreshMode.SkipPersistedResume, mode);
        Assert.True(ctx.ViewModel.IsControlPanelVisible);
        Assert.False(ctx.ViewModel.IsInstallPanelVisible);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.UpdateAvailable, "1.73.0", LocalizationKeys.GameCheckUpdateAvailable)]
    [InlineData(LauncherRuntimeState.Ready, "1.72.0", LocalizationKeys.GameCheckUpdateUpToDate)]
    public async Task CheckForGameUpdateCommand_RefreshesAndReportsVersionSnackbar(
        LauncherRuntimeState refreshedState, string latestVersion, LocalizationKeys expectedKey)
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        GameOperationsRefreshMode? mode = null;
        ctx.ViewModel.RefreshRequested += m =>
        {
            mode = m;
            ctx.ViewModel.ApplySnapshot(new LauncherStatusSnapshot
            {
                RuntimeState = refreshedState,
                Remote = new LauncherRemoteState { GameConfig = new GameConfigResponse { GameLatestVersion = latestVersion } }
            });
            return Task.CompletedTask;
        };

        await ctx.ViewModel.CheckForGameUpdateCommand.ExecuteAsync(null);

        Assert.Equal(GameOperationsRefreshMode.SkipPersistedResume, mode);
        Assert.Contains(notifications, t => t.Message == ctx.Localizer.F(expectedKey, latestVersion));
        Assert.False(ctx.Shell.IsBusy);
    }

    [Theory]
    [InlineData(nameof(GameShortcutStatus.Created), LocalizationKeys.GameShortcutCreated, false)]
    [InlineData(nameof(GameShortcutStatus.UnsupportedPlatform), LocalizationKeys.GameShortcutUnsupported, false)]
    [InlineData(nameof(GameShortcutStatus.GameNotResolved), LocalizationKeys.GameShortcutTargetMissing, true)]
    [InlineData(nameof(GameShortcutStatus.Failed), LocalizationKeys.GameShortcutFailed, true)]
    public async Task CreateGameShortcutCommand_KeepsFailuresNearLaunchControls(
        string statusName, LocalizationKeys expectedKey, bool persistent)
    {
        var status = Enum.Parse<GameShortcutStatus>(statusName);
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        if (status != GameShortcutStatus.Created)
            ctx.ShortcutService.CreationResult = new GameShortcutResult(status, "access denied");
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());

        await ctx.ViewModel.CreateGameShortcutCommand.ExecuteAsync(null);

        Assert.NotNull(ctx.ShortcutService.LastSnapshot);
        if (persistent)
        {
            Assert.Empty(notifications);
            Assert.NotNull(ctx.ViewModel.OperationError);
            Assert.Equal(ctx.Localizer.T(expectedKey), ctx.ViewModel.OperationError.Reason);
            Assert.DoesNotContain("access denied", ctx.ViewModel.OperationError.TechnicalDetails, StringComparison.Ordinal);
        }
        else Assert.Equal(ctx.Localizer.T(expectedKey), Assert.Single(notifications).Message);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public void OpenGameFolderCommand_WhenFolderMissing_ShowsPersistentIssueUntilResolved()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ShortcutService.OpenDirectory = _ => false;
        var snapshot = ReadySnapshot(@"C:\games\missing");
        ctx.ViewModel.ApplySnapshot(snapshot);

        ctx.ViewModel.OpenGameFolderCommand.Execute(null);

        Assert.Equal(snapshot, ctx.ShortcutService.LastSnapshot);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameFolderMissing), ctx.ViewModel.OperationError?.Reason);
        ctx.ShortcutService.OpenDirectory = _ => true;
        ctx.ViewModel.OpenGameFolderCommand.Execute(null);
        Assert.Null(ctx.ViewModel.OperationError);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenBackendFails_RetainsActionableResult()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline");
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Empty(notifications);
        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.True(ctx.ViewModel.IsTaskCardVisible);
        Assert.True(ctx.ViewModel.IsTaskFailed);
        Assert.True(ctx.ViewModel.CanRetryTask);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ErrorNetworkUnavailable), ctx.ViewModel.TaskMessage);
        Assert.Contains("Network", ctx.ViewModel.TaskError!.TechnicalDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("offline", ctx.ViewModel.TaskError.TechnicalDetails, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetryAction_ReflectsSecondAttemptOutcomeWithoutSnackbar(bool secondSuccess)
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "first failure");
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        ctx.Backend.InstallResult = secondSuccess
            ? new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1)
            : new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "second failure");

        await ctx.ViewModel.RetryTaskCommand.ExecuteAsync(null);

        Assert.Equal(!secondSuccess, ctx.ViewModel.IsTaskFailed);
        Assert.Equal(secondSuccess ? ctx.Localizer.T(LocalizationKeys.InstallUpdateCompleted)
            : ctx.Localizer.T(LocalizationKeys.ErrorNetworkUnavailable), ctx.ViewModel.TaskMessage);
        if (!secondSuccess) Assert.Empty(notifications);
        Assert.Equal(2, ctx.Backend.InstallCallCount);
    }

    [Fact]
    public async Task ViewLogAction_RaisesOpenLogViewerRequestOnce()
    {
        var ctx = CreateContext();
        var requests = 0;
        ctx.ViewModel.OpenLogViewerRequested += () => { requests++; return Task.CompletedTask; };
        ctx.Backend.InstallResult = new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline");
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        await ctx.ViewModel.ViewTaskLogCommand.ExecuteAsync(null);

        Assert.False(ctx.ViewModel.IsTaskDialogVisible);
        Assert.True(ctx.ViewModel.HasTaskResult);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task RequestRepairCommand_WhenStateAllowsRepair_ShowsConfirmation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        await ctx.ViewModel.RequestRepairCommand.ExecuteAsync(null);
        Assert.True(ctx.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task RepairAsync_WhenStateNoLongerAllowsRepair_ReportsInsteadOfSilence()
    {
        var ctx = CreateContext();
        var raised = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.Corrupted));
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        await ctx.ViewModel.RepairAsync();

        Assert.Equal(0, ctx.Backend.RepairCallCount);
        Assert.Equal(GameOperationPanelMode.Install, ctx.ViewModel.PanelMode);
        AssertUnavailableWarningSnackbar(ctx, raised);
    }

    [Fact]
    public async Task RepairAsync_WhenRepairCompletes_RefreshesState()
    {
        var ctx = CreateContext();
        var refreshCount = 0;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.RepairResult = new GameDownloadResult.Completed(GameOperation.Repair, 1);
        ctx.ViewModel.RefreshRequested += _ => { refreshCount++; return Task.CompletedTask; };

        await ctx.ViewModel.RepairAsync();

        Assert.Equal(1, ctx.Backend.RepairCallCount);
        Assert.Equal(1, refreshCount);
    }

    [Fact]
    public void PauseResumeCommand_TogglesBackendAndPresentation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.Downloading, CanPause = true });

        ctx.ViewModel.PauseResumeCommand.Execute(null);
        Assert.True(ctx.Backend.IsPaused);
        Assert.True(ctx.ViewModel.IsPaused);
        Assert.Equal("Play", ctx.ViewModel.PauseResumeIcon);

        ctx.ViewModel.PauseResumeCommand.Execute(null);
        Assert.False(ctx.Backend.IsPaused);
        Assert.False(ctx.ViewModel.IsPaused);
        Assert.Equal("Pause", ctx.ViewModel.PauseResumeIcon);
    }

    [Fact]
    public void RequestStopCommand_WhenDownloadIsRunning_ShowsConfirmation()
    {
        var ctx = CreateContext();
        ctx.Backend.IsDownloadRunning = true;
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download });

        ctx.ViewModel.RequestStopCommand.Execute(null);

        Assert.True(ctx.Dialogs.StopConfirm.IsVisible);
        Assert.Equal(0, ctx.Backend.StopCallCount);
    }

    [Fact]
    public void InstallationRunningChanged_NotifiesObserversUntilViewModelIsDisposed()
    {
        var ctx = CreateContext();
        var count = 0;
        ctx.ViewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(GameOperationsViewModel.IsDownloadRunning)) count++; };

        ctx.Backend.IsDownloadRunning = true;
        Assert.Equal(1, count);
        Assert.True(ctx.ViewModel.IsDownloadRunning);

        ctx.ViewModel.Dispose();
        ctx.Backend.IsDownloadRunning = false;
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task RequestUninstallCommand_WhenOpened_DefaultsToGameDirectoryAndShowsItsSizeAndTheOptionalPrefixSize()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.Backend.MeasureFootprintResult = new UninstallFootprint(1234567, 890);
        ctx.ViewModel.Uninstall.IsCompatibilitySelected = true;

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        Assert.False(ctx.ViewModel.Uninstall.IsCompatibilitySelected);
        Assert.Equal(1, ctx.Backend.MeasureFootprintCallCount);
        Assert.Equal("1.18MB", ctx.ViewModel.Uninstall.TotalSizeText);
        Assert.Contains(FileSizeFormatter.Format(890), ctx.ViewModel.Uninstall.CompatibilitySizeText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.RemoteUnavailable)]
    [InlineData(LauncherRuntimeState.BelowLowestVersion)]
    [InlineData(LauncherRuntimeState.UpdateAvailable)]
    [InlineData(LauncherRuntimeState.Corrupted)]
    public async Task RequestUninstallCommand_WhenStateAllowsUninstall_ConfirmsAndUninstallsDirectory(LauncherRuntimeState runtimeState)
    {
        var ctx = CreateContext();
        var snapshot = ReadySnapshot("C:\\Game");
        snapshot.RuntimeState = runtimeState;
        ctx.ViewModel.ApplySnapshot(snapshot);
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.False(ctx.ViewModel.Uninstall.IsCompatibilitySelected);
        Assert.True(ctx.ViewModel.Uninstall.ConfirmCommand.CanExecute(null));
        await ctx.ViewModel.Uninstall.ConfirmCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.Uninstall.IsResult);
        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Equal(1, ctx.Backend.UninstallCallCount);
        Assert.Equal(UninstallScope.GameDirectory, ctx.Backend.LastUninstallScope);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenCurrentPathChanges_UsesTheDirectoryShownInTheConfirmation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\ConfirmedGame"));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\DifferentGame"));

        await ctx.ViewModel.Uninstall.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("C:\\ConfirmedGame", ctx.Backend.LastUninstallGamePath);
    }

    [Fact]
    public async Task UninstallFolder_WhenReturning_UsesConfirmedSnapshotAndRefreshesOnceWithoutResettingScope()
    {
        var ctx = CreateContext();
        var snapshot = ReadySnapshot(@"C:\ConfirmedGame");
        ctx.ViewModel.ApplySnapshot(snapshot);
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        var initial = new TaskCompletionSource<UninstallFootprint>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Backend.MeasureFootprintCompletion = initial;
        var open = ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        var dialog = ctx.ViewModel.Uninstall;
        dialog.IsCompatibilitySelected = true;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(@"C:\OtherGame"));
        dialog.OpenFolderCommand.Execute(null);
        Assert.Same(snapshot, ctx.ShortcutService.LastSnapshot);
        Assert.True(dialog.IsVisible);
        Assert.Equal(1, ctx.Backend.MeasureFootprintCallCount);

        ctx.Backend.MeasureFootprintCompletion = null;
        ctx.Backend.MeasureFootprintResult = new UninstallFootprint(2048, 1024, null, "custom-prefix");
        await dialog.RefreshAfterFolderAsync();
        await dialog.RefreshAfterFolderAsync();
        initial.SetResult(new UninstallFootprint(100, 200));
        await open;
        Assert.Equal(2, ctx.Backend.MeasureFootprintCallCount);
        Assert.True(dialog.IsCompatibilitySelected);
        Assert.Equal(FileSizeFormatter.Format(3072), dialog.TotalSizeText);
        Assert.Equal("custom-prefix", dialog.KeptPrefixPath);
        Assert.True(dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task UninstallFolder_WhenOpeningFailsOrDialogCloses_DoesNotRefreshOnActivation()
    {
        var ctx = CreateContext();
        var dialog = ctx.ViewModel.Uninstall;
        dialog.Open(ReadySnapshot(@"C:\Game"));
        ctx.ShortcutService.OpenDirectory = _ => false;
        dialog.OpenFolderCommand.Execute(null);
        await dialog.RefreshAfterFolderAsync();
        ctx.ShortcutService.OpenDirectory = _ => true;
        dialog.OpenFolderCommand.Execute(null);
        dialog.CloseCommand.Execute(null);
        dialog.Open(ReadySnapshot(@"C:\Other"));
        await dialog.RefreshAfterFolderAsync();
        Assert.Equal(0, ctx.Backend.MeasureFootprintCallCount);
    }

    [Fact]
    public async Task UninstallFolder_WhenMeasurementFails_ReportsUnknownSizeAndStillAllowsConfirmation()
    {
        var ctx = CreateContext();
        var dialog = ctx.ViewModel.Uninstall;
        dialog.Open(ReadySnapshot(@"C:\Game"));
        dialog.OpenFolderCommand.Execute(null);
        ctx.Backend.MeasureFootprintCompletion = new TaskCompletionSource<UninstallFootprint>();
        ctx.Backend.MeasureFootprintCompletion.SetException(new IOException());
        await dialog.RefreshAfterFolderAsync();
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.Unknown), dialog.TotalSizeText);
        Assert.True(dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task RequestUninstallCommand_WhenMeasurementIsStillRunning_ShowsTheDialogRightAway()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.Backend.MeasureFootprintCompletion = new TaskCompletionSource<UninstallFootprint>();

        var pending = ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallCalculating), ctx.ViewModel.Uninstall.CompatibilitySizeText);

        ctx.Backend.MeasureFootprintCompletion.SetResult(new UninstallFootprint(1234567, 890));
        await pending;

        Assert.Equal("1.18MB", ctx.ViewModel.Uninstall.TotalSizeText);
        Assert.Contains(FileSizeFormatter.Format(890), ctx.ViewModel.Uninstall.CompatibilitySizeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhilePending_BlocksCloseAndDuplicateExecutionThenKeepsResult()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.Backend.UninstallCompletion = new TaskCompletionSource<GameUninstallResult>();
        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        var pending = ctx.ViewModel.ConfirmUninstallAsync();
        Assert.True(ctx.ViewModel.IsUninstallExecuting);
        Assert.True(ctx.Shell.IsBusy);
        Assert.False(ctx.ViewModel.IsProgressPanelVisible);

        ctx.ViewModel.Uninstall.CloseCommand.Execute(null);
        await ctx.ViewModel.ConfirmUninstallAsync();
        Assert.Equal(1, ctx.Backend.UninstallCallCount);
        Assert.True(ctx.ViewModel.Uninstall.IsVisible);

        ctx.Backend.UninstallCompletion.SetResult(new GameUninstallResult.Completed(new(12, 2048, []), null));
        await pending;
        Assert.False(ctx.Shell.IsBusy);
        Assert.False(ctx.ViewModel.IsUninstallExecuting);
        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.True(ctx.ViewModel.Uninstall.IsCleanCompletion);
    }

    [Theory]
    [InlineData(false, UninstallScope.GameDirectory)]
    [InlineData(true, UninstallScope.GameDirectoryAndManagedCompatibility)]
    public async Task ConfirmUninstallAsync_WhenOptionIsToggled_ForwardsTheMatchingScope(bool thoroughSelected, UninstallScope expected)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.ViewModel.Uninstall.Open(((IGameOperationJourneyHost)ctx.ViewModel).CurrentSnapshot!);
        ctx.ViewModel.Uninstall.IsCompatibilitySelected = thoroughSelected;

        await ctx.ViewModel.ConfirmUninstallAsync();
        Assert.Equal(expected, ctx.Backend.LastUninstallScope);
    }

    [Fact]
    public async Task RequestUninstallCommand_WhenValidationSucceeds_ShowsTheWholeDirectorySize()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.Backend.MeasureFootprintResult = new UninstallFootprint(1_140_416_350, 0);

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Contains("C:\\Game", ctx.ViewModel.Uninstall.GamePath, StringComparison.Ordinal);
        Assert.Equal("1.06GB", ctx.ViewModel.Uninstall.TotalSizeText);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WithLeftoversAndKeptPrefix_PreservesAllDetailsInTheDialog()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(@"C:\Game"));
        var leftovers = Enumerable.Range(0, 7).Select(i => $@"C:\Game\locked-{i}.bin").ToArray();
        const string prefix = @"D:\custom-prefix";
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.Backend.UninstallResult = new GameUninstallResult.Completed(new(12, 2048, leftovers), prefix);
        var notifications = SubscribeSnackbars(ctx);

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        await ctx.ViewModel.ConfirmUninstallAsync();

        var dialog = ctx.ViewModel.Uninstall;
        Assert.True(dialog.IsVisible);
        Assert.True(dialog.IsResult);
        Assert.False(dialog.IsFailed);
        Assert.True(dialog.HasLogAction);
        Assert.Equal(leftovers, dialog.Leftovers);
        Assert.Equal(prefix, dialog.KeptPrefixPath);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallRemovedFilesValue, 12), dialog.RemovedFilesText);
        Assert.Equal(FileSizeFormatter.Format(2048), dialog.RemovedSizeText);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenUninstallCompletes_RefreshesState()
    {
        var ctx = CreateContext();
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        var refreshCount = 0;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.UninstallResult = new GameUninstallResult.Completed(new(0, 0, []), null);
        ctx.ViewModel.RefreshRequested += _ => { refreshCount++; return Task.CompletedTask; };

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        await ctx.ViewModel.ConfirmUninstallAsync();

        Assert.Equal(1, ctx.Backend.UninstallCallCount);
        Assert.Equal(1, refreshCount);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public async Task ResumePersistedDownloadAsync_WhenResultExists_RefreshesAndResetsPauseCapability()
    {
        var ctx = CreateContext();
        var refreshCount = 0;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.ResumeResult = new GameDownloadResult.Stopped(GameOperation.InstallOrUpdate);
        ctx.ViewModel.RefreshRequested += _ => { refreshCount++; return Task.CompletedTask; };

        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);

        Assert.Equal(1, ctx.Backend.ResumeCallCount);
        Assert.Equal(1, refreshCount);
        Assert.False(ctx.ViewModel.CanPauseOperation);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public void ApplyProgress_MapsRepairConfirmationAndDownloadDetails()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Repair,
            Stage = GameOperationStage.RepairConfirmation,
            Progress = -1,
            AffectedFileCount = 2,
            DownloadedSize = 1024
        });
        Assert.Equal(0, ctx.ViewModel.ProgressValue);
        Assert.Empty(ctx.ViewModel.ProgressSpeed);
        Assert.Contains("2", ctx.ViewModel.ProgressDetail, StringComparison.Ordinal);

        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 50,
            DownloadedSize = 1024,
            TotalSize = 2048,
            BytesPerSecond = 1024 * 1024,
            CanPause = true
        });
        Assert.Equal(50, ctx.ViewModel.ProgressValue);
        Assert.Equal("1MB/s", ctx.ViewModel.ProgressSpeed);
        Assert.NotEmpty(ctx.ViewModel.ProgressSize);
        Assert.True(ctx.ViewModel.CanPauseOperation);
    }

    [Fact]
    public void ApplyProgress_WhenSameStageProgressArrivesOutOfOrder_ClampsToMonotonicValue()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.FileCheck, Progress = 50 });
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.FileCheck, Progress = 30 });
        Assert.Equal(50, ctx.ViewModel.ProgressValue);
    }

    [Fact]
    public void ApplyProgress_WhenStageChanges_AllowsProgressToRestartFromLowerValue()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.FileCheck, Progress = 100 });
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.VerificationRetry, Progress = 0, FailedFileCount = 3, RetryAttempt = 1, RetryLimit = 3 });
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.FileCheck, Progress = 0 });
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.FileCheck, Progress = 40 });
        Assert.Equal(40, ctx.ViewModel.ProgressValue);
    }

    [Theory]
    [InlineData(GameOperationKind.Download, GameOperationStage.Downloading, "Download")]
    [InlineData(GameOperationKind.Repair, GameOperationStage.RepairCheck, "Tools")]
    [InlineData(GameOperationKind.Idle, GameOperationStage.Idle, "Sync")]
    public void ApplyProgress_ForOperationKind_UsesSemanticProgressIcon(GameOperationKind kind, GameOperationStage stage, string expectedIcon)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = kind, Stage = stage });
        Assert.Equal(expectedIcon, ctx.ViewModel.ProgressIconKind);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenPreparingAfterPreviousOperation_UsesIdleProgressIcon()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Repair, Stage = GameOperationStage.RepairCheck });
        ((IGameOperationJourneyHost)ctx.ViewModel).Present(new GameOperationPresentation.Completed(new GameOperationResult { Success = true }));
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        ctx.Backend.InstallCompletion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var task = ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.IsProgressPanelVisible);
        Assert.Equal("Sync", ctx.ViewModel.ProgressIconKind);

        ctx.Backend.InstallCompletion.SetResult(new GameDownloadResult.Stopped(GameOperation.InstallOrUpdate));
        await task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenStartingAfterPreviousOperation_KeepsProgressInUninstallDialog()
    {
        var ctx = CreateContext();
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = GameOperationStage.Downloading });
        ((IGameOperationJourneyHost)ctx.ViewModel).Present(new GameOperationPresentation.Completed(new GameOperationResult { Success = true }));
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.UninstallCompletion = new TaskCompletionSource<GameUninstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        var uninstallTask = ctx.ViewModel.ConfirmUninstallAsync();

        Assert.True(ctx.ViewModel.Uninstall.IsExecuting);
        Assert.False(ctx.ViewModel.IsProgressPanelVisible);

        ctx.Backend.UninstallCompletion.SetResult(new GameUninstallResult.StorageFailed());
        await uninstallTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(GameOperationStage.DiskCheck, 10L, 20L, 0, 0, 0, "10B", "20B")]
    [InlineData(GameOperationStage.VerificationRetry, 0, null, 2, 1, 3, "2", "1/3")]
    [InlineData(GameOperationStage.VerificationFailed, 0, null, 2, 0, 0, "2", null)]
    public void ApplyProgress_MapsPreflightAndVerificationStagesAndClearsDownloadMetrics(
        GameOperationStage stage, long requiredBytes, long? availableBytes, int failedFileCount,
        int retryAttempt, int retryLimit, string expectedText, string? secondExpectedText)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = stage,
            RequiredDiskBytes = requiredBytes,
            AvailableDiskBytes = availableBytes,
            FailedFileCount = failedFileCount,
            RetryAttempt = retryAttempt,
            RetryLimit = retryLimit,
            BytesPerSecond = 1,
            DownloadedSize = 10,
            TotalSize = 20,
        });

        Assert.Contains(expectedText, ctx.ViewModel.ProgressDetail, StringComparison.Ordinal);
        if (secondExpectedText is not null) Assert.Contains(secondExpectedText, ctx.ViewModel.ProgressDetail, StringComparison.Ordinal);
        Assert.Empty(ctx.ViewModel.ProgressSpeed);
        Assert.Empty(ctx.ViewModel.ProgressSize);
    }

    [Theory]
    [MemberData(nameof(AllOperationStages))]
    public void ApplyProgress_ForEveryStage_ProducesLocalizedPresentation(GameOperationStage stage)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress { OperationKind = GameOperationKind.Download, Stage = stage });
        Assert.NotEmpty(ctx.ViewModel.ProgressTitle);
        Assert.NotEmpty(ctx.ViewModel.ProgressDetail);
    }

    public static TheoryData<GameOperationStage> AllOperationStages => new(Enum.GetValues<GameOperationStage>());

    [Fact]
    public async Task StartGameCommand_WhenBusyOrStateMissing_DoesNotStartGame()
    {
        var ctx = CreateContext();
        ctx.Shell.IsBusy = true;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);
        Assert.Equal(0, ctx.Backend.LaunchCallCount);

        var missing = CreateContext();
        await missing.ViewModel.StartGameCommand.ExecuteAsync(null);
        Assert.Equal(0, missing.Backend.LaunchCallCount);
    }

    [Fact]
    public async Task StartGameCommand_WhenLaunchIsBlocked_ShowsWarning()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.LaunchResult = new GameLaunchResult.TargetUnavailable(GameLaunchTargetStatus.ExecutableNameEmpty, "");

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);
        Assert.Empty(notifications);
        Assert.NotNull(ctx.ViewModel.OperationError);
    }

    [Fact]
    public async Task StartGameCommand_WhenLaunchIsBlocked_WritesDiagnosticDetailsAsWarning()
    {
        using var logDirectory = TestDirectory.Create();
        using var logger = new UnifiedLogger(logDirectory);
        var ctx = CreateContext(new LocalDiagnostics(logger));
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        var launch = StubGameOperationExecutor.SuccessfulLaunch();
        ctx.Backend.LaunchResult = launch with
        {
            Outcome = launch.Outcome with
            {
                Success = false,
                RunnerId = null,
                Failure = GameRuntimeLaunchFailure.NoRunnerSelected,
                Candidates = [new("umu", new GameRunnerAvailability(GameRunnerAvailabilityStatus.NotFound,
                    Message: "umu-run was not found on PATH."))]
            }
        };

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);
        logger.Dispose();

        var log = File.ReadAllText(logger.LogFilePath);
        Assert.Contains("[WRN] [GameLaunch]", log, StringComparison.Ordinal);
        Assert.Contains("NotFound", log, StringComparison.Ordinal);
        Assert.Empty(notifications);
        var notification = Assert.IsType<UI.Features.Diagnostics.ErrorDetails>(ctx.ViewModel.OperationError);
        var message = ctx.Localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable,
            ctx.Localizer.T(LocalizationKeys.GameRuntimeRunnerUmu), ctx.Localizer.T(LocalizationKeys.GameRuntimeStatusNotFound));
        Assert.Equal(message, notification.Reason);
        Assert.Equal(message, ctx.Shell.LaunchCheckValueText);
        Assert.DoesNotContain("umu-run was not found on PATH.", notification.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallOrUpdateCommand_WhenStateIsReady_ReturnsUnavailable()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Equal(0, ctx.Backend.InstallCallCount);
        AssertUnavailableWarningSnackbar(ctx, notifications);
    }

    [Fact]
    public async Task RequestRepairAndRepair_WhenStateIsInvalid_DoNotCallBackend()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        await ctx.ViewModel.RequestRepairCommand.ExecuteAsync(null);
        await ctx.ViewModel.RepairAsync();

        Assert.False(ctx.Dialogs.RepairConfirm.IsVisible);
        Assert.Equal(0, ctx.Backend.RepairCallCount);
    }

    [Fact]
    public async Task RequestRepairCommand_WhenNotInstalled_ShowsWarningSnackbar()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        await ctx.ViewModel.RequestRepairCommand.ExecuteAsync(null);

        AssertUnavailableWarningSnackbar(ctx, notifications);
        Assert.False(ctx.Dialogs.RepairConfirm.IsVisible);
    }

    [Fact]
    public async Task RequestUninstallCommand_WhenNotInstalled_ShowsWarningSnackbar()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        AssertUnavailableWarningSnackbar(ctx, notifications);
        Assert.False(ctx.ViewModel.Uninstall.IsVisible);
    }

    [Fact]
    public void RequestStopCommand_WhenNoTaskIsRunning_DoesNothing()
    {
        var ctx = CreateContext();
        ctx.ViewModel.RequestStopCommand.Execute(null);
        Assert.Equal(0, ctx.Backend.StopCallCount);
        Assert.False(ctx.Dialogs.StopConfirm.IsVisible);
    }

    [Theory]
    [InlineData(GameOperationStopIntent.UserStop, DownloadStopReason.UserRequested)]
    [InlineData(GameOperationStopIntent.ProcessExit, DownloadStopReason.ApplicationExit)]
    public void StopOperation_MapsIntentToCheckpointReason(GameOperationStopIntent intent, DownloadStopReason expected)
    {
        var ctx = CreateContext();
        ctx.ViewModel.StopOperation(intent);
        Assert.Equal(1, ctx.Backend.StopCallCount);
        Assert.Equal(expected, ctx.Backend.LastStopReason);
    }

    [Fact]
    public void PauseResumeCommand_WhenProgressCannotPause_DoesNothing()
    {
        var ctx = CreateContext();
        ctx.ViewModel.PauseResumeCommand.Execute(null);
        Assert.False(ctx.Backend.IsPaused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestUninstallCommand_WhenValidationFails_ReportsWarningAndSkipsConfirmation(bool expectGeneric)
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(ReadySnapshot("C:\\Game"));
        ctx.Backend.ValidateUninstallResult = expectGeneric
            ? new GameUninstallResult.Rejected()
            : new GameUninstallResult.PathProtected(@"C:\Game");

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);

        Assert.False(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Empty(notifications);
        var reason = ctx.ViewModel.OperationError?.Reason;
        Assert.Equal(expectGeneric ? ctx.Localizer.T(LocalizationKeys.OperationUnavailableForCurrentState)
            : ctx.Localizer.F(LocalizationKeys.GamePathProtected, @"C:\Game"), reason);
        Assert.Equal(0, ctx.Backend.MeasureFootprintCallCount);
    }

    [Fact]
    public async Task ResumePersistedDownloadAsync_WhenNoResult_DoesNotRefresh()
    {
        var ctx = CreateContext();
        var refreshCount = 0;
        ctx.ViewModel.ApplySnapshot(ReadySnapshot());
        ctx.Backend.ResumeResult = null;
        ctx.ViewModel.RefreshRequested += _ => { refreshCount++; return Task.CompletedTask; };

        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);

        Assert.Equal(0, refreshCount);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public async Task BackendExceptions_RetainActionableFailureResult()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ApplySnapshot(Snapshot(LauncherRuntimeState.NotInstalled));
        ctx.Backend.InstallException = new InvalidOperationException("install failed");

        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);

        Assert.Empty(notifications);
        Assert.True(ctx.ViewModel.IsTaskFailed);
        Assert.True(ctx.ViewModel.CanRetryTask);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameTaskSystemFailure), ctx.ViewModel.TaskMessage);
        Assert.DoesNotContain("install failed", ctx.ViewModel.TaskMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(ctx.Shell.IsBusy);
    }

    [Fact]
    public void SessionStateChanged_WhenRunning_ShowsTheRunningLineWithoutSnackbars()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.ViewModel.ShowRequested += () => throw new InvalidOperationException("running must not restore the window");

        ctx.SessionMonitor.Transition(GameSessionState.Running);

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameSessionRunning), ctx.ViewModel.GameSessionStateText);
        Assert.True(ctx.ViewModel.IsGameSessionVisible);
        Assert.Empty(notifications);
    }

    [Fact]
    public void SessionStateChanged_WhenStartFailed_RestoresWindowReportsErrorAndShowsTheLine()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        var showRequested = false;
        ctx.ViewModel.ShowRequested += () => showRequested = true;
        ctx.SessionMonitor.Transition(GameSessionState.StartFailed, new GameLaunchExitInfo(53, TimeSpan.FromSeconds(2), DateTimeOffset.Now, "wine"));

        Assert.True(showRequested);
        var expected = ctx.Localizer.F(LocalizationKeys.GameSessionStartFailed, 53);
        Assert.Empty(notifications);
        Assert.Equal(expected, ctx.ViewModel.OperationError?.Reason);
        Assert.Equal(expected, ctx.ViewModel.GameSessionStateText);
        Assert.True(ctx.ViewModel.IsGameSessionVisible);
    }

    [Theory]
    [InlineData(AfterLaunchBehaviors.KeepOpen, false)]
    [InlineData(AfterLaunchBehaviors.Minimize, true)]
    public void SessionStateChanged_WhenExited_HonorsAfterLaunchBehaviorWithoutSnackbars(string behavior, bool expectRestore)
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(afterLaunchBehavior: behavior));
        var notifications = SubscribeSnackbars(ctx);
        var showRequested = false;
        ctx.ViewModel.ShowRequested += () => showRequested = true;
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        notifications.Clear();

        ctx.SessionMonitor.Transition(GameSessionState.Exited, new GameLaunchExitInfo(0, TimeSpan.FromHours(2), DateTimeOffset.Now, "umu"));

        Assert.Equal(expectRestore, showRequested);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.GameSessionExited, 0), ctx.ViewModel.GameSessionStateText);
        Assert.True(ctx.ViewModel.IsGameSessionVisible);
        Assert.Empty(notifications);
    }

    [Fact]
    public void SessionStateChanged_WhenExitedWithoutExitInfo_ShowsTheLineWithoutACode()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        notifications.Clear();

        ctx.SessionMonitor.Transition(GameSessionState.Exited);

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameSessionExitedNoCode), ctx.ViewModel.GameSessionStateText);
        Assert.True(ctx.ViewModel.IsGameSessionVisible);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task Commands_WhenSnapshotIsNull_NoOpWithoutInvokingBackend()
    {
        var ctx = CreateContext();
        var notifications = SubscribeSnackbars(ctx);

        await ctx.ViewModel.StartGameCommand.ExecuteAsync(null);
        await ctx.ViewModel.CheckForGameUpdateCommand.ExecuteAsync(null);
        await ctx.ViewModel.CreateGameShortcutCommand.ExecuteAsync(null);
        ctx.ViewModel.OpenGameFolderCommand.Execute(null);
        await ctx.ViewModel.InstallOrUpdateCommand.ExecuteAsync(null);
        await ctx.ViewModel.RequestRepairCommand.ExecuteAsync(null);
        await ctx.ViewModel.RepairAsync();
        await ctx.ViewModel.RequestTerminateGameCommand.ExecuteAsync(null);
        await ctx.ViewModel.TerminateGameAsync();
        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        await ctx.ViewModel.ResumePersistedDownloadAsync(CancellationToken.None);

        Assert.Equal(0, ctx.Backend.LaunchCallCount);
        Assert.Equal(0, ctx.Backend.InstallCallCount);
        Assert.Equal(0, ctx.Backend.RepairCallCount);
        Assert.Equal(0, ctx.Backend.UninstallCallCount);
        Assert.Equal(0, ctx.Backend.ResumeCallCount);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task PauseResumeCommand_WhenTaskIsStopping_DoesNothing()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 42,
            CanPause = true,
            IsRunning = true
        });
        await ctx.ViewModel.PerformStop();

        ctx.ViewModel.PauseResumeCommand.Execute(null);

        Assert.False(ctx.Backend.IsPaused);
        Assert.False(ctx.ViewModel.IsPaused);
        Assert.False(ctx.ViewModel.CanPauseOperation);
    }

    [Fact]
    public async Task RequestStopCommand_WhenAlreadyStopping_DoesNotReopenStopConfirmation()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 42,
            CanPause = true,
            IsRunning = true
        });
        await ctx.ViewModel.PerformStop();

        ctx.ViewModel.RequestStopCommand.Execute(null);

        Assert.False(ctx.Dialogs.StopConfirm.IsVisible);
    }

    [Fact]
    public void ApplyProgress_WhenPercentageOutOfRange_ClampsToZeroAndHundred()
    {
        var ctx = CreateContext();

        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = -15,
            IsRunning = true
        });

        Assert.Equal(0, ctx.ViewModel.ProgressValue);
        Assert.True(ctx.ViewModel.IsProgressIndeterminate);

        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 150,
            IsRunning = true
        });

        Assert.Equal(100, ctx.ViewModel.ProgressValue);
        Assert.False(ctx.ViewModel.IsProgressIndeterminate);
    }

    [Fact]
    public async Task ApplyProgress_WhenTaskIsStopping_IgnoresLateProgressUpdates()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 35,
            CanPause = true,
            IsRunning = true
        });
        await ctx.ViewModel.PerformStop();

        ctx.ViewModel.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 80,
            CanPause = true,
            IsRunning = true
        });

        Assert.Equal(35, ctx.ViewModel.ProgressValue);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TaskStopping), ctx.ViewModel.ProgressDetail);
        Assert.False(ctx.ViewModel.CanPauseOperation);
    }

    [Fact]
    public async Task RequestUninstallCommand_WhenShellBusyOrDialogAlreadyVisible_SkipsDuplicateRequest()
    {
        var ctx = CreateContext();
        var gamePath = tempDir.Sub("game-busy");
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(gamePath: gamePath));
        ctx.Backend.ValidateUninstallResult = new GameUninstallResult.Validated();

        ctx.Shell.IsBusy = true;
        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        Assert.False(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Equal(0, ctx.Backend.ValidateUninstallCallCount);

        ctx.Shell.IsBusy = false;
        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        Assert.True(ctx.ViewModel.Uninstall.IsVisible);
        Assert.Equal(1, ctx.Backend.ValidateUninstallCallCount);

        await ctx.ViewModel.RequestUninstallCommand.ExecuteAsync(null);
        Assert.Equal(1, ctx.Backend.ValidateUninstallCallCount);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenDialogNotInConfirmationState_DoesNotInvokeExecutor()
    {
        var ctx = CreateContext();
        ctx.ViewModel.ApplySnapshot(ReadySnapshot(gamePath: tempDir.Sub("game-confirm-guard")));

        await ctx.ViewModel.ConfirmUninstallAsync();
        Assert.Equal(0, ctx.Backend.UninstallCallCount);

        ctx.ViewModel.Uninstall.Open(ReadySnapshot(gamePath: tempDir.Sub("game-confirm-guard")));
        ctx.ViewModel.Uninstall.BeginExecution();
        ctx.ViewModel.Uninstall.Complete(new GameOperationResult { Success = true });

        await ctx.ViewModel.ConfirmUninstallAsync();
        Assert.Equal(0, ctx.Backend.UninstallCallCount);
    }

    private static GameOperationProgress UninstallProgress(
        GameOperationStage stage, int progress = 0, int processed = 0, int total = 0) => new()
    {
        OperationKind = GameOperationKind.Uninstall,
        Stage = stage,
        Progress = progress,
        ProcessedEntryCount = processed,
        TotalEntryCount = total,
        IsRunning = true
    };

    private static void AssertUnavailableWarningSnackbar(TestContext ctx, List<SnackbarMessage> notifications)
    {
        var n = Assert.Single(notifications);
        Assert.Equal(MessageSeverity.Warning, n.Severity);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.OperationUnavailableForCurrentState), n.Message);
    }

    private static List<SnackbarMessage> SubscribeSnackbars(TestContext context)
    {
        var notifications = new List<SnackbarMessage>();
        context.SnackbarService.MessageEnqueued += notifications.Add;
        return notifications;
    }

    private string NextDataRoot() => tempDir.Sub(Guid.NewGuid().ToString("N"));

    private TestContext CreateContext(
        LocalDiagnostics? diagnostics = null,
        ILauncherSettingsService? settingsService = null,
        IWindowMetricsService? windowMetrics = null,
        GameMigrationService? migration = null)
    {
        diagnostics ??= new LocalDiagnostics();
        var localizer = new LocalizationService();
        var snackbarService = new SnackbarService();
        var shell = new ShellViewModel(LauncherProfiles.Cafe, localizer, snackbarService,
            new PresentationEnvironment { GetLocalNow = static () => LauncherTestGraph.DefaultLocalNow },
            new DiskSpaceService())
        { IsBusy = false };
        var dialogs = new DialogsViewModel(LauncherProfiles.Cafe, localizer,
            new NoticeStateService(TestDataRoot.ForDirectory(NextDataRoot())),
            new SetupWizardViewModel(localizer, new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan), diagnostics, new StubFilePickerService()),
            diagnostics);
        var backend = new StubGameOperationExecutor();
        var sessionMonitor = new FakeGameSessionMonitor();
        var shortcutService = new TestGameShortcutService();
        var viewModel = new GameOperationsViewModel(
            new GameOperationBackends(backend, shortcutService, sessionMonitor, settingsService, Migration: migration),
            new GameOperationPresentationServices(
                localizer, snackbarService, diagnostics, shell, dialogs,
                new ErrorDiagnostics(diagnostics),
                windowMetrics, _ => Task.CompletedTask));
        return new TestContext(viewModel, backend, sessionMonitor, shortcutService, shell, dialogs, snackbarService, localizer);
    }

    private static LauncherStatusSnapshot Snapshot(LauncherRuntimeState state) => new() { RuntimeState = state };

    private static LauncherStatusSnapshot ReadySnapshot(string gamePath = "", string afterLaunchBehavior = AfterLaunchBehaviors.Minimize) => new()
    {
        RuntimeState = LauncherRuntimeState.Ready,
        LocalGame = new LocalInstallationState { GamePath = gamePath },
        Settings = new LauncherSettings { AfterLaunchBehavior = afterLaunchBehavior }
    };

    private sealed record TestContext(
        GameOperationsViewModel ViewModel,
        StubGameOperationExecutor Backend,
        FakeGameSessionMonitor SessionMonitor,
        TestGameShortcutService ShortcutService,
        ShellViewModel Shell,
        DialogsViewModel Dialogs,
        SnackbarService SnackbarService,
        LocalizationService Localizer);

    private sealed class StubLauncherSettingsService(LauncherSettings settings) : ILauncherSettingsService
    {
        public Task<LauncherSettings> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(settings);

        public Task<(LauncherSettings Settings, bool CanEdit)> ReadForEditingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult((settings, true));
    }
}
