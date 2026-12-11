using Cafe.Launcher.Core;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;
using Serilog.Events;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class DebugViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Theory]
    [InlineData(LauncherLanguages.English, "Download paused.")]
    [InlineData(LauncherLanguages.Japanese, "ダウンロードを一時停止しました。")]
    public void TogglePauseResume_WhenOperationBecomesPaused_ReportsLocalizedResult(string language, string expected)
    {
        using var ctx = CreateContext(language);
        ctx.ApplyPausableDownload();

        ctx.Vm.TogglePauseResumeCommand.Execute(null);

        Assert.Equal(expected, ctx.Vm.LastActionResult);
    }

    [Fact]
    public void Dispose_WhenOperationPauseStateChanges_DoesNotUpdateDebugState()
    {
        using var ctx = CreateContext();
        ctx.ApplyPausableDownload();
        ctx.Vm.Dispose();

        ctx.Operations.PauseResumeCommand.Execute(null);

        Assert.False(ctx.Vm.IsDownloadPaused);
    }

    [Fact]
    public async Task InstallationRunningChanged_WhenJourneyForwardsEvent_UpdatesDebugState()
    {
        using var ctx = CreateContext();
        await ctx.Vm.OpenCommand.ExecuteAsync(null);
        Assert.True(ctx.Vm.IsDownloadRunning);

        ctx.Backend.IsDownloadRunning = false;

        Assert.False(ctx.Vm.IsDownloadRunning);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugIdle), ctx.Vm.DownloadStatusText);
    }

    [Fact]
    public async Task TestActionToastCommand_RaisesPrimarySuccessAndSecondaryFailureActions()
    {
        using var ctx = CreateContext();
        ToastNotification? raised = null;
        ctx.ToastService.ToastRaised += toast => raised = toast;

        ctx.Vm.TestActionToastCommand.Execute(null);

        Assert.NotNull(raised);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugActionToastTitle), raised.Title);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugSimulateSuccess), raised.PrimaryAction!.Label);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugSimulateFailure), raised.SecondaryAction!.Label);
        Assert.True((await raised.PrimaryAction.ExecuteAsync(CancellationToken.None)).IsSuccess);
        var failure = await raised.SecondaryAction.ExecuteAsync(CancellationToken.None);
        Assert.False(failure.IsSuccess);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugActionFailureTitle), failure.Title);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugActionFailureMessage), failure.Message);
    }

    [Fact]
    public async Task ResetSettingsCommand_RequiresConfirmationBeforeResetting()
    {
        using var ctx = CreateContext();
        var (confirmationCount, resetCount) = (0, 0);
        ctx.Vm.ResetSettingsConfirmationRequested += () => confirmationCount++;
        ctx.Vm.ResetSettingsRequested += () => { resetCount++; return Task.CompletedTask; };

        ctx.Vm.ResetSettingsCommand.Execute(null);
        Assert.Equal(1, confirmationCount);
        Assert.Equal(0, resetCount);

        await ctx.Vm.ConfirmResetSettingsAsync();
        Assert.Equal(1, resetCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AsyncRequestEvent_AwaitsSubscribersStrictlyInRegistrationOrder(bool isReset)
    {
        using var ctx = CreateContext();
        var sequence = new List<string>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<Task> first = async () => { sequence.Add("first-start"); await release.Task; sequence.Add("first-end"); };
        Func<Task> second = () => { sequence.Add("second"); return Task.CompletedTask; };
        if (isReset) { ctx.Vm.ResetSettingsRequested += first; ctx.Vm.ResetSettingsRequested += second; }
        else { ctx.Vm.RefreshRequested += first; ctx.Vm.RefreshRequested += second; }

        var task = isReset ? ctx.Vm.ConfirmResetSettingsAsync() : ctx.Vm.RefreshStateCommand.ExecuteAsync(null);
        await Task.Yield();
        Assert.Equal(["first-start"], sequence);

        release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["first-start", "first-end", "second"], sequence);
    }

    [Fact]
    public void SimulateFatalCrash_WhenInvoked_RoutesThroughFatalCrashBoundary()
    {
        using var ctx = CreateContext();
        ctx.Vm.SimulateFatalCrashCommand.Execute(null);

        var request = Assert.Single(ctx.FatalCrash.Requests);
        Assert.Equal(CrashOrigin.DebugSimulation, request.Origin);
        Assert.IsType<InvalidOperationException>(request.Exception);
        Assert.Equal("Fatal crash simulated.", ctx.Vm.LastActionResult);
    }

    [Fact]
    public async Task OpenAndCloseCommands_WithBuildIdentity_PopulateSystemInfoAndToggleVisibility()
    {
        using var ctx = CreateContext(buildIdentity: new LauncherBuildIdentity("2.3.4", "abc1234", "2026-12-01 10:00", "Release"));
        await ctx.Vm.OpenCommand.ExecuteAsync(null);

        Assert.True(ctx.Vm.IsVisible);
        Assert.Equal(tempDir.DataRoot.Root, ctx.Vm.DataDirectoryPath);
        Assert.Contains("2.3.4", ctx.Vm.SystemInfoText, StringComparison.Ordinal);
        Assert.Contains("abc1234", ctx.Vm.SystemInfoText, StringComparison.Ordinal);
        Assert.Contains("Release", ctx.Vm.SystemInfoText, StringComparison.Ordinal);
        Assert.NotEmpty(ctx.Vm.SettingsJsonDisplay);

        ctx.Vm.CloseCommand.Execute(null);
        Assert.False(ctx.Vm.IsVisible);
    }

    [Theory]
    [InlineData(LogEventLevel.Verbose, 0)]
    [InlineData(LogEventLevel.Debug, 1)]
    [InlineData(LogEventLevel.Information, 2)]
    [InlineData(LogEventLevel.Warning, 3)]
    [InlineData(LogEventLevel.Error, 4)]
    [InlineData(LogEventLevel.Fatal, 5)]
    public void LogLevel_RoundTripsBetweenLoggerAndSelectedIndex(LogEventLevel level, int index)
    {
        using var readCtx = CreateContext();
        readCtx.Logger.SetMinimumLevel(level);
        readCtx.Vm.RefreshLocalizedText();
        Assert.Equal(index, readCtx.Vm.SelectedLogLevelIndex);
        Assert.Equal(readCtx.Vm.LogLevelOptions[index], readCtx.Vm.LogLevelDisplay);

        using var writeCtx = CreateContext();
        if (index == 0) { writeCtx.Vm.SelectedLogLevelIndex = 2; }
        writeCtx.Vm.SelectedLogLevelIndex = index;
        Assert.Equal(level, writeCtx.Logger.MinimumLevel);
        Assert.Equal(writeCtx.Vm.LogLevelOptions[index], writeCtx.Vm.LogLevelDisplay);
        Assert.Contains(writeCtx.Vm.LogLevelDisplay, writeCtx.Vm.LastActionResult, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void SelectedLogLevelIndex_WhenOutOfRange_DoesNotChangeMinimumLevel(int outOfRangeIndex)
    {
        using var ctx = CreateContext();
        ctx.Logger.SetMinimumLevel(LogEventLevel.Warning);

        ctx.Vm.SelectedLogLevelIndex = outOfRangeIndex;

        Assert.Equal(LogEventLevel.Warning, ctx.Logger.MinimumLevel);
        Assert.Equal(string.Empty, ctx.Vm.LastActionResult);
    }

    [Theory]
    [InlineData("Verbose", LocalizationKeys.LogLevelVerbose)]
    [InlineData("Debug", LocalizationKeys.LogLevelDebug)]
    [InlineData("Info", LocalizationKeys.LogLevelInformation)]
    [InlineData("Warn", LocalizationKeys.LogLevelWarning)]
    [InlineData("Error", LocalizationKeys.LogLevelError)]
    [InlineData("Fatal", LocalizationKeys.LogLevelFatal)]
    [InlineData("Unknown", LocalizationKeys.LogLevelInformation)]
    public async Task WriteTestLogCommand_WritesEntryAndReportsLocalizedSeverity(
        string severity, LocalizationKeys expectedDisplayKey)
    {
        using var ctx = CreateContext();
        await ctx.Vm.WriteTestLogCommand.ExecuteAsync(severity);

        Assert.Contains(ctx.Localizer.T(expectedDisplayKey), ctx.Vm.LastActionResult, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Info", ToastSeverity.Info, LocalizationKeys.LogLevelInformation)]
    [InlineData("Success", ToastSeverity.Success, LocalizationKeys.ToastSuccess)]
    [InlineData("Warning", ToastSeverity.Warning, LocalizationKeys.LogLevelWarning)]
    [InlineData("Error", ToastSeverity.Error, LocalizationKeys.LogLevelError)]
    public void TestToastCommand_ForKnownSeverity_RaisesMatchingToast(
        string severity, ToastSeverity expectedSeverity, LocalizationKeys expectedDisplayKey)
    {
        using var ctx = CreateContext();
        ToastNotification? raised = null;
        ctx.ToastService.ToastRaised += toast => raised = toast;

        ctx.Vm.TestToastCommand.Execute(severity);

        Assert.NotNull(raised);
        Assert.Equal(expectedSeverity, raised.Severity);
        Assert.Contains(ctx.Localizer.T(expectedDisplayKey), ctx.Vm.LastActionResult, StringComparison.Ordinal);
    }

    [Fact]
    public void TestToastCommand_ForUnknownSeverity_DoesNotRaiseToastAndReportsRawSeverity()
    {
        using var ctx = CreateContext();
        ToastNotification? raised = null;
        ctx.ToastService.ToastRaised += toast => raised = toast;

        ctx.Vm.TestToastCommand.Execute("Custom");

        Assert.Null(raised);
        Assert.Contains("Custom", ctx.Vm.LastActionResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TriggerErrorDialogCommand_RoutesThroughCriticalErrorPipeline()
    {
        using var ctx = CreateContext();
        CriticalErrorInfo? raised = null;
        ctx.ErrorHandling.CriticalErrorRequested += info => raised = info;

        await ctx.Vm.TriggerErrorDialogCommand.ExecuteAsync(null);

        Assert.NotNull(raised);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugCriticalErrorTriggered), ctx.Vm.LastActionResult);
    }

    [Fact]
    public async Task SimulateHandledErrorCommand_RoutesThroughHandledErrorPipelineWithToast()
    {
        using var ctx = CreateContext();
        ToastNotification? raised = null;
        ctx.ToastService.ToastRaised += toast => raised = toast;

        await ctx.Vm.SimulateHandledErrorCommand.ExecuteAsync(null);

        Assert.NotNull(raised);
        Assert.Equal(ToastSeverity.Error, raised.Severity);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.DebugHandledErrorSimulated), ctx.Vm.LastActionResult);
    }

    [Fact]
    public void TogglePauseResume_WhenCannotPause_DoesNothingAndWhenResumedReportsResumed()
    {
        using var ctx = CreateContext();
        ctx.Vm.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(string.Empty, ctx.Vm.LastActionResult);

        ctx.ApplyPausableDownload();
        ctx.Vm.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.PauseRequested), ctx.Vm.LastActionResult);

        ctx.Vm.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.ResumeRequested), ctx.Vm.LastActionResult);
    }

    [Fact]
    public void StopDownloadCommand_OnlyRequestsStopWhileDownloadIsRunning()
    {
        using var ctx = CreateContext();
        ctx.Backend.IsDownloadRunning = false;
        ctx.Vm.StopDownloadCommand.Execute(null);
        Assert.Equal(string.Empty, ctx.Vm.LastActionResult);

        ctx.Backend.IsDownloadRunning = true;
        ctx.Vm.StopDownloadCommand.Execute(null);
        Assert.Equal(ctx.Localizer.T(LocalizationKeys.StopRequested), ctx.Vm.LastActionResult);
    }

    [Fact]
    public void Dispose_WhenCalledRepeatedly_IsIdempotent()
    {
        using var ctx = CreateContext();
        ctx.Vm.Dispose();
        ctx.Vm.Dispose();
    }

    [Fact]
    public async Task OpenCommand_WhenSettingsReadFails_ShowsFormattedFailureMessage()
    {
        using var ctx = CreateContext(settingsService: new ThrowingSettingsService("disk read error"));
        await ctx.Vm.OpenCommand.ExecuteAsync(null);

        Assert.Contains("disk read error", ctx.Vm.SettingsJsonDisplay, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResetSettingsAndConfirm_WithoutSubscribers_AreSafeNoOps()
    {
        using var ctx = CreateContext();
        ctx.Vm.ResetSettingsCommand.Execute(null);
        await ctx.Vm.ConfirmResetSettingsAsync();

        Assert.Equal(string.Empty, ctx.Vm.LastActionResult);
    }

    [Fact]
    public void TestToastCommand_WhenFormatTemplateIsMalformed_FallsBackToRawTemplate()
    {
        var customLocalizer = new LocalizationService(new LocalizationTestSource(new Dictionary<string, Dictionary<string, string>>
        {
            [LauncherLanguages.English] = new(StringComparer.Ordinal) { ["debugToastShown"] = "{0", ["debugTestToastMessage"] = "msg {0} {1}" }
        }));
        using var ctx = CreateContext(localizer: customLocalizer);

        ctx.Vm.TestToastCommand.Execute("Custom");

        Assert.Equal("{0", ctx.Vm.LastActionResult);
    }

    public void Dispose() => tempDir.Dispose();

    private TestContext CreateContext(
        string language = LauncherLanguages.English,
        LauncherBuildIdentity? buildIdentity = null,
        ILauncherSettingsService? settingsService = null,
        LocalizationService? localizer = null)
    {
        localizer ??= new LocalizationService();
        localizer.SetLanguage(language);
        var (toastService, diagnostics, backend, fatalCrash) = (
            new ToastService(), new LocalDiagnostics(), new StubGameOperationExecutor { IsDownloadRunning = true }, new StubFatalCrashService());
        var shell = new ShellViewModel(LauncherProfiles.Cafe, localizer, toastService,
            new PresentationEnvironment { GetLocalNow = static () => LauncherTestGraph.DefaultLocalNow });
        var dialogs = new DialogsViewModel(LauncherProfiles.Cafe, localizer,
            new NoticeStateService(TestDataRoot.ForDirectory(Path.Combine(tempDir, "notices.json"))),
            new SetupWizardViewModel(localizer, new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan), diagnostics, new StubFilePickerService()),
            diagnostics);
        var errorHandling = new ErrorHandlingService(localizer, diagnostics, toastService);
        var operations = new GameOperationsViewModel(backend, new TestGameShortcutService(), new FakeGameSessionMonitor(),
            localizer, toastService, diagnostics, shell, dialogs, errorHandling, _ => Task.CompletedTask);
        var logger = new UnifiedLogger(Path.Combine(tempDir, "logs"));
        var vm = new DebugViewModel(tempDir.DataRoot, toastService, logger, errorHandling, fatalCrash,
            settingsService ?? new LauncherSettingsService(tempDir.DataRoot), operations, shell, buildIdentity);
        return new TestContext(vm, operations, backend, logger, toastService, localizer, fatalCrash, errorHandling);
    }

    private sealed class ThrowingSettingsService(string message) : ILauncherSettingsService
    {
        public Task<LauncherSettings> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<LauncherSettings>(new IOException(message));
    }

    private sealed record TestContext(
        DebugViewModel Vm, GameOperationsViewModel Operations, StubGameOperationExecutor Backend, UnifiedLogger Logger,
        ToastService ToastService, LocalizationService Localizer, StubFatalCrashService FatalCrash, ErrorHandlingService ErrorHandling)
        : IDisposable
    {
        public void ApplyPausableDownload() => Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download, Stage = GameOperationStage.Downloading, CanPause = true
        });

        public void Dispose() => Logger.Dispose();
    }
}
