using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Features.Shell;

namespace Cafe.Launcher.Tests;

/// <summary>协调器只负责把准备结果翻译成壳的终态事件；下载失败与目标地址被拒走独立分支。</summary>
public sealed class ShellSelfUpdateCoordinatorTests
{
    [Theory]
    [InlineData(LauncherSelfUpdateFailureKind.UrlRejected, "Remote URL resolves to a blocked network address. Blocked: 127.0.0.1", nameof(ShellSelfUpdateOutcome.DownloadBlocked))]
    [InlineData(LauncherSelfUpdateFailureKind.Network, "download failed", nameof(ShellSelfUpdateOutcome.DownloadFailed))]
    [InlineData(LauncherSelfUpdateFailureKind.Io, "download failed", nameof(ShellSelfUpdateOutcome.DownloadFailed))]
    [InlineData(LauncherSelfUpdateFailureKind.Verification, "download failed", nameof(ShellSelfUpdateOutcome.DownloadFailed))]
    public async Task Begin_WhenPreparationFails_MapsFailureKindToExpectedOutcome(
        LauncherSelfUpdateFailureKind failureKind, string message, string expectedOutcomeName)
    {
        using var coordinator = CreateCoordinator(LauncherSelfUpdatePreparation.Failed(message, failureKind));
        var result = await RunToCompletionAsync(coordinator);

        Assert.Equal(Enum.Parse<ShellSelfUpdateOutcome>(expectedOutcomeName), result.Outcome);
        Assert.Null(result.Exception);
    }

    [Fact]
    public async Task Begin_WhenThePackageIsReady_ReportsReadyAndStagesThePreparation()
    {
        var preparation = ReadyPkg();
        using var coordinator = CreateCoordinator(preparation);
        var result = await RunToCompletionAsync(coordinator);

        Assert.Equal(ShellSelfUpdateOutcome.Ready, result.Outcome);
        Assert.Same(preparation, coordinator.PendingPreparation);
    }

    [Fact]
    public async Task TryApplyPending_AfterHandoff_DoesNotOpenASecondTerminal()
    {
        var applier = new StubLauncherUpdateApplier();
        using var coordinator = CreateCoordinator(ReadyPkg("/tmp/Cafe.Launcher_linux-x64.deb", target: LauncherUpdateTarget.LinuxDeb), applier);
        await RunToCompletionAsync(coordinator);

        Assert.Equal(ShellSelfUpdateApplyResult.Started, coordinator.TryApplyPending());
        Assert.Equal(ShellSelfUpdateApplyResult.NotReady, coordinator.TryApplyPending());
        Assert.Equal(1, applier.StartCount);
    }

