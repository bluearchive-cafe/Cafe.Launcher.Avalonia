using Cafe.Launcher.Core;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;
using Serilog.Events;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class DebugViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public void TogglePauseResume_WhenOperationBecomesPaused_ReportsPaused()
    {
        using var context = CreateContext();
        context.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            CanPause = true
        });

        context.ViewModel.TogglePauseResumeCommand.Execute(null);

        Assert.Equal("Download paused.", context.ViewModel.LastActionResult);
    }

    [Fact]
    public void TogglePauseResume_WhenLanguageIsJapanese_ReportsLocalizedResult()
    {
        using var context = CreateContext(LauncherLanguages.Japanese);
        context.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            CanPause = true
        });

        context.ViewModel.TogglePauseResumeCommand.Execute(null);

        Assert.Equal("ダウンロードを一時停止しました。", context.ViewModel.LastActionResult);
    }

    [Fact]
    public void Dispose_WhenOperationPauseStateChanges_DoesNotUpdateDebugState()
    {
        using var context = CreateContext();
        context.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            CanPause = true
        });
        context.ViewModel.Dispose();

        context.Operations.PauseResumeCommand.Execute(null);

        Assert.False(context.ViewModel.IsDownloadPaused);
    }

    [Fact]
    public async Task InstallationRunningChanged_WhenJourneyForwardsEvent_UpdatesDebugState()
    {
        using var context = CreateContext();
        await context.ViewModel.OpenCommand.ExecuteAsync(null);

        Assert.True(context.ViewModel.IsDownloadRunning);

        context.Backend.IsDownloadRunning = false;

        Assert.False(context.ViewModel.IsDownloadRunning);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugIdle), context.ViewModel.DownloadStatusText);
    }

    [Fact]
    public async Task TestActionToastCommand_RaisesPrimarySuccessAndSecondaryFailureActions()
    {
        using var context = CreateContext();
        ToastNotification? raised = null;
        context.ToastService.ToastRaised += toast => raised = toast;

        context.ViewModel.TestActionToastCommand.Execute(null);

        Assert.NotNull(raised);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugActionToastTitle), raised.Title);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugSimulateSuccess), raised.PrimaryAction!.Label);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugSimulateFailure), raised.SecondaryAction!.Label);
        Assert.True((await raised.PrimaryAction.ExecuteAsync(CancellationToken.None)).IsSuccess);
        var failure = await raised.SecondaryAction.ExecuteAsync(CancellationToken.None);
        Assert.False(failure.IsSuccess);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugActionFailureTitle), failure.Title);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugActionFailureMessage), failure.Message);
    }

    [Fact]
    public async Task ResetSettingsCommand_RequiresConfirmationBeforeResetting()
    {
        using var context = CreateContext();
        var confirmationCount = 0;
        var resetCount = 0;
        context.ViewModel.ResetSettingsConfirmationRequested += () => confirmationCount++;
        context.ViewModel.ResetSettingsRequested += () =>
        {
            resetCount++;
            return Task.CompletedTask;
        };

        context.ViewModel.ResetSettingsCommand.Execute(null);

        Assert.Equal(1, confirmationCount);
        Assert.Equal(0, resetCount);

        await context.ViewModel.ConfirmResetSettingsAsync();

        Assert.Equal(1, resetCount);
    }

    [Fact]
    public async Task RefreshStateCommand_AwaitsSubscribersStrictlyInRegistrationOrder()
    {
        using var context = CreateContext();
        var sequence = new List<string>();
        var firstSubscriberRelease = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.ViewModel.RefreshRequested += async () =>
        {
            sequence.Add("first-start");
            await firstSubscriberRelease.Task;
            sequence.Add("first-end");
        };
        context.ViewModel.RefreshRequested += () =>
        {
            sequence.Add("second");
            return Task.CompletedTask;
        };

        var commandTask = context.ViewModel.RefreshStateCommand.ExecuteAsync(null);
        await Task.Yield();

        Assert.Equal(["first-start"], sequence);
        firstSubscriberRelease.SetResult();
        await commandTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["first-start", "first-end", "second"], sequence);
    }

    [Fact]
    public async Task ConfirmResetSettingsAsync_AwaitsSubscribersStrictlyInRegistrationOrder()
    {
        using var context = CreateContext();
        var sequence = new List<string>();
        var firstSubscriberRelease = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        context.ViewModel.ResetSettingsRequested += async () =>
        {
            sequence.Add("first-start");
            await firstSubscriberRelease.Task;
            sequence.Add("first-end");
        };
        context.ViewModel.ResetSettingsRequested += () =>
        {
            sequence.Add("second");
            return Task.CompletedTask;
        };

        var resetTask = context.ViewModel.ConfirmResetSettingsAsync();
        await Task.Yield();

        Assert.Equal(["first-start"], sequence);
        firstSubscriberRelease.SetResult();
        await resetTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["first-start", "first-end", "second"], sequence);
    }

    [Fact]
    public void SimulateFatalCrash_WhenInvoked_RoutesThroughFatalCrashBoundary()
    {
        using var context = CreateContext();

        context.ViewModel.SimulateFatalCrashCommand.Execute(null);

        var request = Assert.Single(context.FatalCrash.Requests);
        Assert.Equal(CrashOrigin.DebugSimulation, request.Origin);
        Assert.IsType<InvalidOperationException>(request.Exception);
        Assert.Equal("Fatal crash simulated.", context.ViewModel.LastActionResult);
    }

    [Fact]
    public async Task OpenAndCloseCommands_WithBuildIdentity_PopulateSystemInfoAndToggleVisibility()
    {
        var identity = new LauncherBuildIdentity("2.3.4", "abc1234", "2026-12-01 10:00", "Release");
        using var context = CreateContext(buildIdentity: identity);

        await context.ViewModel.OpenCommand.ExecuteAsync(null);

        Assert.True(context.ViewModel.IsVisible);
        Assert.Equal(tempDir.DataRoot.Root, context.ViewModel.DataDirectoryPath);
        Assert.Contains("2.3.4", context.ViewModel.SystemInfoText, StringComparison.Ordinal);
        Assert.Contains("abc1234", context.ViewModel.SystemInfoText, StringComparison.Ordinal);
        Assert.Contains("Release", context.ViewModel.SystemInfoText, StringComparison.Ordinal);
        Assert.NotEmpty(context.ViewModel.SettingsJsonDisplay);

        context.ViewModel.CloseCommand.Execute(null);

        Assert.False(context.ViewModel.IsVisible);
    }

    [Theory]
    [InlineData(LogEventLevel.Verbose, 0)]
    [InlineData(LogEventLevel.Debug, 1)]
    [InlineData(LogEventLevel.Information, 2)]
    [InlineData(LogEventLevel.Warning, 3)]
    [InlineData(LogEventLevel.Error, 4)]
    [InlineData(LogEventLevel.Fatal, 5)]
    public void RefreshLocalizedText_ReflectsCurrentMinimumLogLevel(LogEventLevel level, int expectedIndex)
    {
        using var context = CreateContext();
        context.Logger.SetMinimumLevel(level);

        context.ViewModel.RefreshLocalizedText();

        Assert.Equal(expectedIndex, context.ViewModel.SelectedLogLevelIndex);
        Assert.Equal(context.ViewModel.LogLevelOptions[expectedIndex], context.ViewModel.LogLevelDisplay);
    }

    [Theory]
    [InlineData(0, LogEventLevel.Verbose)]
    [InlineData(1, LogEventLevel.Debug)]
    [InlineData(2, LogEventLevel.Information)]
    [InlineData(3, LogEventLevel.Warning)]
    [InlineData(4, LogEventLevel.Error)]
    [InlineData(5, LogEventLevel.Fatal)]
    public void SelectedLogLevelIndex_WhenValid_UpdatesLoggerMinimumLevelAndDisplay(
        int index,
        LogEventLevel expectedLevel)
    {
        using var context = CreateContext();
        // Default SelectedLogLevelIndex is 0; move away first so selecting index 0 triggers change notification.
        if (index == 0)
        {
            context.ViewModel.SelectedLogLevelIndex = 2;
        }

        context.ViewModel.SelectedLogLevelIndex = index;

        Assert.Equal(expectedLevel, context.Logger.MinimumLevel);
        Assert.Equal(context.ViewModel.LogLevelOptions[index], context.ViewModel.LogLevelDisplay);
        Assert.Contains(context.ViewModel.LogLevelDisplay, context.ViewModel.LastActionResult, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void SelectedLogLevelIndex_WhenOutOfRange_DoesNotChangeMinimumLevel(int outOfRangeIndex)
    {
        using var context = CreateContext();
        context.Logger.SetMinimumLevel(LogEventLevel.Warning);

        context.ViewModel.SelectedLogLevelIndex = outOfRangeIndex;

        Assert.Equal(LogEventLevel.Warning, context.Logger.MinimumLevel);
        Assert.Equal(string.Empty, context.ViewModel.LastActionResult);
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
        string severity,
        LocalizationKeys expectedDisplayKey)
    {
        using var context = CreateContext();

        await context.ViewModel.WriteTestLogCommand.ExecuteAsync(severity);

        var expectedDisplay = context.Localizer.T(expectedDisplayKey);
        Assert.Contains(expectedDisplay, context.ViewModel.LastActionResult, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Info", ToastSeverity.Info, LocalizationKeys.LogLevelInformation)]
    [InlineData("Success", ToastSeverity.Success, LocalizationKeys.ToastSuccess)]
    [InlineData("Warning", ToastSeverity.Warning, LocalizationKeys.LogLevelWarning)]
    [InlineData("Error", ToastSeverity.Error, LocalizationKeys.LogLevelError)]
    public void TestToastCommand_ForKnownSeverity_RaisesMatchingToast(
        string severity,
        ToastSeverity expectedSeverity,
        LocalizationKeys expectedDisplayKey)
    {
        using var context = CreateContext();
        ToastNotification? raised = null;
        context.ToastService.ToastRaised += toast => raised = toast;

        context.ViewModel.TestToastCommand.Execute(severity);

        Assert.NotNull(raised);
        Assert.Equal(expectedSeverity, raised.Severity);
        Assert.Contains(context.Localizer.T(expectedDisplayKey), context.ViewModel.LastActionResult, StringComparison.Ordinal);
    }

    [Fact]
    public void TestToastCommand_ForUnknownSeverity_DoesNotRaiseToastAndReportsRawSeverity()
    {
        using var context = CreateContext();
        ToastNotification? raised = null;
        context.ToastService.ToastRaised += toast => raised = toast;

        context.ViewModel.TestToastCommand.Execute("Custom");

        Assert.Null(raised);
        Assert.Contains("Custom", context.ViewModel.LastActionResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TriggerErrorDialogCommand_RoutesThroughCriticalErrorPipeline()
    {
        using var context = CreateContext();
        CriticalErrorInfo? raised = null;
        context.ErrorHandling.CriticalErrorRequested += info => raised = info;

        await context.ViewModel.TriggerErrorDialogCommand.ExecuteAsync(null);

        Assert.NotNull(raised);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugCriticalErrorTriggered), context.ViewModel.LastActionResult);
    }

    [Fact]
    public async Task SimulateHandledErrorCommand_RoutesThroughHandledErrorPipelineWithToast()
    {
        using var context = CreateContext();
        ToastNotification? raised = null;
        context.ToastService.ToastRaised += toast => raised = toast;

        await context.ViewModel.SimulateHandledErrorCommand.ExecuteAsync(null);

        Assert.NotNull(raised);
        Assert.Equal(ToastSeverity.Error, raised.Severity);
        Assert.Equal(context.Localizer.T(LocalizationKeys.DebugHandledErrorSimulated), context.ViewModel.LastActionResult);
    }

    [Fact]
    public void TogglePauseResume_WhenCannotPause_DoesNothingAndWhenResumedReportsResumed()
    {
        using var context = CreateContext();

        context.ViewModel.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(string.Empty, context.ViewModel.LastActionResult);

        context.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            CanPause = true
        });
        context.ViewModel.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(context.Localizer.T(LocalizationKeys.PauseRequested), context.ViewModel.LastActionResult);

        context.ViewModel.TogglePauseResumeCommand.Execute(null);
        Assert.Equal(context.Localizer.T(LocalizationKeys.ResumeRequested), context.ViewModel.LastActionResult);
    }

    [Fact]
    public void StopDownloadCommand_OnlyRequestsStopWhileDownloadIsRunning()
    {
        using var context = CreateContext();
        context.Backend.IsDownloadRunning = false;

        context.ViewModel.StopDownloadCommand.Execute(null);
        Assert.Equal(string.Empty, context.ViewModel.LastActionResult);

        context.Backend.IsDownloadRunning = true;
        context.ViewModel.StopDownloadCommand.Execute(null);
        Assert.Equal(context.Localizer.T(LocalizationKeys.StopRequested), context.ViewModel.LastActionResult);
    }

    [Fact]
    public void Dispose_WhenCalledRepeatedly_IsIdempotent()
    {
        using var context = CreateContext();

        context.ViewModel.Dispose();
        context.ViewModel.Dispose();
    }

    [Fact]
    public async Task OpenCommand_WhenSettingsReadFails_ShowsFormattedFailureMessage()
    {
        using var context = CreateContext(settingsService: new ThrowingSettingsService("disk read error"));

        await context.ViewModel.OpenCommand.ExecuteAsync(null);

        Assert.Contains("disk read error", context.ViewModel.SettingsJsonDisplay, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResetSettingsAndConfirm_WithoutSubscribers_AreSafeNoOps()
    {
        using var context = CreateContext();

        context.ViewModel.ResetSettingsCommand.Execute(null);
        await context.ViewModel.ConfirmResetSettingsAsync();

        Assert.Equal(string.Empty, context.ViewModel.LastActionResult);
    }

    [Fact]
    public void TestToastCommand_WhenFormatTemplateIsMalformed_FallsBackToRawTemplate()
    {
        var customLocalizer = new LocalizationService(new LocalizationTestSource(
            new Dictionary<string, Dictionary<string, string>>
            {
                [LauncherLanguages.English] = new(StringComparer.Ordinal)
                {
                    ["debugToastShown"] = "{0",
                    ["debugTestToastMessage"] = "msg {0} {1}"
                }
            }));
        using var context = CreateContext(localizer: customLocalizer);

        context.ViewModel.TestToastCommand.Execute("Custom");

        Assert.Equal("{0", context.ViewModel.LastActionResult);
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }

    private TestContext CreateContext(
        string language = LauncherLanguages.English,
        LauncherBuildIdentity? buildIdentity = null,
        ILauncherSettingsService? settingsService = null,
        LocalizationService? localizer = null)
    {
        localizer ??= new LocalizationService();
        localizer.SetLanguage(language);
        var toastService = new ToastService();
        var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            localizer,
            toastService,
            new PresentationEnvironment { GetLocalNow = static () => LauncherTestGraph.DefaultLocalNow });
        var diagnostics = new LocalDiagnostics();
        var dialogs = new DialogsViewModel(LauncherProfiles.Cafe, 
            localizer,
            new NoticeStateService( TestDataRoot.ForDirectory(Path.Combine(tempDir, "notices.json")) ),
            new SetupWizardViewModel(
                localizer,
                new GameInstallationPath(LauncherProfiles.BlueArchiveJapan),
                new LocalInstallationStateStore(LauncherProfiles.BlueArchiveJapan),
                diagnostics, new StubFilePickerService()),
            diagnostics);
        var backend = new StubGameOperationExecutor { IsDownloadRunning = true };
        var errorHandling = new ErrorHandlingService(localizer, diagnostics, toastService);
        var operations = new GameOperationsViewModel(
            backend,
            new TestGameShortcutService(),
            new FakeGameSessionMonitor(),
            localizer,
            toastService,
            diagnostics,
            shell,
            dialogs,
            errorHandling,
            _ => Task.CompletedTask);
        var logger = new UnifiedLogger(Path.Combine(tempDir, "logs"));
        var fatalCrash = new StubFatalCrashService();
        var viewModel = new DebugViewModel( tempDir.DataRoot ,
            toastService,
            logger,
            errorHandling,
            fatalCrash,
            settingsService ?? new LauncherSettingsService(tempDir.DataRoot),
            operations,
            shell,
            buildIdentity);
        return new TestContext(viewModel, operations, backend, logger, toastService, localizer, fatalCrash, errorHandling);
    }

    private sealed class ThrowingSettingsService(string message) : ILauncherSettingsService
    {
        public Task<LauncherSettings> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<LauncherSettings>(new IOException(message));
    }

    private sealed record TestContext(
        DebugViewModel ViewModel,
        GameOperationsViewModel Operations,
        StubGameOperationExecutor Backend,
        UnifiedLogger Logger,
        ToastService ToastService,
        LocalizationService Localizer,
        StubFatalCrashService FatalCrash,
        ErrorHandlingService ErrorHandling) : IDisposable
    {
        public void Dispose()
        {
            Logger.Dispose();
        }
    }
}
