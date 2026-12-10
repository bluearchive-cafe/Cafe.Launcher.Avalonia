using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Features.Shell;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 协调器只负责把准备结果翻译成壳的终态事件；「下载失败」与「目标地址被拒」
/// 必须各走各的展示分支，否则 #33 里可行动的 hosts/代理指引会退化成笼统网络失败。
/// </summary>
public sealed class ShellSelfUpdateCoordinatorTests
{
    [Fact]
    public async Task Begin_WhenTheTargetWasRejected_ReportsDownloadBlocked()
    {
        var service = new ScriptedSelfUpdateService(
            LauncherSelfUpdatePreparation.Failed(
                "Remote URL resolves to a blocked network address. Blocked: 127.0.0.1",
                LauncherSelfUpdateFailureKind.UrlRejected));
        var coordinator = CreateCoordinator(service);
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);

        var result = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ShellSelfUpdateOutcome.DownloadBlocked, result.Outcome);
        Assert.Null(result.Exception);
    }

    [Theory]
    [InlineData(LauncherSelfUpdateFailureKind.Network)]
    [InlineData(LauncherSelfUpdateFailureKind.Io)]
    [InlineData(LauncherSelfUpdateFailureKind.Verification)]
    public async Task Begin_WhenTheFailureIsNotAnAddressRejection_ReportsDownloadFailed(
        LauncherSelfUpdateFailureKind failureKind)
    {
        var service = new ScriptedSelfUpdateService(
            LauncherSelfUpdatePreparation.Failed("download failed", failureKind));
        var coordinator = CreateCoordinator(service);
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);

        var result = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ShellSelfUpdateOutcome.DownloadFailed, result.Outcome);
        Assert.Null(result.Exception);
    }

    [Fact]
    public async Task Begin_WhenThePackageIsReady_ReportsReadyAndStagesThePreparation()
    {
        var preparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/pkg.zip",
            new string('a', 64));
        var coordinator = CreateCoordinator(new ScriptedSelfUpdateService(preparation));
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);

        var result = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ShellSelfUpdateOutcome.Ready, result.Outcome);
        Assert.Same(preparation, coordinator.PendingPreparation);
    }

    [Fact]
    public async Task TryApplyPending_AfterHandoff_DoesNotOpenASecondTerminal()
    {
        var preparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.LinuxDeb, "/tmp/Cafe.Launcher_linux-x64.deb", new string('a', 64));
        var applier = new StubLauncherUpdateApplier();
        var coordinator = new ShellSelfUpdateCoordinator(
            new ScriptedSelfUpdateService(preparation), applier, CancellationToken.None);
        var finished = Subscribe(coordinator);
        coordinator.Begin("9.9.9", []);
        await finished.WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(ShellSelfUpdateApplyResult.Started, coordinator.TryApplyPending());
        Assert.Equal(ShellSelfUpdateApplyResult.NotReady, coordinator.TryApplyPending());
        Assert.Equal(1, applier.StartCount);
    }

    [Fact]
    public async Task Begin_WhenRetriedImmediatelyAfterCancel_IsolatesGenerationsAndIgnoresStaleCallbacks()
    {
        var firstRunStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstRun = new TaskCompletionSource<LauncherSelfUpdatePreparation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPreparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/v2.zip",
            new string('b', 64));
        var stalePreparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/v1.zip",
            new string('a', 64));
        var callCount = 0;
        IProgress<LauncherUpdateProgress>? firstProgress = null;
        CancellationToken firstToken = default;

        var service = new DelegateSelfUpdateService((files, version, progress, cancellationToken) =>
        {
            var run = Interlocked.Increment(ref callCount);
            if (run == 1)
            {
                firstProgress = progress;
                firstToken = cancellationToken;
                firstRunStarted.TrySetResult();
                return releaseFirstRun.Task;
            }

            return Task.FromResult(secondPreparation);
        });

        using var coordinator = CreateCoordinator(service);
        var outcomes = new List<ShellSelfUpdateOutcome>();
        var reportedProgress = new List<double>();
        var secondFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.ProgressReported += update => reportedProgress.Add(update.Fraction);
        coordinator.Finished += (outcome, _) =>
        {
            outcomes.Add(outcome);
            if (outcome == ShellSelfUpdateOutcome.Ready)
            {
                secondFinished.TrySetResult();
            }
        };

        coordinator.Begin("1.0.0", []);
        await firstRunStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        coordinator.CancelPreparation();
        Assert.True(firstToken.IsCancellationRequested);

        coordinator.Begin("2.0.0", []);
        await secondFinished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // First run finishes late with both a stale progress report and a stale Ready result.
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
        var preparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/pkg.zip",
            new string('c', 64));
        var applier = new StubLauncherUpdateApplier(isAvailable: false);
        using var coordinator = new ShellSelfUpdateCoordinator(
            new ScriptedSelfUpdateService(preparation), applier, CancellationToken.None);

        Assert.Equal(ShellSelfUpdateApplyResult.NotReady, coordinator.TryApplyPending());

        var finished = Subscribe(coordinator);
        coordinator.Begin("9.9.9", []);
        await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(ShellSelfUpdateApplyResult.StartFailed, coordinator.TryApplyPending());
        Assert.Same(preparation, coordinator.PendingPreparation);
        Assert.Equal(0, applier.StartCount);
    }

    [Fact]
    public async Task Begin_WhenProgressArrives_RaisesPreparationStartedAndProgressReported()
    {
        var preparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/pkg.zip",
            new string('d', 64));
        var service = new DelegateSelfUpdateService((_, _, progress, _) =>
        {
            progress?.Report(new LauncherUpdateProgress(256, 1024, 512));
            return Task.FromResult(preparation);
        });
        using var coordinator = CreateCoordinator(service);
        var startedCount = 0;
        var progressReceived = new TaskCompletionSource<LauncherUpdateProgress>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.PreparationStarted += () => startedCount++;
        coordinator.ProgressReported += update => progressReceived.TrySetResult(update);
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);

        var outcome = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var progress = await progressReceived.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(1, startedCount);
        Assert.Equal(ShellSelfUpdateOutcome.Ready, outcome.Outcome);
        Assert.Equal(256, progress.DownloadedBytes);
        Assert.Equal(1024, progress.TotalBytes);
    }

    [Fact]
    public async Task CancelPreparation_WhenRunObservesCancellation_ReportsCancelledOutcome()
    {
        var runStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new DelegateSelfUpdateService(async (_, _, _, ct) =>
        {
            runStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return LauncherSelfUpdatePreparation.Failed("unreachable", LauncherSelfUpdateFailureKind.Network);
        });
        using var coordinator = CreateCoordinator(service);
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);
        await runStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        coordinator.CancelPreparation();

        var result = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ShellSelfUpdateOutcome.Cancelled, result.Outcome);
        Assert.Null(result.Exception);
        Assert.Null(coordinator.PendingPreparation);
    }

    [Fact]
    public async Task Begin_WhenPreparationThrowsUnexpectedException_ReportsUnexpectedError()
    {
        var expected = new InvalidOperationException("unexpected disk failure");
        var service = new DelegateSelfUpdateService((_, _, _, _) =>
            Task.FromException<LauncherSelfUpdatePreparation>(expected));
        using var coordinator = CreateCoordinator(service);
        var finished = Subscribe(coordinator);

        coordinator.Begin("9.9.9", []);

        var result = await finished.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(ShellSelfUpdateOutcome.UnexpectedError, result.Outcome);
        Assert.Same(expected, result.Exception);
        Assert.Null(coordinator.PendingPreparation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Begin_WhenStaleRunEndsWithCancellationOrError_SuppressesStaleFinishedEvent(bool throwCancellation)
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPreparation = LauncherSelfUpdatePreparation.Ready(
            LauncherUpdateTarget.WindowsPortable,
            "C:/staged/v2.zip",
            new string('e', 64));
        var callCount = 0;

        var service = new DelegateSelfUpdateService(async (_, _, _, ct) =>
        {
            if (Interlocked.Increment(ref callCount) == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task;
                if (throwCancellation)
                {
                    ct.ThrowIfCancellationRequested();
                }

                throw new InvalidOperationException("stale failure");
            }

            return secondPreparation;
        });

        using var coordinator = CreateCoordinator(service);
        var outcomes = new List<ShellSelfUpdateOutcome>();
        var secondReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.Finished += (outcome, _) =>
        {
            outcomes.Add(outcome);
            if (outcome == ShellSelfUpdateOutcome.Ready)
            {
                secondReady.TrySetResult();
            }
        };

        coordinator.Begin("1.0.0", []);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        coordinator.Begin("2.0.0", []);
        await secondReady.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        releaseFirst.TrySetResult();
        await coordinator.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShellSelfUpdateOutcome.Ready], outcomes);
        Assert.Same(secondPreparation, coordinator.PendingPreparation);
    }

    [Fact]
    public async Task WaitForInFlightAsync_RespectsTimeoutAndCompletesWhenInFlightRunFinishes()
    {
        var runStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRun = new TaskCompletionSource<LauncherSelfUpdatePreparation>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new DelegateSelfUpdateService((_, _, _, _) =>
        {
            runStarted.TrySetResult();
            return releaseRun.Task;
        });
        using var coordinator = CreateCoordinator(service);

        coordinator.Begin("9.9.9", []);
        await runStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Short timeout returns while the run is still pending.
        await coordinator.WaitForInFlightAsync(TimeSpan.FromMilliseconds(25));
        Assert.False(releaseRun.Task.IsCompleted);

        // Once the run completes, WaitForInFlightAsync drains and returns cleanly.
        var waitTask = coordinator.WaitForInFlightAsync(TimeSpan.FromSeconds(5));
        releaseRun.TrySetResult(LauncherSelfUpdatePreparation.Failed("stopped", LauncherSelfUpdateFailureKind.Network));
        await waitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    private static ShellSelfUpdateCoordinator CreateCoordinator(ILauncherSelfUpdateService service) =>
        new(service, new StubLauncherUpdateApplier(), CancellationToken.None);

    private static Task<(ShellSelfUpdateOutcome Outcome, Exception? Exception)> Subscribe(
        ShellSelfUpdateCoordinator coordinator)
    {
        var completion = new TaskCompletionSource<(ShellSelfUpdateOutcome Outcome, Exception? Exception)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.Finished += (outcome, exception) => completion.TrySetResult((outcome, exception));
        return completion.Task;
    }

    private sealed class ScriptedSelfUpdateService(LauncherSelfUpdatePreparation preparation)
        : ILauncherSelfUpdateService
    {
        public LauncherUpdateInAppAvailability ResolveInAppAvailability(IReadOnlyList<ReleaseFile> files) =>
            LauncherUpdateInAppAvailability.Available;

        public Task<LauncherSelfUpdatePreparation> PrepareAsync(
            IReadOnlyList<ReleaseFile> files,
            string version,
            IProgress<LauncherUpdateProgress>? progress,
            CancellationToken cancellationToken) => Task.FromResult(preparation);
    }

    private sealed class DelegateSelfUpdateService(
        Func<IReadOnlyList<ReleaseFile>, string, IProgress<LauncherUpdateProgress>?, CancellationToken, Task<LauncherSelfUpdatePreparation>> prepareAsync)
        : ILauncherSelfUpdateService
    {
        public LauncherUpdateInAppAvailability ResolveInAppAvailability(IReadOnlyList<ReleaseFile> files) =>
            LauncherUpdateInAppAvailability.Available;

        public Task<LauncherSelfUpdatePreparation> PrepareAsync(
            IReadOnlyList<ReleaseFile> files,
            string version,
            IProgress<LauncherUpdateProgress>? progress,
            CancellationToken cancellationToken) => prepareAsync(files, version, progress, cancellationToken);
    }
}
