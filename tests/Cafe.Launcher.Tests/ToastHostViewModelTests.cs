using System.Collections.Concurrent;
using System.Collections.Specialized;
using Cafe.Launcher.Composition;
using Cafe.Launcher.Core.Services.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class ToastHostViewModelTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private readonly object invokeGate = new();
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task ToastRaised_WithAction_DoesNotStartCountdown()
    {
        var delayCalls = 0;
        await using var h = CreateHarness((_, _) => { delayCalls++; return Task.CompletedTask; });
        var toast = await h.ShowSingleAsync(CreateActionOptions());

        Assert.True(toast.HasActions);
        Assert.Equal(0, delayCalls);
    }

    [Fact]
    public async Task ToastRaised_WithFiniteDuration_ExpiresAfterDuration()
    {
        await using var h = CreateControlledHarness(out var delays);
        await h.ShowSingleAsync(Brief());
        await delays.ReleaseNextAsync();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task DismissToast_WhileDurationIsPending_CancelsPendingDelay()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());

        await h.DismissAsync(toast.Id);
        await delays.ReleaseNextAsync();
        await h.WaitEmptyAsync();

        Assert.Equal(1, delays.RequestCount);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenSuccessful_ExecutesOnceAndDismisses()
    {
        var (calls, release) = (0, Tcs<ToastActionResult>());
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(async _ => { calls++; return await release.Task; }));

        var (first, duplicate) = (h.RunPrimaryAsync(toast.Id), h.RunPrimaryAsync(toast.Id));
        await WaitUntilAsync(() => toast.IsActionExecuting);
        release.SetResult(ToastActionResult.Success());
        await Task.WhenAll(first, duplicate);

        Assert.Equal(1, calls);
        Assert.Empty(h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenFailure_ReturnsToastToInteractiveErrorState()
    {
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(
            _ => Task.FromResult(ToastActionResult.Failure("Still offline", "Retry failed"))));

        await h.RunPrimaryAsync(toast.Id);

        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Equal("Retry failed", toast.Title);
        Assert.Equal("Still offline", toast.Message);
        Assert.False(toast.IsActionExecuting);
        Assert.Contains(toast, h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task ExecuteSecondaryToastAction_WhenUnexpectedException_UsesLocalizedFallback()
    {
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(secondary: _ => throw new InvalidOperationException("secret detail")));

        await h.RunSecondaryAsync(toast.Id);

        Assert.Equal(h.Localizer.T(LocalizationKeys.ToastActionFailedTitle), toast.Title);
        Assert.Equal(h.Localizer.T(LocalizationKeys.ToastActionFailedMessage), toast.Message);
        Assert.DoesNotContain("secret detail", toast.Message, StringComparison.Ordinal);
        Assert.False(toast.IsActionExecuting);
    }

    [Fact]
    public async Task ToastRaised_WhenNotificationsAreEnabled_AddsThenExpiresToast()
    {
        var delay = Tcs();
        await using var h = CreateHarness((_, ct) => delay.Task.WaitAsync(ct));
        var toast = await h.ShowSingleAsync(() => h.ToastService.ShowSuccess("saved"));

        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.NotEmpty(toast.SeverityLabel);

        delay.TrySetResult();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task ToastRaised_AddsToastWithoutNotificationPreference()
    {
        var delay = Tcs();
        await using var h = CreateHarness((_, ct) => delay.Task.WaitAsync(ct));

        var toast = await h.ShowSingleAsync("shown");
        Assert.Equal("shown", toast.Message);

        delay.TrySetResult();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task DismissToastCommand_WithFullMotion_MarksExitingBeforeRemovingToast()
    {
        var (displayDelay, exitDelay) = (Tcs(), Tcs());
        await using var h = CreateHarness(SplitDelay(displayDelay, exitDelay), reduceMotion: false);
        var toast = await h.ShowSingleAsync(() => h.ToastService.ShowWarning("warning"));

        var dismissTask = h.DismissAsync(toast.Id);
        await WaitUntilAsync(() => toast.IsExiting);
        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.Vm.ActiveToasts);

        exitDelay.TrySetResult();
        await dismissTask.WaitAsync(Wait);
        Assert.Empty(h.Vm.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task DismissToastCommand_WithReducedMotion_RemovesImmediatelyWithoutExitDelay()
    {
        var (displayDelay, exitDelayCalls) = (Tcs(), 0);
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, _ => { Interlocked.Increment(ref exitDelayCalls); return Task.CompletedTask; }),
            reduceMotion: true);
        var toast = await h.ShowSingleAsync("reduced");

        await h.DismissAsync(toast.Id);

        Assert.Empty(h.Vm.ActiveToasts);
        Assert.False(toast.IsExiting);
        Assert.Equal(0, exitDelayCalls);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task ToastRaised_WhenDisplayDurationEnds_UsesAnimatedExitPath()
    {
        var (displayDelay, exitDelay) = (Tcs(), Tcs());
        await using var h = CreateHarness(SplitDelay(displayDelay, exitDelay), reduceMotion: false);
        var toast = await h.ShowSingleAsync("automatic");

        displayDelay.TrySetResult();
        await WaitUntilAsync(() => toast.IsExiting);
        Assert.Contains(toast, h.Vm.ActiveToasts);

        exitDelay.TrySetResult();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task ToastExit_WhenAutomaticAndManualRequestsOverlap_WaitsAndRemovesOnce()
    {
        var (displayDelay, exitDelay, exitDelayCalls, removeCount) = (Tcs(), Tcs(), 0, 0);
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, ct => { Interlocked.Increment(ref exitDelayCalls); return exitDelay.Task.WaitAsync(ct); }),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync(() => h.ToastService.Show("overlap", ToastSeverity.Info, ToastDuration.Brief));
        h.Vm.ActiveToasts.CollectionChanged += (_, args) => { if (args.Action == NotifyCollectionChangedAction.Remove) Interlocked.Increment(ref removeCount); };

        displayDelay.TrySetResult();
        await WaitUntilAsync(() => Volatile.Read(ref exitDelayCalls) > 0);
        Assert.True(toast.IsExiting);
        var dismissTask = h.DismissAsync(toast.Id);
        Assert.Equal(1, exitDelayCalls);
        Assert.False(dismissTask.IsCompleted);

        exitDelay.TrySetResult();
        await dismissTask.WaitAsync(Wait);
        await h.WaitEmptyAsync();
        Assert.Equal(1, removeCount);
        Assert.Equal(1, exitDelayCalls);
    }

    [Fact]
    public async Task DismissToastCommand_WhenAnotherToastIsExiting_StartsIndependentExit()
    {
        var (displayDelay, exitDelay) = (Tcs(), Tcs());
        await using var h = CreateHarness(SplitDelay(displayDelay, exitDelay), reduceMotion: false);
        h.ToastService.Show("first");
        h.ToastService.Show("second");
        await WaitUntilAsync(() => h.Vm.ActiveToasts.Count == 2);
        var (firstToast, secondToast) = (h.Vm.ActiveToasts[0], h.Vm.ActiveToasts[1]);

        var firstDismissTask = h.DismissAsync(firstToast.Id);
        Assert.True(firstToast.IsExiting);
        Assert.True(h.Vm.DismissToastCommand.CanExecute(secondToast.Id));

        var secondDismissTask = h.DismissAsync(secondToast.Id);
        Assert.True(secondToast.IsExiting);

        exitDelay.TrySetResult();
        await Task.WhenAll(firstDismissTask, secondDismissTask);
        Assert.Empty(h.Vm.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task ShowToastAsync_WhenNewNotificationArrives_InsertsNewestToastFirst()
    {
        var displayDelay = Tcs();
        await using var h = CreateHarness((_, ct) => displayDelay.Task.WaitAsync(ct));
        var firstToast = await h.ShowSingleAsync("first");

        h.ToastService.Show("second");
        await WaitUntilAsync(() => h.Vm.ActiveToasts.Count == 2);

        Assert.Equal("second", h.Vm.ActiveToasts[0].Message);
        Assert.Same(firstToast, h.Vm.ActiveToasts[1]);
    }

    [Fact]
    public async Task Dispose_WhileExitDelayIsPending_CancelsObservedCommandTask()
    {
        var (displayDelay, exitDelayStarted) = (Tcs(), Tcs());
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, async ct => { exitDelayStarted.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, ct); }),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync("dispose");

        var dismissTask = h.DismissAsync(toast.Id);
        await exitDelayStarted.Task.WaitAsync(Wait);
        h.Vm.Dispose();
        await dismissTask.WaitAsync(Wait);

        Assert.True(dismissTask.IsCompletedSuccessfully);
        Assert.Empty(h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task DismissToastCommand_WhenExitDelayHasUnrelatedCancellation_PropagatesCancellation()
    {
        var displayDelay = Tcs();
        using var unrelatedCts = new CancellationTokenSource();
        unrelatedCts.Cancel();
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, _ => Task.FromCanceled(unrelatedCts.Token)),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync("unrelated-cancellation");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.DismissAsync(toast.Id));

        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.Vm.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DismissToastCommand_WhenNonLifetimeCancellationRacesWithDispose_PropagatesCancellation(
        bool useDefaultCancellationToken)
    {
        var (displayDelay, exitDelayStarted, releaseCancel) = (Tcs(), Tcs(), Tcs());
        using var unrelatedCts = new CancellationTokenSource();
        unrelatedCts.Cancel();
        var unrelatedToken = useDefaultCancellationToken ? CancellationToken.None : unrelatedCts.Token;
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, async _ =>
            {
                exitDelayStarted.TrySetResult();
                await releaseCancel.Task;
                throw new OperationCanceledException(unrelatedToken);
            }),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync("racing-cancellation");

        var dismissTask = h.DismissAsync(toast.Id);
        await exitDelayStarted.Task.WaitAsync(Wait);
        h.Vm.Dispose();
        releaseCancel.TrySetResult();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dismissTask);
        Assert.Equal(unrelatedToken, exception.CancellationToken);
        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task ToastPointerOver_WhileDisplayCountdownIsPending_SuspendsItUntilThePointerLeaves()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());

        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => delays.CancellationCount == 1);
        Assert.True(h.Vm.IsCountdownSuspended(toast.Id));
        Assert.Equal(1, delays.RequestCount);
        Assert.Contains(toast, h.Vm.ActiveToasts);

        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: false);
        await WaitUntilAsync(() => delays.RequestCount == 2);
        Assert.False(h.Vm.IsCountdownSuspended(toast.Id));
        Assert.Equal(ToastDurations.Resolve(ToastDuration.Brief), delays.RequestedDurations[1]);
        Assert.Contains(toast, h.Vm.ActiveToasts);

        delays.ReleaseAll();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task ToastPointerOver_AfterEachPointerLeave_RestartsTheFullDisplayDuration()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());

        for (var visit = 0; visit < 2; visit++)
        {
            h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
            await WaitUntilAsync(() => delays.CancellationCount == visit + 1);
            h.Vm.SetToastPointerOver(toast.Id, isPointerOver: false);
            await WaitUntilAsync(() => delays.RequestCount == visit + 2);
        }

        var brief = ToastDurations.Resolve(ToastDuration.Brief);
        Assert.Equal([brief, brief, brief], delays.RequestedDurations);
        delays.ReleaseAll();
        await h.WaitEmptyAsync();
    }

    [Fact]
    public async Task RepeatedPointerPauseResumeAndClose_DetachEveryInterruptionSource()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());

        for (var round = 1; round <= 5; round++)
        {
            h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
            await WaitUntilAsync(() => delays.CancellationCount == round);
            Assert.True(h.Vm.IsCountdownSuspended(toast.Id));

            h.Vm.SetToastPointerOver(toast.Id, isPointerOver: false);
            await WaitUntilAsync(() => delays.RequestCount == round + 1);
            Assert.False(h.Vm.IsCountdownSuspended(toast.Id));
            await TestWait.UntilAsync(
                () => h.Vm.HasCountdownInterruption(toast.Id),
                TimeSpan.FromSeconds(2),
                "Next countdown attempt did not install its interruption source.");
        }

        await h.DismissAsync(toast.Id);
        await WaitUntilAsync(() => !h.Vm.HasCountdownInterruption(toast.Id));
        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: false);
        Assert.Empty(h.Vm.ActiveToasts);
        Assert.Equal(6, delays.RequestCount);
    }

    [Fact]
    public async Task DismissToast_WhilePointerRestsOnIt_EndsTheSuspendedCountdown()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());
        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => delays.CancellationCount == 1);

        await h.DismissAsync(toast.Id);
        Assert.Empty(h.Vm.ActiveToasts);
        Assert.False(h.Vm.IsCountdownSuspended(toast.Id));

        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: false);
        await TestWait.HoldsForAsync(TimeSpan.FromMilliseconds(250), () => delays.RequestCount == 1,
            "The disappeared toast's countdown was re-counted");
    }

    [Fact]
    public async Task DismissToast_WhileCountdownIsParkedOnThePointer_WakesTheParkedWait()
    {
        await using var h = CreateControlledHarness(out _);
        var toast = await h.ShowSingleAsync(Brief());
        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => h.Vm.IsCountdownAwaitingResume(toast.Id));
        var parked = h.Vm.PendingCountdownTask(toast.Id);
        Assert.NotNull(parked);

        await h.DismissAsync(toast.Id);
        await parked!.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task DismissToast_WhileDisplayDelayIsInFlight_CancelsTheInFlightWait()
    {
        await using var h = CreateControlledHarness(out var delays);
        var toast = await h.ShowSingleAsync(Brief());
        await WaitUntilAsync(() => delays.RequestCount == 1);

        await h.DismissAsync(toast.Id);
        await WaitUntilAsync(() => delays.CancellationCount == 1);
        Assert.Equal(1, delays.RequestCount);
    }

    [Fact]
    public async Task ToastPointerOver_OnToastWithoutDisplayCountdown_IsIgnored()
    {
        var delayCalls = 0;
        await using var h = CreateHarness((_, _) => { delayCalls++; return Task.CompletedTask; });
        var toast = await h.ShowSingleAsync(CreateActionOptions());

        h.Vm.SetToastPointerOver(toast.Id, isPointerOver: true);
        h.Vm.SetToastPointerOver("missing-toast", isPointerOver: true);

        Assert.False(h.Vm.IsCountdownSuspended(toast.Id));
        Assert.Equal(0, delayCalls);
        Assert.Contains(toast, h.Vm.ActiveToasts);
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromToastService()
    {
        await using var h = CreateControlledHarness(out var delays);
        h.Vm.Dispose();

        h.ToastService.Show("after-dispose");
        await TestWait.HoldsForAsync(TimeSpan.FromMilliseconds(250),
            () => h.Vm.ActiveToasts.Count == 0 && delays.RequestCount == 0,
            "A disposed toast host still registered the shown toast");

        Assert.Empty(h.Vm.ActiveToasts);
        Assert.Equal(0, delays.RequestCount);
    }

    [Fact]
    public async Task DismissToast_WhileActionIsExecuting_CancelsActionAndExitsQuietly()
    {
        var (diagnostics, actionStarted, tokenCancelled) = (new RecordingDiagnostics(), Tcs(), false);
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(CreateActionOptions(BlockingAction(actionStarted, () => tokenCancelled = true)));

        var actionTask = h.RunPrimaryAsync(toast.Id);
        await actionStarted.Task.WaitAsync(Wait);
        await h.DismissAsync(toast.Id);
        await actionTask.WaitAsync(Wait);

        Assert.True(tokenCancelled);
        Assert.Empty(h.Vm.ActiveToasts);
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenActionTimesOut_CancelsAndExitsQuietly()
    {
        var (diagnostics, timedOut) = (new RecordingDiagnostics(), false);
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(new ToastOptions
        {
            Title = "Timeout",
            Message = "Slow action",
            PrimaryAction = new ToastAction("Run", BlockingAction(onCancelled: () => timedOut = true), Timeout: TimeSpan.FromMilliseconds(30))
        });

        await h.RunPrimaryAsync(toast.Id);

        Assert.True(timedOut);
        Assert.Empty(h.Vm.ActiveToasts);
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenHostDisposesMidExecution_AbortsWithoutLoggingError()
    {
        var (diagnostics, actionStarted) = (new RecordingDiagnostics(), Tcs());
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(CreateActionOptions(BlockingAction(actionStarted)));

        var actionTask = h.RunPrimaryAsync(toast.Id);
        await actionStarted.Task.WaitAsync(Wait);
        h.Vm.Dispose();
        await actionTask.WaitAsync(Wait);

        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public async Task ExecuteAndDismissCommands_ForMissingToastMissingActionOrDisposedHost_AreSafeNoOps()
    {
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(new ToastOptions
        {
            Title = "Primary only",
            Message = "No secondary",
            PrimaryAction = new ToastAction("Ok", _ => Task.FromResult(ToastActionResult.Success()))
        });

        Assert.False(h.Vm.IsCountdownAwaitingResume("missing"));
        Assert.Null(h.Vm.PendingCountdownTask("missing"));
        await h.RunSecondaryAsync(toast.Id);
        await h.RunPrimaryAsync("missing");
        await h.DismissAsync("missing");
        Assert.Contains(toast, h.Vm.ActiveToasts);
        Assert.False(toast.IsActionExecuting);

        h.Vm.Dispose();
        await h.DismissAsync(toast.Id);
        await h.RunPrimaryAsync(toast.Id);
    }

    [Fact]
    public async Task ShowToast_WhenDelayThrowsUnexpectedException_LogsWarning()
    {
        var diagnostics = new RecordingDiagnostics();
        await using var h = CreateHarness(
            static (_, _) => Task.FromException(new InvalidOperationException("timer fault")),
            diagnostics: diagnostics);

        h.ToastService.Show("broken-delay");
        await WaitUntilAsync(() => diagnostics.Warnings.Count == 1);

        Assert.Contains("timer fault", Assert.Single(diagnostics.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowToast_WhenMessageIsWhitespaceOrDisposedBeforeInsertion_DoesNotInsertToast()
    {
        var (uiGate, uiEntered, delayCalls) = (Tcs(), Tcs(), 0);
        await using var h = CreateHarness(
            (_, _) => { Interlocked.Increment(ref delayCalls); return Task.CompletedTask; },
            invokeUi: async action => { uiEntered.TrySetResult(); await uiGate.Task; await InvokeSerially(action); });

        h.ToastService.Show("   ");
        Assert.False(uiEntered.Task.IsCompleted);

        h.ToastService.Show("racing-dispose");
        await uiEntered.Task.WaitAsync(Wait);
        h.Vm.Dispose();
        uiGate.TrySetResult();

        await TestWait.HoldsForAsync(TimeSpan.FromMilliseconds(100),
            () => h.Vm.ActiveToasts.Count == 0 && delayCalls == 0,
            "Disposed toast host inserted a toast or started a countdown.");
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenToastAlreadyDismissedBeforeFailureReturns_DoesNotMutateOrReadd()
    {
        var (actionStarted, releaseFailure) = (Tcs(), Tcs<ToastActionResult>());
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(async _ =>
        {
            actionStarted.TrySetResult();
            return await releaseFailure.Task;
        }));

        var actionTask = h.RunPrimaryAsync(toast.Id);
        await actionStarted.Task.WaitAsync(Wait);
        await h.DismissAsync(toast.Id);
        releaseFailure.TrySetResult(ToastActionResult.Failure("late failure", "Late"));
        await actionTask.WaitAsync(Wait);

        Assert.Empty(h.Vm.ActiveToasts);
        Assert.NotEqual("late failure", toast.Message);
    }

    [Fact]
    public async Task DismissToastCommand_WhenExitDelayThrowsUnexpectedException_PropagatesException()
    {
        var displayDelay = Tcs();
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, _ => Task.FromException(new InvalidOperationException("exit fault"))),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync("exit-error");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.DismissAsync(toast.Id));
        Assert.Equal("exit fault", ex.Message);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task ToastExit_WhenHostDisposesWhileSecondaryWaiterAwaitsExit_SecondaryCompletesCleanly()
    {
        var (displayDelay, exitStarted, releaseExit) = (Tcs(), Tcs(), Tcs());
        await using var h = CreateHarness(
            OnExitDelay(displayDelay, async _ => { exitStarted.TrySetResult(); await releaseExit.Task; }),
            reduceMotion: false);
        var toast = await h.ShowSingleAsync("overlap-dispose");

        var primaryDismiss = h.DismissAsync(toast.Id);
        await exitStarted.Task.WaitAsync(Wait);
        var secondaryDismiss = h.DismissAsync(toast.Id);
        Assert.False(secondaryDismiss.IsCompleted);

        h.Vm.Dispose();
        await secondaryDismiss.WaitAsync(Wait);
        releaseExit.TrySetResult();
        await primaryDismiss.WaitAsync(Wait);
        Assert.Empty(h.Vm.ActiveToasts);
    }

    private ToastHarness CreateControlledHarness(out ControlledDelay delays)
    {
        delays = new ControlledDelay();
        return CreateHarness(delays.WaitAsync);
    }

    private ToastHarness CreateHarness(
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ILauncherDiagnostics? diagnostics = null,
        Func<Action, Task>? invokeUi = null,
        bool? reduceMotion = null)
    {
        var services = new ServiceCollection();
        services.AddLauncherServices();
        services.AddSingleton(_ => new UnifiedLogger(Path.Combine(tempDir, "logs")));
        var provider = services.BuildServiceProvider();
        var toastService = provider.GetRequiredService<ToastService>();
        var localizer = provider.GetRequiredService<LocalizationService>();
        var vm = new ToastHostViewModel(
            toastService, localizer, diagnostics ?? new LocalDiagnostics(),
            invokeUi ?? InvokeSerially, delay ?? (static (_, _) => Task.CompletedTask));
        if (reduceMotion.HasValue)
        {
            vm.ApplyMotionPreference(reduceMotion.Value);
        }

        return new ToastHarness(provider, toastService, localizer, vm);
    }

    private static TaskCompletionSource Tcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> Tcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static ToastOptions Brief(string message = "saved") => new() { Message = message, Duration = ToastDuration.Brief };

    private static Func<TimeSpan, CancellationToken, Task> OnExitDelay(
        TaskCompletionSource displayDelay, Func<CancellationToken, Task> onExit) =>
        (delay, ct) => delay == AnimationTimings.ExitAnimationDuration ? onExit(ct) : displayDelay.Task.WaitAsync(ct);

    private static Func<TimeSpan, CancellationToken, Task> SplitDelay(
        TaskCompletionSource displayDelay, TaskCompletionSource exitDelay) =>
        OnExitDelay(displayDelay, ct => exitDelay.Task.WaitAsync(ct));

    private static Func<CancellationToken, Task<ToastActionResult>> BlockingAction(
        TaskCompletionSource? started = null, Action? onCancelled = null) =>
        async ct =>
        {
            started?.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return ToastActionResult.Success();
            }
            catch (OperationCanceledException)
            {
                onCancelled?.Invoke();
                throw;
            }
        };

    private static ToastOptions CreateActionOptions(
        Func<CancellationToken, Task<ToastActionResult>>? primary = null,
        Func<CancellationToken, Task<ToastActionResult>>? secondary = null,
        ToastDuration duration = ToastDuration.Brief) =>
        new()
        {
            Title = "Action",
            Message = "Choose",
            Duration = duration,
            PrimaryAction = new ToastAction("Primary", primary ?? (_ => Task.FromResult(ToastActionResult.Success()))),
            SecondaryAction = new ToastAction("Secondary", secondary ?? (_ => Task.FromResult(ToastActionResult.Success())))
        };

    private Task InvokeSerially(Action action)
    {
        lock (invokeGate) { action(); }
        return Task.CompletedTask;
    }

    private static Task WaitUntilAsync(Func<bool> condition) =>
        TestWait.UntilAsync(condition, TimeSpan.FromSeconds(2), "Toast state did not settle.");

    private sealed class ToastHarness(
        ServiceProvider provider, ToastService toastService, LocalizationService localizer, ToastHostViewModel vm)
        : IAsyncDisposable
    {
        public ToastService ToastService { get; } = toastService;
        public LocalizationService Localizer { get; } = localizer;
        public ToastHostViewModel Vm { get; } = vm;

        public Task DismissAsync(string id) => Vm.DismissToastCommand.ExecuteAsync(id);
        public Task RunPrimaryAsync(string id) => Vm.ExecutePrimaryToastActionCommand.ExecuteAsync(id);
        public Task RunSecondaryAsync(string id) => Vm.ExecuteSecondaryToastActionCommand.ExecuteAsync(id);
        public Task WaitEmptyAsync() => WaitUntilAsync(() => Vm.ActiveToasts.Count == 0);
        public Task<ToastNotification> ShowSingleAsync(string message) => ShowSingleAsync(() => ToastService.Show(message));
        public Task<ToastNotification> ShowSingleAsync(ToastOptions options) => ShowSingleAsync(() => ToastService.Show(options));

        public async Task<ToastNotification> ShowSingleAsync(Action show)
        {
            show();
            await WaitUntilAsync(() => Vm.ActiveToasts.Count == 1);
            return Assert.Single(Vm.ActiveToasts);
        }

        public ValueTask DisposeAsync() { Vm.Dispose(); return provider.DisposeAsync(); }
    }

    private sealed class ControlledDelay
    {
        private readonly ConcurrentQueue<TaskCompletionSource> requests = new();
        private readonly ConcurrentQueue<TimeSpan> requestedDurations = new();
        private readonly SemaphoreSlim requestAvailable = new(0);
        private int requestCount;
        private int cancellationCount;

        public int RequestCount => Volatile.Read(ref requestCount);
        public IReadOnlyList<TimeSpan> RequestedDurations => requestedDurations.ToArray();
        public int CancellationCount => Volatile.Read(ref cancellationCount);

        public async Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            requestedDurations.Enqueue(duration);
            var request = Tcs();
            requests.Enqueue(request);
            Interlocked.Increment(ref requestCount);
            requestAvailable.Release();
            try { await request.Task.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { Interlocked.Increment(ref cancellationCount); throw; }
        }

        public async Task ReleaseNextAsync()
        {
            await requestAvailable.WaitAsync();
            if (!requests.TryDequeue(out var request))
            {
                throw new InvalidOperationException("A recorded delay request could not be dequeued.");
            }
            request.TrySetResult();
        }

        public void ReleaseAll()
        {
            while (requests.TryDequeue(out var request)) { request.TrySetResult(); }
        }
    }

    public void Dispose() => tempDir.Dispose();
}
