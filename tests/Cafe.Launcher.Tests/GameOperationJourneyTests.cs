using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameOperationJourneyTests
{
    private static GameLaunchResult SuccessfulLaunch(string runnerId = "", IReadOnlyList<string>? knownExeNames = null) => new()
    {
        Success = true,
        Message = "launched",
        RunnerId = runnerId,
        KnownExeNames = knownExeNames ?? [],
        Validation = new ManifestValidationResult { Message = "validation ok" }
    };

    [Fact]
    public async Task StartGameAsync_WhenHostBusy_SkipsLaunch()
    {
        var ctx = CreateContext();
        ctx.Host.IsBusyForce = true;
        await ctx.Journey.StartGameAsync(CreateSnapshot());
        Assert.Equal(0, ctx.Executor.LaunchCallCount);
        Assert.Equal(0, ctx.Host.SetBusyCallCount);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchSucceeds_ReportsCheckResultMinimizesAndClearsBusy()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = SuccessfulLaunch();
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Equal(1, ctx.Executor.LaunchCallCount);
        Assert.Equal("validation ok", ctx.Host.LastLaunchCheckResult);
        Assert.True(ctx.Host.MinimizeRequested);
        Assert.False(ctx.Host.IsBusy);
        Assert.Equal(2, ctx.Host.SetBusyCallCount);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Success);
    }

    [Theory]
    [InlineData(AfterLaunchBehaviors.KeepOpen, false, false, LocalizationKeys.GameLaunched)]
    [InlineData(AfterLaunchBehaviors.Exit, false, true, LocalizationKeys.GameLaunchedExiting)]
    [InlineData("somethingElse", true, false, null)]
    public async Task StartGameAsync_HonorsAfterLaunchBehaviorAndToast(
        string behavior, bool expectMinimize, bool expectExit, LocalizationKeys? expectedToast)
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = SuccessfulLaunch();
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.StartGameAsync(CreateSnapshot(afterLaunchBehavior: behavior));

        Assert.Equal(expectMinimize, ctx.Host.MinimizeRequested);
        Assert.Equal(expectExit, ctx.Host.ExitRequested);
        if (expectedToast.HasValue)
            Assert.Contains(notifications, t => t.Severity == ToastSeverity.Success && t.Message == ctx.Localizer.T(expectedToast.Value));
    }

    [Fact]
    public async Task StartGameAsync_WhenExecutorThrows_HandlesErrorAndClearsBusy()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchException = new InvalidOperationException("boom");
        await ctx.Journey.StartGameAsync(CreateSnapshot());
        Assert.Single(ctx.ErrorHandling.Handled);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchVerificationFindsDamagedFiles_ShowsRepairConfirmation()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = new GameLaunchResult
        {
            Success = false,
            Message = "manifest damaged",
            Validation = new ManifestValidationResult { Success = false, DamagedFileCount = 2, MissingFileCount = 1, SizeMismatchFileCount = 1, Message = "manifest damaged" }
        };
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.LaunchDamageRepairPrompt), ctx.Host.RepairConfirmationShown);
        Assert.DoesNotContain(notifications, t => t.Severity == ToastSeverity.Warning);
        Assert.False(ctx.Host.MinimizeRequested);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchFailsWithoutDamagedFiles_ShowsWarningToast()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = new GameLaunchResult
        {
            Success = false,
            Message = "update available",
            Validation = new ManifestValidationResult { Success = false, Message = "update available" }
        };
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.RepairConfirmationShown);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Warning && t.Message == "update available");
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchSucceeds_HandsSessionToMonitor()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = SuccessfulLaunch("umu", ["BlueArchive"]);
        var snapshot = CreateSnapshot();
        await ctx.Journey.StartGameAsync(snapshot);

        Assert.Equal(1, ctx.SessionMonitor.BeginSessionCallCount);
        Assert.Equal(("umu", (IReadOnlyList<string>)["BlueArchive"]), ctx.SessionMonitor.LastBeginSession);
        Assert.Equal(snapshot.LocalGame.GamePath, ctx.SessionMonitor.LastBeginSessionInstallDirectory);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchFails_MonitorIsNotToldAboutASession()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = new GameLaunchResult { Success = false, Message = "no runner", Validation = new ManifestValidationResult { Message = "no runner" } };
        await ctx.Journey.StartGameAsync(CreateSnapshot());
        Assert.Equal(0, ctx.SessionMonitor.BeginSessionCallCount);
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenProcessesRunning_ShowsConfirmationNamingProcesses()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = ["BlueArchive", "xldr_BlueArchiveOnline_JP"];
        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Equal(ctx.Localizer.F(LocalizationKeys.TerminateGameConfirmProcessesMessage, "BlueArchive.exe / xldr_BlueArchiveOnline_JP.exe"),
            ctx.Host.TerminateGameConfirmationShown);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenNoProcessesAndSessionIdle_ShowsInfoToastWithoutConfirmation()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = [];
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Info && t.Message == ctx.Localizer.T(LocalizationKeys.TerminateGameNotRunning));
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenScanEmptyButSessionActive_ShowsGenericConfirmation()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = [];
        ctx.SessionMonitor.Transition(GameSessionState.Starting);
        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.TerminateGameConfirmMessage), ctx.Host.TerminateGameConfirmationShown);
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenScanEmptyAndSessionRunning_ReconcilesToExitedWithoutConfirmation()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = [];
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Equal(1, ctx.SessionMonitor.MarkExitedIfRunningCallCount);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Info && t.Message == ctx.Localizer.T(LocalizationKeys.TerminateGameNotRunning));
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenScanTimesOutAndSessionIdle_ShowsScanUnavailableWarning()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = null;
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Warning && t.Message == ctx.Localizer.T(LocalizationKeys.GameProcessScanUnavailable));
    }

    [Fact]
    public async Task TerminateGameAsync_WhenTerminated_EndsSessionAndShowsSuccessToast()
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(GameProcessTerminationStatus.Terminated, ["BlueArchive"], []);
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.Equal(1, ctx.SessionMonitor.BeginTerminationCallCount);
        Assert.Equal(1, ctx.SessionMonitor.EndTerminationCallCount);
        Assert.True(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Success && t.Message == ctx.Localizer.F(LocalizationKeys.TerminateGameSucceeded, "BlueArchive.exe"));
    }

    [Theory]
    [InlineData(GameProcessTerminationStatus.PartiallyTerminated, new[] { "BlueArchive" }, new[] { "xldr_BlueArchiveOnline_JP" }, ToastSeverity.Warning, LocalizationKeys.TerminateGamePartialFailure, "xldr_BlueArchiveOnline_JP.exe")]
    [InlineData(GameProcessTerminationStatus.Failed, new string[0], new[] { "BlueArchive" }, ToastSeverity.Error, LocalizationKeys.TerminateGameFailed, "BlueArchive.exe")]
    public async Task TerminateGameAsync_WhenTerminationIncomplete_KeepsSessionActiveAndReportsFailure(
        GameProcessTerminationStatus status, string[] terminated, string[] failed, ToastSeverity severity, LocalizationKeys key, string expectedArg)
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(status, terminated, failed, "Access denied");
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.False(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Running, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == severity && t.Message == ctx.Localizer.F(key, expectedArg));
    }

    [Theory]
    [InlineData(GameProcessTerminationStatus.NotRunning, ToastSeverity.Info, LocalizationKeys.TerminateGameNotRunning)]
    [InlineData(GameProcessTerminationStatus.Terminated, ToastSeverity.Success, LocalizationKeys.TerminateGameSucceededGeneric)]
    public async Task TerminateGameAsync_WhenNoNamesAreAvailable_UsesGenericFeedbackAndEndsSession(
        GameProcessTerminationStatus status, ToastSeverity severity, LocalizationKeys message)
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(status, [], [], "Process disappeared during scan");
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.True(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == severity && t.Message == ctx.Localizer.T(message));
    }

    [Fact]
    public async Task TerminateGameAsync_WhenTimedOut_KeepsSessionActiveAndShowsWarningToast()
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = null;
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.False(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Running, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Warning && t.Message == ctx.Localizer.T(LocalizationKeys.GameProcessScanUnavailable));
    }

    [Theory]
    [InlineData(unchecked((int)0xC0000135), true)]
    [InlineData(-1, false)]
    public void NotifySessionStartFailed_RestoresWindowAndReportsExitCode(int expectedCode, bool hasExitInfo)
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        var exit = hasExitInfo ? new GameLaunchExitInfo(expectedCode, TimeSpan.FromSeconds(2.4), DateTimeOffset.Now, "wine") : null;

        ctx.Journey.NotifySessionStartFailed(exit);

        Assert.True(ctx.Host.ShowRequested);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Error && t.Message == ctx.Localizer.F(LocalizationKeys.GameSessionStartFailed, expectedCode));
    }

    [Theory]
    [InlineData(AfterLaunchBehaviors.Minimize, true)]
    [InlineData(AfterLaunchBehaviors.KeepOpen, false)]
    [InlineData(AfterLaunchBehaviors.Exit, false)]
    [InlineData(null, false)]
    public void NotifySessionExited_RestoresWindowOnlyWhenMinimized(string? behavior, bool expectShow)
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        ctx.Journey.NotifySessionExited(behavior is null ? null : CreateSnapshot(afterLaunchBehavior: behavior));
        Assert.Equal(expectShow, ctx.Host.ShowRequested);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReady_RequestsRefreshAndShowsUpToDateToast()
    {
        var ctx = CreateContext();
        ctx.Host.CurrentSnapshot = CreateSnapshot(LauncherRuntimeState.Ready);
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.CheckForUpdateAsync(CreateSnapshot(LauncherRuntimeState.Ready));

        Assert.Contains(GameOperationsRefreshMode.SkipPersistedResume, ctx.Host.RefreshRequests);
        Assert.Contains(notifications, t => t.Severity == ToastSeverity.Success);
        Assert.False(ctx.Host.IsBusy);
    }

    [Theory]
    [InlineData(LauncherRuntimeState.NotInstalled, true, true, true)]
    [InlineData(LauncherRuntimeState.NotInstalled, true, false, false)]
    [InlineData(LauncherRuntimeState.NotInstalled, false, false, false)]
    [InlineData(LauncherRuntimeState.UpdateAvailable, true, true, false)]
    public async Task InstallOrUpdateAsync_ExistingContentNotice_AppliesOnlyToFreshInstallIntoNonEmptyFolder(
        LauncherRuntimeState state, bool createFolder, bool writeFile, bool expectNotice)
    {
        using var temp = TestDirectory.Create();
        var gamePath = Path.Combine(temp.Path, createFolder ? "BlueArchive_JP" : "not-created-yet");
        if (createFolder) Directory.CreateDirectory(gamePath);
        if (writeFile) await File.WriteAllTextAsync(Path.Combine(gamePath, "leftover.bin"), "x");
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();

        await ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(state, gamePath: gamePath));

        Assert.Equal(1, ctx.Executor.InstallCallCount);
        var expectedNotice = ctx.Localizer.F(LocalizationKeys.InstallOverExistingContentNotice, gamePath);
        if (expectNotice)
            Assert.Same(notifications[0], Assert.Single(notifications, t => t.Message == expectedNotice));
        else
            Assert.DoesNotContain(notifications, t => t.Message == expectedNotice);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenCorrupted_ShowsRepairConfirmationWithoutInstall()
    {
        var ctx = CreateContext();
        await ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(LauncherRuntimeState.Corrupted));
        Assert.Equal(0, ctx.Executor.InstallCallCount);
        Assert.NotNull(ctx.Host.RepairConfirmationShown);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_WhenReady_RunsNothingAndRestoresSnapshot()
    {
        var ctx = CreateContext();
        var snapshot = CreateSnapshot(LauncherRuntimeState.Ready);
        ctx.Host.CurrentSnapshot = null;
        await ctx.Journey.InstallOrUpdateAsync(snapshot);

        Assert.Equal(0, ctx.Executor.InstallCallCount);
        Assert.Empty(ctx.Host.RefreshRequests);
        Assert.Same(snapshot, ctx.Host.CurrentSnapshot);
    }

    [Fact]
    public async Task InstallOrUpdateAsync_ForEveryRuntimeState_ProceedsOnlyWherePolicyAllowsInstall()
    {
        HashSet<LauncherRuntimeState> installable =
            [LauncherRuntimeState.NotInstalled, LauncherRuntimeState.BelowLowestVersion, LauncherRuntimeState.UpdateAvailable];

        foreach (var state in Enum.GetValues<LauncherRuntimeState>())
        {
            var ctx = CreateContext();
            await ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(state));
            Assert.Equal(installable.Contains(state) ? 1 : 0, ctx.Executor.InstallCallCount);
        }
    }

    [Theory]
    [InlineData((int)GameOperationErrorCode.Network)]
    [InlineData((int)GameOperationErrorCode.InsufficientDiskSpace)]
    [InlineData((int)GameOperationErrorCode.Stopped)]
    public async Task InstallOrUpdateAsync_WhenFinished_EmitsTypedResultWithoutToast(int code)
    {
        var ctx = CreateContext();
        ctx.Executor.InstallResult = new GameOperationResult { Message = "result", ErrorCode = (GameOperationErrorCode)code };
        var notifications = ctx.SubscribeToasts();
        await ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(LauncherRuntimeState.NotInstalled));

        Assert.Same(ctx.Executor.InstallResult, ctx.Host.CompletedResult);
        Assert.Empty(notifications);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task RepairAsync_WhenRepairSucceeds_RequestsRefreshWithoutResumeAndClearsBusy()
    {
        var ctx = CreateContext();
        await ctx.Journey.RepairAsync(CreateSnapshot(LauncherRuntimeState.Corrupted));
        Assert.Equal(1, ctx.Executor.RepairCallCount);
        Assert.Contains(GameOperationsRefreshMode.SkipPersistedResume, ctx.Host.RefreshRequests);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenStateNoLongerAllowsUninstall_ReportsInsteadOfSilence()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(LauncherRuntimeState.NotInstalled), UninstallScope.GameDirectory);

        Assert.False(result.Success);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.OperationUnavailableForCurrentState), result.Message);
        Assert.Equal(0, ctx.Executor.UninstallCallCount);
        Assert.Equal(0, ctx.Host.SetBusyCallCount);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ValidateUninstallAsync_WhenValidationFails_ReportsTheExecutorReason()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        ctx.Executor.ValidateUninstallResult = new GameOperationResult { Success = false, Message = "game path is gone" };

        Assert.Null(await ctx.Journey.ValidateUninstallAsync(CreateSnapshot()));
        Assert.Equal(1, ctx.Executor.ValidateUninstallCallCount);
        var n = Assert.Single(notifications);
        Assert.Equal(ToastSeverity.Warning, n.Severity);
        Assert.Equal("game path is gone", n.Message);
    }

    [Fact]
    public async Task ValidateUninstallAsync_WhenValidationSucceeds_ReturnsTheResultWithoutReporting()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        ctx.Executor.ValidateUninstallResult = new GameOperationResult { Success = true, AffectedFileCount = 5 };

        var validation = await ctx.Journey.ValidateUninstallAsync(CreateSnapshot());
        Assert.NotNull(validation);
        Assert.Equal(5, validation.AffectedFileCount);
        Assert.Empty(notifications);
    }

    [Theory]
    [InlineData(UninstallScope.GameDirectory)]
    [InlineData(UninstallScope.GameDirectoryAndManagedCompatibility)]
    public async Task ConfirmUninstallAsync_ForwardsTheRequestedScopeToTheExecutor(UninstallScope scope)
    {
        var ctx = CreateContext();
        await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), scope);
        Assert.Equal(1, ctx.Executor.UninstallCallCount);
        Assert.Equal(scope, ctx.Executor.LastUninstallScope);
    }

    [Theory]
    [InlineData(true, "uninstalled", nameof(GameOperationErrorCode.None), UninstallScope.GameDirectory)]
    [InlineData(false, "game files are locked", nameof(GameOperationErrorCode.System), UninstallScope.GameDirectoryAndManagedCompatibility)]
    public async Task ConfirmUninstallAsync_ReturnsExecutorResultWithoutToasts(
        bool success, string message, string codeName, UninstallScope scope)
    {
        var code = Enum.Parse<GameOperationErrorCode>(codeName);
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        ctx.Executor.UninstallResult = new GameOperationResult { Success = success, Message = message, ErrorCode = code };

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), scope);
        Assert.Same(ctx.Executor.UninstallResult, result);
        Assert.Equal(success, result.Success);
        Assert.Equal(message, result.Message);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenUninstallThrows_ReportsTheFailureInsteadOfSilence()
    {
        var ctx = CreateContext();
        ctx.Executor.UninstallException = new IOException("目录不是空的。");
        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectoryAndManagedCompatibility);

        Assert.False(result.Success);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallFailureGeneric), result.Message);
        Assert.DoesNotContain("目录不是空的", result.Message, StringComparison.Ordinal);
        Assert.Empty(ctx.ErrorHandling.Handled);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task MeasureUninstallFootprintAsync_ReturnsTheExecutorMeasurement()
    {
        var ctx = CreateContext();
        ctx.Executor.MeasureFootprintResult = new UninstallFootprint(2048, 512);
        var footprint = await ctx.Journey.MeasureUninstallFootprintAsync(CreateSnapshot());

        Assert.Equal(1, ctx.Executor.MeasureFootprintCallCount);
        Assert.Equal(2048, footprint.InstallDirectoryBytes);
        Assert.Equal(512, footprint.PrefixBytes);
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenHostBusy_SkipsResume()
    {
        var ctx = CreateContext();
        ctx.Host.IsBusyForce = true;
        await ctx.Journey.ResumePersistedAsync(CreateSnapshot(), CancellationToken.None);
        Assert.Equal(0, ctx.Executor.ResumeCallCount);
    }

    [Fact]
    public async Task ResumePersistedAsync_WhenResultNull_SkipsRefreshAndClearsBusy()
    {
        var ctx = CreateContext();
        ctx.Executor.ResumeResult = null;
        await ctx.Journey.ResumePersistedAsync(CreateSnapshot(), CancellationToken.None);
        Assert.Equal(1, ctx.Executor.ResumeCallCount);
        Assert.Empty(ctx.Host.RefreshRequests);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public void PerformStop_StopsExecutorWithoutPrematureResult()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        ctx.Journey.PerformStop();

        Assert.Equal(1, ctx.Executor.StopCallCount);
        Assert.Equal(DownloadStopReason.UserRequested, ctx.Executor.LastStopReason);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenRefreshThrows_PreservesDeletionResultAndClearsBusy()
    {
        var ctx = CreateContext();
        ctx.Host.RefreshException = new IOException("refresh failed");
        ctx.Executor.UninstallResult = new GameOperationResult { Success = true, AffectedFileCount = 17, AffectedBytes = 2048 };

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectory);
        Assert.Same(ctx.Executor.UninstallResult, result);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task PrepareForShutdownAsync_DuringRetry_WaitsAndRejectsLaterAttempts()
    {
        var ctx = CreateContext();
        var snapshot = CreateSnapshot(LauncherRuntimeState.NotInstalled);
        await ctx.Journey.InstallOrUpdateAsync(snapshot);
        var completion = new TaskCompletionSource<GameOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Executor.InstallCompletion = completion;

        var retry = ctx.Journey.InstallOrUpdateAsync(snapshot);
        var shutdown = ctx.Journey.PrepareForShutdownAsync();
        Assert.False(shutdown.IsCompleted);
        completion.SetResult(new GameOperationResult { Success = true });
        await retry;
        await shutdown;
        await ctx.Journey.InstallOrUpdateAsync(snapshot);

        Assert.Equal(2, ctx.Executor.InstallCallCount);
        Assert.Equal(1, ctx.Executor.StopCallCount);
    }

    [Fact]
    public async Task PrepareForShutdownAsync_AfterBackendCompletes_WaitsForJourneyFollowThrough()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeToasts();
        var refreshCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Host.RefreshCompletion = refreshCompletion;
        var operation = ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(LauncherRuntimeState.NotInstalled));
        try
        {
            Assert.Single(ctx.Host.RefreshRequests);
            var shutdown = ctx.Journey.PrepareForShutdownAsync();
            Assert.False(shutdown.IsCompleted);
            refreshCompletion.TrySetResult(true);
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            await shutdown.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(notifications);
        }
        finally
        {
            refreshCompletion.TrySetResult(true);
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static LauncherStatusSnapshot CreateSnapshot(
        LauncherRuntimeState runtimeState = LauncherRuntimeState.Ready,
        string afterLaunchBehavior = AfterLaunchBehaviors.Minimize,
        string gamePath = "") => new()
    {
        RuntimeState = runtimeState,
        LocalGame = new LocalInstallationState { GamePath = gamePath },
        Remote = new LauncherRemoteState(),
        Settings = new LauncherSettings { AfterLaunchBehavior = afterLaunchBehavior }
    };

    private static JourneyTestContext CreateContext()
    {
        var executor = StubGameOperationExecutor.Succeeding();
        var host = new RecordingJourneyHost();
        var errorHandling = new RecordingErrorHandlingService();
        var toastService = new ToastService();
        var localizer = new LocalizationService();
        var sessionMonitor = new FakeGameSessionMonitor();
        var journey = new GameOperationJourney(
            executor, new TestGameShortcutService(), sessionMonitor, localizer, toastService,
            new LocalDiagnostics(), errorHandling, _ => Task.CompletedTask, host);
        return new JourneyTestContext(journey, executor, host, errorHandling, toastService, localizer, sessionMonitor);
    }

    private sealed record JourneyTestContext(
        GameOperationJourney Journey,
        StubGameOperationExecutor Executor,
        RecordingJourneyHost Host,
        RecordingErrorHandlingService ErrorHandling,
        ToastService ToastService,
        LocalizationService Localizer,
        FakeGameSessionMonitor SessionMonitor)
    {
        public List<ToastNotification> SubscribeToasts()
        {
            var notifications = new List<ToastNotification>();
            ToastService.ToastRaised += notifications.Add;
            return notifications;
        }
    }

    private sealed class RecordingJourneyHost : IGameOperationJourneyHost
    {
        private bool busyState;
        public bool IsBusyForce { get; set; }
        public bool IsBusy => IsBusyForce || busyState;
        public LauncherStatusSnapshot? CurrentSnapshot { get; set; }
        public int SetBusyCallCount { get; private set; }
        public bool PrepareOperationCalled { get; private set; }
        public GameOperationResult? CompletedResult { get; private set; }
        public string? LastLaunchCheckResult { get; private set; }
        public string? RepairConfirmationShown { get; private set; }
        public string? TerminateGameConfirmationShown { get; private set; }
        public List<GameOperationsRefreshMode> RefreshRequests { get; } = [];
        public Exception? RefreshException { get; set; }
        public TaskCompletionSource<bool>? RefreshCompletion { get; set; }
        public bool MinimizeRequested { get; private set; }
        public bool ExitRequested { get; private set; }
        public bool ShowRequested { get; private set; }

        public void Present(GameOperationPresentation update)
        {
            switch (update)
            {
                case GameOperationPresentation.Completed c: CompletedResult = c.Value; break;
                case GameOperationPresentation.Busy b: busyState = b.Value; SetBusyCallCount++; break;
                case GameOperationPresentation.Preparing: PrepareOperationCalled = true; break;
                case GameOperationPresentation.Snapshot s: CurrentSnapshot = s.Value; break;
                case GameOperationPresentation.LaunchCheck c: LastLaunchCheckResult = c.Message; break;
                case GameOperationPresentation.RepairConfirmation c: RepairConfirmationShown = c.Message; break;
                case GameOperationPresentation.TerminateGameConfirmation c: TerminateGameConfirmationShown = c.Message; break;
                case GameOperationPresentation.Window { Action: GameOperationWindowAction.Minimize }: MinimizeRequested = true; break;
                case GameOperationPresentation.Window { Action: GameOperationWindowAction.Exit }: ExitRequested = true; break;
                case GameOperationPresentation.Window { Action: GameOperationWindowAction.Show }: ShowRequested = true; break;
            }
        }

        public Task<bool> RefreshAsync(GameOperationsRefreshMode mode)
        {
            RefreshRequests.Add(mode);
            if (RefreshException is not null) throw RefreshException;
            return RefreshCompletion?.Task ?? Task.FromResult(true);
        }

        public Task ShowLogViewerAsync() => Task.CompletedTask;
    }
}
