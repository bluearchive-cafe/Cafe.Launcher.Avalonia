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
