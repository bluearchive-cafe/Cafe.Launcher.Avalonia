using System.Collections.Concurrent;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameOperationJourneyTests
{
    [Fact]
    public async Task StartGameAsync_WhenHostBusy_SkipsLaunch()
    {
        var ctx = CreateContext();
        ctx.Host.IsBusyForce = true;
        await ctx.Journey.StartGameAsync(CreateSnapshot());
        Assert.Equal(0, ctx.Executor.LaunchCallCount);
        Assert.Equal(0, ctx.Host.SetBusyCallCount);
    }

    [Theory]
    [InlineData(ManifestValidationStatus.Passed, LocalizationKeys.ManifestValidationPassed)]
    [InlineData(ManifestValidationStatus.Skipped, LocalizationKeys.LaunchCheckSkipped)]
    [InlineData(ManifestValidationStatus.RemoteUnavailable, LocalizationKeys.LaunchCheckRemoteUnavailable)]
    public async Task StartGameAsync_WhenLaunchSucceeds_ReportsCheckResultMinimizesAndClearsBusy(
        ManifestValidationStatus checkStatus, LocalizationKeys checkMessage)
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch(checkStatus: checkStatus);
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Equal(1, ctx.Executor.LaunchCallCount);
        Assert.Equal(ctx.Localizer.T(checkMessage), ctx.Host.LastLaunchCheckResult);
        Assert.True(ctx.Host.MinimizeRequested);
        Assert.False(ctx.Host.IsBusy);
        Assert.Equal(2, ctx.Host.SetBusyCallCount);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Success);
    }

    [Theory]
    [InlineData(AfterLaunchBehaviors.KeepOpen, false, false, LocalizationKeys.GameLaunched)]
    [InlineData(AfterLaunchBehaviors.Exit, false, true, LocalizationKeys.GameLaunchedExiting)]
    [InlineData("somethingElse", true, false, null)]
    public async Task StartGameAsync_HonorsAfterLaunchBehaviorAndSnackbar(
        string behavior, bool expectMinimize, bool expectExit, LocalizationKeys? expectedSnackbar)
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.StartGameAsync(CreateSnapshot(afterLaunchBehavior: behavior));

        Assert.Equal(expectMinimize, ctx.Host.MinimizeRequested);
        Assert.Equal(expectExit, ctx.Host.ExitRequested);
        if (expectedSnackbar.HasValue)
            Assert.Contains(notifications, t => t.Severity == MessageSeverity.Success && t.Message == ctx.Localizer.T(expectedSnackbar.Value));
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
        ctx.Executor.LaunchResult = new GameLaunchResult.ValidationFailed(
            new ManifestValidationResult(ManifestValidationStatus.FilesDamaged, MissingFileCount: 1, SizeMismatchFileCount: 1));
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Equal(ctx.Localizer.F(LocalizationKeys.ManifestValidationFailed, 1, 1), ctx.Host.LastLaunchCheckResult);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.LaunchDamageRepairPrompt), ctx.Host.RepairConfirmationShown);
        Assert.DoesNotContain(notifications, t => t.Severity == MessageSeverity.Warning);
        Assert.False(ctx.Host.MinimizeRequested);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchFailsWithoutDamagedFiles_ShowsPersistentError()
    {
        var ctx = CreateContext();
        var expectedMessage = ctx.Localizer.F(LocalizationKeys.LocalManifestUnreadable, "manifest.json");
        ctx.Executor.LaunchResult = new GameLaunchResult.ValidationFailed(
            new ManifestValidationResult(ManifestValidationStatus.LocalManifestUnreadable, "manifest.json"));
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.RepairConfirmationShown);
        Assert.Equal(expectedMessage, ctx.Host.LastLaunchCheckResult);
        Assert.Empty(notifications);
        Assert.Equal(expectedMessage, ctx.Host.Issue?.Reason);
    }

    [Fact]
    public async Task StartGameAsync_WhenRuntimeThrows_KeepsCheckStatusAndShowsLaunchFailure()
    {
        var ctx = CreateContext();
        var exception = new InvalidOperationException("runtime unavailable");
        ctx.Executor.LaunchResult = new GameLaunchResult.RuntimeThrew(
            new ManifestValidationResult(ManifestValidationStatus.Skipped),
            new GameLaunchRequest("BlueArchive", "BlueArchive.exe", "game-path", []), "umu", exception);
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.StartGameAsync(CreateSnapshot());

        Assert.Equal(ctx.Localizer.T(LocalizationKeys.LaunchCheckSkipped), ctx.Host.LastLaunchCheckResult);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameLaunchErrorReason), ctx.Host.Issue?.Reason);
        Assert.Contains(exception.GetType().Name, ctx.Host.Issue!.TechnicalDetails, StringComparison.Ordinal);
        Assert.Null(ctx.Host.RepairConfirmationShown);
        Assert.Equal(0, ctx.SessionMonitor.BeginSessionCallCount);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchSucceeds_HandsSessionToMonitor()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch("umu", ["BlueArchive"]);
        var snapshot = CreateSnapshot();
        await ctx.Journey.StartGameAsync(snapshot);

        Assert.Equal(1, ctx.SessionMonitor.BeginSessionCallCount);
        Assert.Equal(("umu", (IReadOnlyList<string>)["BlueArchive"]), ctx.SessionMonitor.LastBeginSession);
        Assert.Equal(snapshot.LocalGame.GamePath, ctx.SessionMonitor.LastBeginSessionInstallDirectory);
    }

    [Theory]
    [InlineData(GameWindowModes.Maximized)]
    [InlineData(GameWindowModes.Minimized)]
    public async Task StartGameAsync_WhenWindowStateMode_AppliesStateWithKnownGameProcesses(string mode)
    {
        using var windowStates = new RecordingGameWindowStateService();
        var ctx = CreateContext(windowStates);
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch("native", ["BlueArchive"]);
        var snapshot = CreateSnapshot(gamePath: "game-path");
        snapshot.Settings.GameWindowMode = mode;

        await ctx.Journey.StartGameAsync(snapshot);

        var call = Assert.Single(windowStates.Calls);
        Assert.Equal(mode, call.WindowMode);
        Assert.Equal((IReadOnlyList<string>)["BlueArchive"], call.Query.KnownExeNames);
        Assert.Equal("game-path", call.Query.InstallDirectory);
    }

    [Theory]
    [InlineData(GameWindowModes.Default)]
    [InlineData(GameWindowModes.Fullscreen)]
    [InlineData(GameWindowModes.Windowed)]
    public async Task StartGameAsync_WhenModeNeedsNoWindowStateAction_DoesNotCallWindowStateService(string mode)
    {
        using var windowStates = new RecordingGameWindowStateService();
        var ctx = CreateContext(windowStates);
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch();
        var snapshot = CreateSnapshot();
        snapshot.Settings.GameWindowMode = mode;

        await ctx.Journey.StartGameAsync(snapshot);

        Assert.Empty(windowStates.Calls);
    }

    [Fact]
    public async Task StartGameAsync_WhenLaunchFails_MonitorIsNotToldAboutASession()
    {
        var ctx = CreateContext();
        ctx.Executor.LaunchResult = new GameLaunchResult.TargetUnavailable(GameLaunchTargetStatus.ExecutableNameEmpty, "");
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
    public async Task RequestTerminateGameAsync_WhenNoProcessesAndSessionIdle_ShowsInfoSnackbarWithoutConfirmation()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = [];
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Info && t.Message == ctx.Localizer.T(LocalizationKeys.TerminateGameNotRunning));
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
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Equal(1, ctx.SessionMonitor.MarkExitedIfRunningCallCount);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Info && t.Message == ctx.Localizer.T(LocalizationKeys.TerminateGameNotRunning));
    }

    [Fact]
    public async Task RequestTerminateGameAsync_WhenScanTimesOutAndSessionIdle_ShowsScanUnavailableWarning()
    {
        var ctx = CreateContext();
        ctx.Executor.FindRunningGameResult = null;
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.RequestTerminateGameAsync(CreateSnapshot());

        Assert.Null(ctx.Host.TerminateGameConfirmationShown);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameProcessScanUnavailable), ctx.Host.Issue?.Reason);
    }

    [Fact]
    public async Task TerminateGameAsync_WhenTerminated_EndsSessionAndShowsSuccessSnackbar()
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(GameProcessTerminationStatus.Terminated, ["BlueArchive"], []);
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.Equal(1, ctx.SessionMonitor.BeginTerminationCallCount);
        Assert.Equal(1, ctx.SessionMonitor.EndTerminationCallCount);
        Assert.True(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Success && t.Message == ctx.Localizer.F(LocalizationKeys.TerminateGameSucceeded, "BlueArchive.exe"));
    }

    [Theory]
    [InlineData(GameProcessTerminationStatus.PartiallyTerminated, new[] { "BlueArchive" }, new[] { "xldr_BlueArchiveOnline_JP" }, LocalizationKeys.TerminateGamePartialFailure, "xldr_BlueArchiveOnline_JP.exe")]
    [InlineData(GameProcessTerminationStatus.Failed, new string[0], new[] { "BlueArchive" }, LocalizationKeys.TerminateGameFailed, "BlueArchive.exe")]
    public async Task TerminateGameAsync_WhenTerminationIncomplete_KeepsSessionActiveAndReportsFailure(
        GameProcessTerminationStatus status, string[] terminated, string[] failed, LocalizationKeys key, string expectedArg)
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(status, terminated, failed, "Access denied");
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.False(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Running, ctx.SessionMonitor.State);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.F(key, expectedArg), ctx.Host.Issue?.Reason);
    }

    [Theory]
    [InlineData(GameProcessTerminationStatus.NotRunning, MessageSeverity.Info, LocalizationKeys.TerminateGameNotRunning)]
    [InlineData(GameProcessTerminationStatus.Terminated, MessageSeverity.Success, LocalizationKeys.TerminateGameSucceededGeneric)]
    public async Task TerminateGameAsync_WhenNoNamesAreAvailable_UsesGenericFeedbackAndEndsSession(
        GameProcessTerminationStatus status, MessageSeverity severity, LocalizationKeys message)
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = new GameProcessTerminationResult(status, [], [], "Process disappeared during scan");
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.True(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Exited, ctx.SessionMonitor.State);
        Assert.Contains(notifications, t => t.Severity == severity && t.Message == ctx.Localizer.T(message));
    }

    [Fact]
    public async Task TerminateGameAsync_WhenTimedOut_KeepsSessionActiveAndShowsPersistentError()
    {
        var ctx = CreateContext();
        ctx.SessionMonitor.Transition(GameSessionState.Running);
        ctx.Executor.TerminateGameResult = null;
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.TerminateGameAsync(CreateSnapshot());

        Assert.False(ctx.SessionMonitor.LastEndTerminationResult);
        Assert.Equal(GameSessionState.Running, ctx.SessionMonitor.State);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.GameProcessScanUnavailable), ctx.Host.Issue?.Reason);
    }

    [Theory]
    [InlineData(unchecked((int)0xC0000135), true)]
    [InlineData(-1, false)]
    public void NotifySessionStartFailed_RestoresWindowAndReportsExitCode(int expectedCode, bool hasExitInfo)
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeSnackbars();
        var exit = hasExitInfo ? new GameLaunchExitInfo(expectedCode, TimeSpan.FromSeconds(2.4), DateTimeOffset.Now, "wine") : null;

        ctx.Journey.NotifySessionStartFailed(exit);

        Assert.True(ctx.Host.ShowRequested);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.GameSessionStartFailed, expectedCode), ctx.Host.Issue?.Reason);
    }

    [Theory]
    [InlineData(AfterLaunchBehaviors.Minimize, true)]
    [InlineData(AfterLaunchBehaviors.KeepOpen, false)]
    [InlineData(AfterLaunchBehaviors.Exit, false)]
    [InlineData(null, false)]
    public void NotifySessionExited_RestoresWindowOnlyWhenMinimized(string? behavior, bool expectShow)
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeSnackbars();
        ctx.Journey.NotifySessionExited(behavior is null ? null : CreateSnapshot(afterLaunchBehavior: behavior));
        Assert.Equal(expectShow, ctx.Host.ShowRequested);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenReady_RequestsRefreshAndShowsUpToDateSnackbar()
    {
        var ctx = CreateContext();
        ctx.Host.CurrentSnapshot = CreateSnapshot(LauncherRuntimeState.Ready);
        var notifications = ctx.SubscribeSnackbars();

        await ctx.Journey.CheckForUpdateAsync(CreateSnapshot(LauncherRuntimeState.Ready));

        Assert.Contains(GameOperationsRefreshMode.SkipPersistedResume, ctx.Host.RefreshRequests);
        Assert.Contains(notifications, t => t.Severity == MessageSeverity.Success);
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
        var notifications = ctx.SubscribeSnackbars();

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
    public async Task InstallOrUpdateAsync_WhenFinished_EmitsTypedResultWithoutSnackbar(int code)
    {
        var ctx = CreateContext();
        ctx.Executor.InstallResult = (GameOperationErrorCode)code switch
        {
            GameOperationErrorCode.Network => new GameDownloadResult.NetworkFailed(GameOperation.InstallOrUpdate, "offline"),
            GameOperationErrorCode.InsufficientDiskSpace => new GameDownloadResult.InsufficientDiskSpace(GameOperation.InstallOrUpdate),
            GameOperationErrorCode.Stopped => new GameDownloadResult.Stopped(GameOperation.InstallOrUpdate),
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
        var notifications = ctx.SubscribeSnackbars();
        await ctx.Journey.InstallOrUpdateAsync(CreateSnapshot(LauncherRuntimeState.NotInstalled));

        Assert.NotNull(ctx.Host.CompletedResult);
        Assert.Equal((GameOperationErrorCode)code, ctx.Host.CompletedResult.ErrorCode);
        Assert.NotEmpty(ctx.Host.CompletedResult.Message);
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
        var notifications = ctx.SubscribeSnackbars();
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
        var notifications = ctx.SubscribeSnackbars();
        ctx.Executor.ValidateUninstallResult = new GameUninstallResult.PathMissing("missing-path");

        Assert.Null(await ctx.Journey.ValidateUninstallAsync(CreateSnapshot()));
        Assert.Equal(1, ctx.Executor.ValidateUninstallCallCount);
        Assert.Empty(notifications);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.GamePathMissing, "missing-path"), ctx.Host.Issue?.Reason);
    }

    [Fact]
    public async Task ValidateUninstallAsync_WhenValidationSucceeds_ReturnsTheResultWithoutReporting()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeSnackbars();
        ctx.Executor.ValidateUninstallResult = new GameUninstallResult.Validated();

        var validation = await ctx.Journey.ValidateUninstallAsync(CreateSnapshot());
        Assert.NotNull(validation);
        Assert.True(validation.Success);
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmUninstallAsync_WhenProcessCheckBlocks_ShowsLocalizedFailureWithoutSnackbars(bool timeout)
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeSnackbars();
        ctx.Executor.UninstallResult = new GameUninstallResult.ProcessBlocked(timeout
            ? new GameProcessBlock.ScanUnavailable()
            : new GameProcessBlock.Running(["BlueArchive"]));

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectoryAndManagedCompatibility);

        Assert.False(result.Success);
        Assert.Equal(GameOperationErrorCode.GameRunning, result.ErrorCode);
        Assert.Equal(timeout ? ctx.Localizer.T(LocalizationKeys.GameProcessScanUnavailable)
            : ctx.Localizer.F(LocalizationKeys.GameIsRunning, "BlueArchive.exe"), result.Message);
        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenCompleted_OnlyAbbreviatesTheMessage()
    {
        var ctx = CreateContext();
        var notifications = ctx.SubscribeSnackbars();
        var leftovers = Enumerable.Range(1, 7).Select(i => $"locked-{i}").ToArray();
        ctx.Executor.UninstallResult = new GameUninstallResult.Completed(new(17, 2048, leftovers), "custom-prefix");

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectory);

        Assert.True(result.Success);
        Assert.Equal(GameOperationErrorCode.None, result.ErrorCode);
        Assert.Equal(ctx.Localizer.F(LocalizationKeys.UninstallCompletedWithLeftoversKeptPrefix,
            string.Join(Environment.NewLine, leftovers.Take(5)), "custom-prefix"), result.Message);
        Assert.NotNull(result.UninstallDetails);
        Assert.Equal(leftovers, result.UninstallDetails.Leftovers);
        Assert.Equal("custom-prefix", result.UninstallDetails.KeptPrefixPath);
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
        Assert.Equal(new UninstallFootprint(2048, 512), footprint);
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
        var notifications = ctx.SubscribeSnackbars();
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
        ctx.Executor.UninstallResult = new GameUninstallResult.Completed(new(17, 2048, []), null);

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectory);
        Assert.True(result.Success);
        Assert.Equal(17, result.AffectedFileCount);
        Assert.Equal(2048, result.AffectedBytes);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.UninstallCompleted), result.Message);
        Assert.False(ctx.Host.IsBusy);
    }

    [Fact]
    public async Task ConfirmUninstallAsync_WhenHostIsBusy_RejectsWithoutInvokingExecutor()
    {
        var ctx = CreateContext();
        ctx.Host.Present(new GameOperationPresentation.Busy(true));

        var result = await ctx.Journey.ConfirmUninstallAsync(CreateSnapshot(), UninstallScope.GameDirectory);

        Assert.False(result.Success);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.OperationUnavailableForCurrentState), result.Message);
        Assert.Equal(0, ctx.Executor.UninstallCallCount);
    }

    [Fact]
    public async Task PrepareForShutdownAsync_DuringRetry_WaitsAndRejectsLaterAttempts()
    {
        var ctx = CreateContext();
        var snapshot = CreateSnapshot(LauncherRuntimeState.NotInstalled);
        await ctx.Journey.InstallOrUpdateAsync(snapshot);
        var completion = new TaskCompletionSource<GameDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Executor.InstallCompletion = completion;

        var retry = ctx.Journey.InstallOrUpdateAsync(snapshot);
        var shutdown = ctx.Journey.PrepareForShutdownAsync();
        Assert.False(shutdown.IsCompleted);
        completion.SetResult(new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1));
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
        var notifications = ctx.SubscribeSnackbars();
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

    private static JourneyTestContext CreateContext(IGameWindowStateService? gameWindowStateService = null)
    {
        var executor = StubGameOperationExecutor.Succeeding();
        var host = new RecordingJourneyHost();
        var errorHandling = new RecordingErrorDiagnostics();
        var snackbarService = new SnackbarService();
        var localizer = new LocalizationService();
        var sessionMonitor = new FakeGameSessionMonitor();
        var journey = new GameOperationJourney(
            executor, new TestGameShortcutService(), sessionMonitor, localizer, snackbarService,
            new LocalDiagnostics(), errorHandling, _ => Task.CompletedTask, host, gameWindowStateService);
        return new JourneyTestContext(journey, executor, host, errorHandling, snackbarService, localizer, sessionMonitor);
    }

    private sealed record JourneyTestContext(
        GameOperationJourney Journey,
        StubGameOperationExecutor Executor,
        RecordingJourneyHost Host,
        RecordingErrorDiagnostics ErrorHandling,
        SnackbarService SnackbarService,
        LocalizationService Localizer,
        FakeGameSessionMonitor SessionMonitor)
    {
        public List<SnackbarMessage> SubscribeSnackbars()
        {
            var notifications = new List<SnackbarMessage>();
            SnackbarService.MessageEnqueued += notifications.Add;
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
        public UI.Features.Diagnostics.ErrorDetails? Issue { get; private set; }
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
                case GameOperationPresentation.Issue issue: Issue = issue.Value; break;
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
    }

    [Fact]
    public async Task PrepareForShutdownAsync_CancelsAndAwaitsInFlightGameWindowStateAction()
    {
        using var windowStates = new RecordingGameWindowStateService { BlockUntilCancelled = true };
        var ctx = CreateContext(windowStates);
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch("native", ["BlueArchive"]);
        var snapshot = CreateSnapshot(gamePath: "game-path");
        snapshot.Settings.GameWindowMode = GameWindowModes.Maximized;

        await ctx.Journey.StartGameAsync(snapshot);
        Assert.True(windowStates.Started.Wait(TimeSpan.FromSeconds(5)));

        await ctx.Journey.PrepareForShutdownAsync();

        Assert.True(windowStates.WasCancelled);
    }

    [Fact]
    public async Task StartGameAsync_WhenSecondLaunchSupersedesWatcher_CancelsOldAndTracksItForShutdown()
    {
        using var windowStates = new RecordingGameWindowStateService { BlockUntilCancelled = true };
        var ctx = CreateContext(windowStates);
        ctx.Executor.LaunchResult = StubGameOperationExecutor.SuccessfulLaunch("native", ["BlueArchive"]);
        var snapshot = CreateSnapshot(gamePath: "game-path");
        snapshot.Settings.GameWindowMode = GameWindowModes.Maximized;

        await ctx.Journey.StartGameAsync(snapshot);
        Assert.True(windowStates.Started.Wait(TimeSpan.FromSeconds(5)));

        // 在关停前，第二次启动会替换掉第一次启动创建的窗口状态监听。
        await ctx.Journey.StartGameAsync(snapshot);
        await windowStates.WaitForCallCountAsync(2, TimeSpan.FromSeconds(5));

        // 被替换的旧任务必须已被取消（从而立即退出其 30 秒等待）。
        Assert.True(windowStates.Cancelled.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(windowStates.WasCancelled);

        await ctx.Journey.PrepareForShutdownAsync();
    }

    private sealed class RecordingGameWindowStateService : IGameWindowStateService, IDisposable
    {
        private int cancelled;
        public ConcurrentQueue<(string WindowMode, RunningGameQuery Query)> Calls { get; } = new();
        public bool BlockUntilCancelled { get; init; }
        public ManualResetEventSlim Started { get; } = new(false);
        public ManualResetEventSlim Cancelled { get; } = new(false);
        public bool WasCancelled => Volatile.Read(ref cancelled) != 0;

        public Task WaitForCallCountAsync(int count, TimeSpan timeout) =>
            TestWait.UntilAsync(
                () => Calls.Count >= count,
                timeout,
                $"Expected {count} game window state calls");

        public async Task ApplyAsync(string windowMode, RunningGameQuery query, CancellationToken cancellationToken = default)
        {
            Calls.Enqueue((windowMode, query));
            if (!BlockUntilCancelled)
            {
                return;
            }

            Started.Set();
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Volatile.Write(ref cancelled, 1);
                Cancelled.Set();
                throw;
            }
        }

        public void Dispose()
        {
            Started.Dispose();
            Cancelled.Dispose();
        }
    }
}
