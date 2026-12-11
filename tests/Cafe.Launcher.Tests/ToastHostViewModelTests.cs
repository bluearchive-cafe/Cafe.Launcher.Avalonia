using System.Collections.Concurrent;
using System.Collections.Specialized;
using Cafe.Launcher.Composition;
using Cafe.Launcher.Core.Services.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class ToastHostViewModelTests : IDisposable
{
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
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        await delays.ReleaseNextAsync();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task DismissToast_WhileDurationIsPending_CancelsPendingDelay()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await delays.ReleaseNextAsync();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);

        Assert.Equal(1, delays.RequestCount);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenSuccessful_ExecutesOnceAndDismisses()
    {
        var calls = 0;
        var release = Tcs<ToastActionResult>();
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(async _ =>
        {
            calls++;
            return await release.Task;
        }));

        var first = h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
        var duplicate = h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
        await WaitUntilAsync(() => toast.IsActionExecuting);
        release.SetResult(ToastActionResult.Success());
        await Task.WhenAll(first, duplicate);

        Assert.Equal(1, calls);
        Assert.Empty(h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenFailure_ReturnsToastToInteractiveErrorState()
    {
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(_ => Task.FromResult(
            ToastActionResult.Failure("Still offline", "Retry failed"))));

        await h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);

        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Equal("Retry failed", toast.Title);
        Assert.Equal("Still offline", toast.Message);
        Assert.False(toast.IsActionExecuting);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task ExecuteSecondaryToastAction_WhenUnexpectedException_UsesLocalizedFallback()
    {
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(
            secondary: _ => throw new InvalidOperationException("secret detail")));

        await h.ViewModel.ExecuteSecondaryToastActionCommand.ExecuteAsync(toast.Id);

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

        h.ToastService.ShowSuccess("saved");
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 1);

        Assert.Equal(ToastSeverity.Success, h.ViewModel.ActiveToasts[0].Severity);
        Assert.NotEmpty(h.ViewModel.ActiveToasts[0].SeverityLabel);

        delay.TrySetResult();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task ToastRaised_AddsToastWithoutNotificationPreference()
    {
        var delay = Tcs();
        await using var h = CreateHarness((_, ct) => delay.Task.WaitAsync(ct));

        var toast = await h.ShowSingleAsync("shown");
        Assert.Equal("shown", toast.Message);

        delay.TrySetResult();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task DismissToastCommand_WithFullMotion_MarksExitingBeforeRemovingToast()
    {
        var (displayDelay, exitDelay) = (Tcs(), Tcs());
        await using var h = CreateHarness(SplitDelay(displayDelay, exitDelay), reduceMotion: false);
        h.ToastService.ShowWarning("warning");
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 1);
        var toast = h.ViewModel.ActiveToasts[0];

        var dismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await WaitUntilAsync(() => toast.IsExiting);

        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);

        exitDelay.TrySetResult();
        await dismissTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(h.ViewModel.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task DismissToastCommand_WithReducedMotion_RemovesImmediatelyWithoutExitDelay()
    {
        var displayDelay = Tcs();
        var exitDelayCalls = 0;
        await using var h = CreateHarness((delay, ct) =>
        {
            if (delay == AnimationTimings.ExitAnimationDuration)
            {
                Interlocked.Increment(ref exitDelayCalls);
                return Task.CompletedTask;
            }

            return displayDelay.Task.WaitAsync(ct);
        }, reduceMotion: true);

        var toast = await h.ShowSingleAsync("reduced");
        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);

        Assert.Empty(h.ViewModel.ActiveToasts);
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

        Assert.Contains(toast, h.ViewModel.ActiveToasts);

        exitDelay.TrySetResult();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task ToastExit_WhenAutomaticAndManualRequestsOverlap_WaitsAndRemovesOnce()
    {
        var (displayDelay, exitDelay) = (Tcs(), Tcs());
        var exitDelayCalls = 0;
        await using var h = CreateHarness((delay, ct) =>
        {
            if (delay != AnimationTimings.ExitAnimationDuration)
            {
                return displayDelay.Task.WaitAsync(ct);
            }

            Interlocked.Increment(ref exitDelayCalls);
            return exitDelay.Task.WaitAsync(ct);
        }, reduceMotion: false);

        h.ToastService.Show("overlap", ToastSeverity.Info, ToastDuration.Brief);
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 1);
        var toast = h.ViewModel.ActiveToasts[0];
        var removeCount = 0;
        h.ViewModel.ActiveToasts.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Remove)
            {
                Interlocked.Increment(ref removeCount);
            }
        };

        displayDelay.TrySetResult();
        await WaitUntilAsync(() => toast.IsExiting);
        var dismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);

        Assert.Equal(1, exitDelayCalls);
        Assert.False(dismissTask.IsCompleted);

        exitDelay.TrySetResult();
        await dismissTask.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);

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
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 2);
        var (firstToast, secondToast) = (h.ViewModel.ActiveToasts[0], h.ViewModel.ActiveToasts[1]);

        var firstDismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(firstToast.Id);
        Assert.True(firstToast.IsExiting);
        Assert.True(h.ViewModel.DismissToastCommand.CanExecute(secondToast.Id));

        var secondDismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(secondToast.Id);
        Assert.True(secondToast.IsExiting);

        exitDelay.TrySetResult();
        await Task.WhenAll(firstDismissTask, secondDismissTask);

        Assert.Empty(h.ViewModel.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task ShowToastAsync_WhenNewNotificationArrives_InsertsNewestToastFirst()
    {
        var displayDelay = Tcs();
        await using var h = CreateHarness((_, ct) => displayDelay.Task.WaitAsync(ct));

        var firstToast = await h.ShowSingleAsync("first");
        h.ToastService.Show("second");
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 2);

        Assert.Equal("second", h.ViewModel.ActiveToasts[0].Message);
        Assert.Same(firstToast, h.ViewModel.ActiveToasts[1]);
    }

    [Fact]
    public async Task Dispose_WhileExitDelayIsPending_CancelsObservedCommandTask()
    {
        var (displayDelay, exitDelayStarted) = (Tcs(), Tcs());
        await using var h = CreateHarness(async (delay, ct) =>
        {
            if (delay != AnimationTimings.ExitAnimationDuration)
            {
                await displayDelay.Task.WaitAsync(ct);
                return;
            }

            exitDelayStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }, reduceMotion: false);

        var toast = await h.ShowSingleAsync("dispose");
        var dismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await exitDelayStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.ViewModel.Dispose();

        await dismissTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(dismissTask.IsCompletedSuccessfully);
        Assert.Empty(h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task DismissToastCommand_WhenExitDelayHasUnrelatedCancellation_PropagatesCancellation()
    {
        var displayDelay = Tcs();
        using var unrelatedCts = new CancellationTokenSource();
        unrelatedCts.Cancel();
        await using var h = CreateHarness((delay, ct) =>
            delay == AnimationTimings.ExitAnimationDuration
                ? Task.FromCanceled(unrelatedCts.Token)
                : displayDelay.Task.WaitAsync(ct),
            reduceMotion: false);

        var toast = await h.ShowSingleAsync("unrelated-cancellation");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id));

        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);
        displayDelay.TrySetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DismissToastCommand_WhenNonLifetimeCancellationRacesWithDispose_PropagatesCancellation(
        bool useDefaultCancellationToken)
    {
        var (displayDelay, exitDelayStarted, releaseUnrelatedCancellation) = (Tcs(), Tcs(), Tcs());
        using var unrelatedCts = new CancellationTokenSource();
        unrelatedCts.Cancel();
        var unrelatedCancellationToken = useDefaultCancellationToken ? CancellationToken.None : unrelatedCts.Token;
        await using var h = CreateHarness(async (delay, ct) =>
        {
            if (delay != AnimationTimings.ExitAnimationDuration)
            {
                await displayDelay.Task.WaitAsync(ct);
                return;
            }

            exitDelayStarted.TrySetResult();
            await releaseUnrelatedCancellation.Task;
            throw new OperationCanceledException(unrelatedCancellationToken);
        }, reduceMotion: false);

        var toast = await h.ShowSingleAsync("racing-cancellation");
        var dismissTask = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await exitDelayStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.ViewModel.Dispose();
        releaseUnrelatedCancellation.TrySetResult();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dismissTask);

        Assert.Equal(unrelatedCancellationToken, exception.CancellationToken);
        Assert.True(toast.IsExiting);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task ToastPointerOver_WhileDisplayCountdownIsPending_SuspendsItUntilThePointerLeaves()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => delays.CancellationCount == 1);

        Assert.True(h.ViewModel.IsCountdownSuspended(toast.Id));
        Assert.Equal(1, delays.RequestCount);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);

        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: false);
        await WaitUntilAsync(() => delays.RequestCount == 2);

        Assert.False(h.ViewModel.IsCountdownSuspended(toast.Id));
        Assert.Equal(ToastDurations.Resolve(ToastDuration.Brief), delays.RequestedDurations[1]);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);

        delays.ReleaseAll();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task ToastPointerOver_AfterEachPointerLeave_RestartsTheFullDisplayDuration()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        for (var visit = 0; visit < 2; visit++)
        {
            h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: true);
            await WaitUntilAsync(() => delays.CancellationCount == visit + 1);
            h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: false);
            await WaitUntilAsync(() => delays.RequestCount == visit + 2);
        }

        var brief = ToastDurations.Resolve(ToastDuration.Brief);
        Assert.Equal(new[] { brief, brief, brief }, delays.RequestedDurations);

        delays.ReleaseAll();
        await WaitUntilAsync(() => h.ViewModel.ActiveToasts.Count == 0);
    }

    [Fact]
    public async Task DismissToast_WhilePointerRestsOnIt_EndsTheSuspendedCountdown()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => delays.CancellationCount == 1);

        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);

        Assert.Empty(h.ViewModel.ActiveToasts);
        Assert.False(h.ViewModel.IsCountdownSuspended(toast.Id));

        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: false);
        await TestWait.HoldsForAsync(
            TimeSpan.FromMilliseconds(250),
            () => delays.RequestCount == 1,
            "The disappeared toast's countdown was re-counted");
    }

    [Fact]
    public async Task DismissToast_WhileCountdownIsParkedOnThePointer_WakesTheParkedWait()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: true);
        await WaitUntilAsync(() => h.ViewModel.IsCountdownAwaitingResume(toast.Id));
        var parked = h.ViewModel.PendingCountdownTask(toast.Id);

        Assert.NotNull(parked);

        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);

        await parked!.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Empty(h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task DismissToast_WhileDisplayDelayIsInFlight_CancelsTheInFlightWait()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);

        var toast = await h.ShowSingleAsync(new ToastOptions { Message = "saved", Duration = ToastDuration.Brief });
        await WaitUntilAsync(() => delays.RequestCount == 1);

        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);

        await WaitUntilAsync(() => delays.CancellationCount == 1);
        Assert.Equal(1, delays.RequestCount);
    }

    [Fact]
    public async Task ToastPointerOver_OnToastWithoutDisplayCountdown_IsIgnored()
    {
        var delayCalls = 0;
        await using var h = CreateHarness((_, _) => { delayCalls++; return Task.CompletedTask; });

        var toast = await h.ShowSingleAsync(CreateActionOptions());
        h.ViewModel.SetToastPointerOver(toast.Id, isPointerOver: true);
        h.ViewModel.SetToastPointerOver("missing-toast", isPointerOver: true);

        Assert.False(h.ViewModel.IsCountdownSuspended(toast.Id));
        Assert.Equal(0, delayCalls);
        Assert.Contains(toast, h.ViewModel.ActiveToasts);
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromToastService()
    {
        var delays = new ControlledDelay();
        await using var h = CreateHarness(delays.WaitAsync);
        h.ViewModel.Dispose();

        h.ToastService.Show("after-dispose");
        await TestWait.HoldsForAsync(
            TimeSpan.FromMilliseconds(250),
            () => h.ViewModel.ActiveToasts.Count == 0 && delays.RequestCount == 0,
            "A disposed toast host still registered the shown toast");

        Assert.Empty(h.ViewModel.ActiveToasts);
        Assert.Equal(0, delays.RequestCount);
    }

    [Fact]
    public async Task DismissToast_WhileActionIsExecuting_CancelsActionAndExitsQuietly()
    {
        var diagnostics = new RecordingDiagnostics();
        var actionStarted = Tcs();
        var tokenCancelled = false;
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(CreateActionOptions(async ct =>
        {
            actionStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return ToastActionResult.Success();
            }
            catch (OperationCanceledException)
            {
                tokenCancelled = true;
                throw;
            }
        }));

        var actionTask = h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
        await actionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await actionTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(tokenCancelled);
        Assert.Empty(h.ViewModel.ActiveToasts);
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenActionTimesOut_CancelsAndExitsQuietly()
    {
        var diagnostics = new RecordingDiagnostics();
        var timedOut = false;
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(new ToastOptions
        {
            Title = "Timeout",
            Message = "Slow action",
            PrimaryAction = new ToastAction(
                "Run",
                async ct =>
                {
                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                        return ToastActionResult.Success();
                    }
                    catch (OperationCanceledException)
                    {
                        timedOut = true;
                        throw;
                    }
                },
                Timeout: TimeSpan.FromMilliseconds(30))
        });

        await h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);

        Assert.True(timedOut);
        Assert.Empty(h.ViewModel.ActiveToasts);
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenHostDisposesMidExecution_AbortsWithoutLoggingError()
    {
        var diagnostics = new RecordingDiagnostics();
        var actionStarted = Tcs();
        await using var h = CreateHarness(diagnostics: diagnostics);
        var toast = await h.ShowSingleAsync(CreateActionOptions(async ct =>
        {
            actionStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return ToastActionResult.Success();
        }));

        var actionTask = h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
        await actionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.ViewModel.Dispose();
        await actionTask.WaitAsync(TimeSpan.FromSeconds(5));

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

        Assert.False(h.ViewModel.IsCountdownAwaitingResume("missing"));
        Assert.Null(h.ViewModel.PendingCountdownTask("missing"));

        await h.ViewModel.ExecuteSecondaryToastActionCommand.ExecuteAsync(toast.Id);
        await h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync("missing");
        await h.ViewModel.DismissToastCommand.ExecuteAsync("missing");

        Assert.Contains(toast, h.ViewModel.ActiveToasts);
        Assert.False(toast.IsActionExecuting);

        h.ViewModel.Dispose();
        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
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

        Assert.Contains("timer fault", diagnostics.Warnings.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowToast_WhenMessageIsWhitespaceOrDisposedBeforeInsertion_DoesNotInsertToast()
    {
        var (uiGate, uiEntered) = (Tcs(), Tcs());
        var delayCalls = 0;
        await using var h = CreateHarness(
            (_, _) => { Interlocked.Increment(ref delayCalls); return Task.CompletedTask; },
            invokeUi: async action =>
            {
                uiEntered.TrySetResult();
                await uiGate.Task;
                await InvokeSerially(action);
            });

        h.ToastService.Show("   ");
        Assert.False(uiEntered.Task.IsCompleted);

        h.ToastService.Show("racing-dispose");
        await uiEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        h.ViewModel.Dispose();
        uiGate.TrySetResult();

        await TestWait.HoldsForAsync(
            TimeSpan.FromMilliseconds(100),
            () => h.ViewModel.ActiveToasts.Count == 0 && delayCalls == 0,
            "Disposed toast host inserted a toast or started a countdown.");
    }

    [Fact]
    public async Task ExecutePrimaryToastAction_WhenToastAlreadyDismissedBeforeFailureReturns_DoesNotMutateOrReadd()
    {
        var actionStarted = Tcs();
        var releaseFailure = Tcs<ToastActionResult>();
        await using var h = CreateHarness();
        var toast = await h.ShowSingleAsync(CreateActionOptions(async _ =>
        {
            actionStarted.TrySetResult();
            return await releaseFailure.Task;
        }));

        var actionTask = h.ViewModel.ExecutePrimaryToastActionCommand.ExecuteAsync(toast.Id);
        await actionStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        releaseFailure.TrySetResult(ToastActionResult.Failure("late failure", "Late"));
        await actionTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(h.ViewModel.ActiveToasts);
        Assert.NotEqual("late failure", toast.Message);
    }

    [Fact]
    public async Task DismissToastCommand_WhenExitDelayThrowsUnexpectedException_PropagatesException()
    {
        var displayDelay = Tcs();
        await using var h = CreateHarness((delay, ct) =>
            delay == AnimationTimings.ExitAnimationDuration
                ? Task.FromException(new InvalidOperationException("exit fault"))
                : displayDelay.Task.WaitAsync(ct),
            reduceMotion: false);

        var toast = await h.ShowSingleAsync("exit-error");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id));

        Assert.Equal("exit fault", ex.Message);
        displayDelay.TrySetResult();
    }

    [Fact]
    public async Task ToastExit_WhenHostDisposesWhileSecondaryWaiterAwaitsExit_SecondaryCompletesCleanly()
    {
        var (displayDelay, exitStarted, releaseExit) = (Tcs(), Tcs(), Tcs());
        await using var h = CreateHarness(async (delay, ct) =>
        {
            if (delay != AnimationTimings.ExitAnimationDuration)
            {
                await displayDelay.Task.WaitAsync(ct);
                return;
            }

            exitStarted.TrySetResult();
            await releaseExit.Task;
        }, reduceMotion: false);

        var toast = await h.ShowSingleAsync("overlap-dispose");
        var primaryDismiss = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        await exitStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var secondaryDismiss = h.ViewModel.DismissToastCommand.ExecuteAsync(toast.Id);
        Assert.False(secondaryDismiss.IsCompleted);

        h.ViewModel.Dispose();
        await secondaryDismiss.WaitAsync(TimeSpan.FromSeconds(5));

        releaseExit.TrySetResult();
        await primaryDismiss.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(h.ViewModel.ActiveToasts);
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
        var viewModel = new ToastHostViewModel(
            toastService,
            localizer,
            diagnostics ?? new LocalDiagnostics(),
            invokeUi ?? InvokeSerially,
            delay ?? (static (_, _) => Task.CompletedTask));
        if (reduceMotion.HasValue)
        {
            viewModel.ApplyMotionPreference(reduceMotion.Value);
        }

        return new ToastHarness(provider, toastService, localizer, viewModel);
    }

    private static TaskCompletionSource Tcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TaskCompletionSource<T> Tcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Func<TimeSpan, CancellationToken, Task> SplitDelay(
        TaskCompletionSource displayDelay,
        TaskCompletionSource exitDelay) =>
        (delay, ct) => (delay == AnimationTimings.ExitAnimationDuration ? exitDelay : displayDelay).Task.WaitAsync(ct);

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
        lock (invokeGate)
        {
            action();
        }

        return Task.CompletedTask;
    }

    private static Task WaitUntilAsync(Func<bool> condition) =>
        TestWait.UntilAsync(condition, TimeSpan.FromSeconds(2), "Toast state did not settle.");

    private sealed class ToastHarness(
        ServiceProvider provider,
        ToastService toastService,
        LocalizationService localizer,
        ToastHostViewModel viewModel) : IAsyncDisposable
    {
        public ToastService ToastService { get; } = toastService;
        public LocalizationService Localizer { get; } = localizer;
        public ToastHostViewModel ViewModel { get; } = viewModel;

        public async Task<ToastNotification> ShowSingleAsync(string message)
        {
            ToastService.Show(message);
            await WaitUntilAsync(() => ViewModel.ActiveToasts.Count == 1);
            return ViewModel.ActiveToasts.Single();
        }

        public async Task<ToastNotification> ShowSingleAsync(ToastOptions options)
        {
            ToastService.Show(options);
            await WaitUntilAsync(() => ViewModel.ActiveToasts.Count == 1);
            return ViewModel.ActiveToasts.Single();
        }

        public ValueTask DisposeAsync()
        {
            ViewModel.Dispose();
            return provider.DisposeAsync();
        }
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
            try
            {
                await request.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref cancellationCount);
                throw;
            }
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
            while (requests.TryDequeue(out var request))
            {
                request.TrySetResult();
            }
        }
    }

    public void Dispose() => tempDir.Dispose();
}