    [Fact]
    public async Task Begin_WhenRetriedImmediatelyAfterCancel_IsolatesGenerationsAndIgnoresStaleCallbacks()
    {
        var firstRunStarted = NewTcs();
        var releaseFirstRun = NewTcs<LauncherSelfUpdatePreparation>();
        var secondPreparation = ReadyPkg("C:/staged/v2.zip", 'b');
        var stalePreparation = ReadyPkg("C:/staged/v1.zip", 'a');
        var callCount = 0;
        IProgress<LauncherUpdateProgress>? firstProgress = null;
        CancellationToken firstToken = default;

        using var coordinator = CreateCoordinator((_, _, progress, ct) =>
        {
            if (Interlocked.Increment(ref callCount) == 1)
            {
                firstProgress = progress;
                firstToken = ct;
                firstRunStarted.TrySetResult();
                return releaseFirstRun.Task;
            }

            return Task.FromResult(secondPreparation);
        });

        var reportedProgress = new List<double>();
        coordinator.ProgressReported += update => reportedProgress.Add(update.Fraction);
        var (outcomes, secondFinished) = TrackReady(coordinator);

        coordinator.Begin("1.0.0", []);
        await WaitAsync(firstRunStarted.Task);

        coordinator.CancelPreparation();
        Assert.True(firstToken.IsCancellationRequested);

        coordinator.Begin("2.0.0", []);
        await WaitAsync(secondFinished.Task);

        firstProgress?.Report(new LauncherUpdateProgress(512, 1024, 1024));
        releaseFirstRun.TrySetResult(stalePreparation);
        await coordinator.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShellSelfUpdateOutcome.Ready], outcomes);
        Assert.Same(secondPreparation, coordinator.PendingPreparation);
        Assert.Empty(reportedProgress);
    }

    [Fact]
    public async Task TryApplyPending_WhenApplierRefusesStart_ReturnsStartFailedAndRetainsPreparation()
    {
        var preparation = ReadyPkg(hashChar: 'c');
        var applier = new StubLauncherUpdateApplier(isAvailable: false);
        using var coordinator = CreateCoordinator(preparation, applier);

        Assert.Equal(ShellSelfUpdateApplyResult.NotReady, coordinator.TryApplyPending());
        await RunToCompletionAsync(coordinator);

        Assert.Equal(ShellSelfUpdateApplyResult.StartFailed, coordinator.TryApplyPending());
        Assert.Same(preparation, coordinator.PendingPreparation);
        Assert.Equal(0, applier.StartCount);
    }

    [Fact]
    public async Task Begin_WhenProgressArrives_RaisesPreparationStartedAndProgressReported()
    {
        var preparation = ReadyPkg(hashChar: 'd');
        using var coordinator = CreateCoordinator((_, _, progress, _) =>
        {
            progress?.Report(new LauncherUpdateProgress(256, 1024, 512));
            return Task.FromResult(preparation);
        });
        var startedCount = 0;
        var progressReceived = NewTcs<LauncherUpdateProgress>();
        coordinator.PreparationStarted += () => startedCount++;
        coordinator.ProgressReported += update => progressReceived.TrySetResult(update);

        var outcome = await RunToCompletionAsync(coordinator);
        var progress = await WaitAsync(progressReceived.Task);

        Assert.Equal(1, startedCount);
        Assert.Equal(ShellSelfUpdateOutcome.Ready, outcome.Outcome);
        Assert.Equal((256L, 1024L), (progress.DownloadedBytes, progress.TotalBytes));
    }

    [Fact]
    public async Task CancelPreparation_WhenRunObservesCancellation_ReportsCancelledOutcome()
    {
        var runStarted = NewTcs();
        using var coordinator = CreateCoordinator(async (_, _, _, ct) =>
        {
            runStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return LauncherSelfUpdatePreparation.Failed("unreachable", LauncherSelfUpdateFailureKind.Network);
        });
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);
        await WaitAsync(runStarted.Task);
        coordinator.CancelPreparation();

        var result = await WaitAsync(finished);
        Assert.Equal(ShellSelfUpdateOutcome.Cancelled, result.Outcome);
        Assert.Null(result.Exception);
        Assert.Null(coordinator.PendingPreparation);
    }

    [Fact]
    public async Task Begin_WhenPreparationThrowsUnexpectedException_ReportsUnexpectedError()
    {
        var expected = new InvalidOperationException("unexpected disk failure");
        using var coordinator = CreateCoordinator((_, _, _, _) => Task.FromException<LauncherSelfUpdatePreparation>(expected));
        var result = await RunToCompletionAsync(coordinator);

        Assert.Equal(ShellSelfUpdateOutcome.UnexpectedError, result.Outcome);
        Assert.Same(expected, result.Exception);
        Assert.Null(coordinator.PendingPreparation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Begin_WhenStaleRunEndsWithCancellationOrError_SuppressesStaleFinishedEvent(bool throwCancellation)
    {
        var firstStarted = NewTcs();
        var releaseFirst = NewTcs();
        var secondPreparation = ReadyPkg("C:/staged/v2.zip", 'e');
        var callCount = 0;

        using var coordinator = CreateCoordinator(async (_, _, _, ct) =>
        {
            if (Interlocked.Increment(ref callCount) == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task;
                if (throwCancellation) { ct.ThrowIfCancellationRequested(); }
                throw new InvalidOperationException("stale failure");
            }

            return secondPreparation;
        });
        var (outcomes, secondReady) = TrackReady(coordinator);

        coordinator.Begin("1.0.0", []);
        await WaitAsync(firstStarted.Task);
        coordinator.Begin("2.0.0", []);
        await WaitAsync(secondReady.Task);

        releaseFirst.TrySetResult();
        await coordinator.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShellSelfUpdateOutcome.Ready], outcomes);
        Assert.Same(secondPreparation, coordinator.PendingPreparation);
    }

    [Fact]
    public async Task WaitForInFlightAsync_RespectsTimeoutAndCompletesWhenInFlightRunFinishes()
    {
        var runStarted = NewTcs();
        var releaseRun = NewTcs<LauncherSelfUpdatePreparation>();
        using var coordinator = CreateCoordinator((_, _, _, _) => { runStarted.TrySetResult(); return releaseRun.Task; });

        coordinator.Begin("9.9.9", []);
        await WaitAsync(runStarted.Task);

        await coordinator.WaitForInFlightAsync(TimeSpan.FromMilliseconds(25));
        Assert.False(releaseRun.Task.IsCompleted);

        var waitTask = coordinator.WaitForInFlightAsync(TimeSpan.FromSeconds(5));
        releaseRun.TrySetResult(LauncherSelfUpdatePreparation.Failed("stopped", LauncherSelfUpdateFailureKind.Network));
        await WaitAsync(waitTask);
    }

    private static LauncherSelfUpdatePreparation ReadyPkg(
        string path = "C:/staged/pkg.zip", char hashChar = 'a', LauncherUpdateTarget target = LauncherUpdateTarget.WindowsPortable) =>
        LauncherSelfUpdatePreparation.Ready(target, path, new string(hashChar, 64));

    private static ShellSelfUpdateCoordinator CreateCoordinator(LauncherSelfUpdatePreparation prep, StubLauncherUpdateApplier? applier = null) =>
        CreateCoordinator((_, _, _, _) => Task.FromResult(prep), applier);

    private static ShellSelfUpdateCoordinator CreateCoordinator(
        Func<IReadOnlyList<ReleaseFile>, string, IProgress<LauncherUpdateProgress>?, CancellationToken, Task<LauncherSelfUpdatePreparation>> prepareAsync,
        StubLauncherUpdateApplier? applier = null) =>
        new(new DelegateSelfUpdateService(prepareAsync), applier ?? new StubLauncherUpdateApplier(), CancellationToken.None);

    private static Task<(ShellSelfUpdateOutcome Outcome, Exception? Exception)> RunToCompletionAsync(ShellSelfUpdateCoordinator coordinator)
    {
        var finished = Subscribe(coordinator);
        coordinator.Begin("9.9.9", []);
        return WaitAsync(finished);
    }

    private static Task<(ShellSelfUpdateOutcome Outcome, Exception? Exception)> Subscribe(ShellSelfUpdateCoordinator coordinator)
    {
        var completion = NewTcs<(ShellSelfUpdateOutcome, Exception?)>();
        coordinator.Finished += (outcome, exception) => completion.TrySetResult((outcome, exception));
        return completion.Task;
    }

    private static (List<ShellSelfUpdateOutcome> Outcomes, TaskCompletionSource Ready) TrackReady(ShellSelfUpdateCoordinator coordinator)
    {
        var outcomes = new List<ShellSelfUpdateOutcome>();
        var ready = NewTcs();
        coordinator.Finished += (outcome, _) => { outcomes.Add(outcome); if (outcome == ShellSelfUpdateOutcome.Ready) { ready.TrySetResult(); } };
        return (outcomes, ready);
    }

    private static Task WaitAsync(Task task) => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    private static Task<T> WaitAsync<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> NewTcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class DelegateSelfUpdateService(
        Func<IReadOnlyList<ReleaseFile>, string, IProgress<LauncherUpdateProgress>?, CancellationToken, Task<LauncherSelfUpdatePreparation>> prepareAsync)
        : ILauncherSelfUpdateService
    {
        public LauncherUpdateInAppAvailability ResolveInAppAvailability(IReadOnlyList<ReleaseFile> files) => LauncherUpdateInAppAvailability.Available;
        public Task<LauncherSelfUpdatePreparation> PrepareAsync(
            IReadOnlyList<ReleaseFile> files, string version, IProgress<LauncherUpdateProgress>? progress, CancellationToken cancellationToken) =>
            prepareAsync(files, version, progress, cancellationToken);
    }
}
