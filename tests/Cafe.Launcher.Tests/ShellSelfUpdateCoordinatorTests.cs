using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.Tests;

/// <summary>自更新流程状态机与呈现映射测试：验证代次隔离、取消、错误分支与应用幂等。</summary>
public sealed class ShellSelfUpdateCoordinatorTests
{
    [Theory]
    [InlineData(LauncherSelfUpdateFailureKind.UrlRejected, "Remote URL resolves to a blocked network address. Blocked: 127.0.0.1", LocalizationKeys.LauncherUpdateDownloadBlocked)]
    [InlineData(LauncherSelfUpdateFailureKind.Network, "download failed", LocalizationKeys.LauncherUpdateDownloadFailed)]
    [InlineData(LauncherSelfUpdateFailureKind.Io, "download failed", LocalizationKeys.LauncherUpdateDownloadFailed)]
    [InlineData(LauncherSelfUpdateFailureKind.Verification, "download failed", LocalizationKeys.LauncherUpdateDownloadFailed)]
    public async Task Begin_WhenPreparationFails_MarksDialogFailedAndShowsExpectedToast(
        LauncherSelfUpdateFailureKind failureKind, string message, LocalizationKeys expectedToastKey)
    {
        using var harness = CreateHarness(LauncherSelfUpdatePreparation.Failed(message, failureKind));
        await harness.RunToCompletionAsync();

        Assert.False(harness.Dialog.IsApplying);
        Assert.False(harness.Dialog.IsReadyToRestart);
        Assert.False(harness.Dialog.SupportsInAppApply);
        Assert.Null(harness.Flow.PendingPreparation);
        Assert.Equal(harness.Localizer.T(expectedToastKey), harness.LastErrorToast);
    }

    [Fact]
    public async Task Begin_WhenThePackageIsReady_MarksDialogReadyAndStagesThePreparation()
    {
        var preparation = ReadyPkg();
        using var harness = CreateHarness(preparation);
        await harness.RunToCompletionAsync();

        Assert.True(harness.Dialog.IsReadyToRestart);
        Assert.Same(preparation, harness.Flow.PendingPreparation);
    }

    [Fact]
    public async Task Apply_AfterHandoff_DoesNotOpenASecondTerminal()
    {
        var applier = new StubLauncherUpdateApplier();
        using var harness = CreateHarness(ReadyPkg("/tmp/Cafe.Launcher_linux-x64.deb", target: LauncherUpdateTarget.LinuxDeb), applier);
        await harness.RunToCompletionAsync();

        harness.Flow.Apply();
        harness.Flow.Apply();

        Assert.Equal(1, applier.StartCount);
        Assert.Equal(1, harness.ShutdownRequests);
        Assert.Null(harness.Flow.PendingPreparation);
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

        using var harness = CreateHarness((_, _, progress, ct) =>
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

        harness.Flow.Begin("1.0.0", []);
        await WaitAsync(firstRunStarted.Task);

        harness.Flow.Cancel();
        Assert.True(firstToken.IsCancellationRequested);

        harness.Flow.Begin("2.0.0", []);
        await SpinUntilAsync(() => harness.Flow.PendingPreparation is not null);

        firstProgress?.Report(new LauncherUpdateProgress(512, 1024, 1024));
        releaseFirstRun.TrySetResult(stalePreparation);
        await harness.Flow.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Dialog.IsReadyToRestart);
        Assert.Same(secondPreparation, harness.Flow.PendingPreparation);
    }

    [Fact]
    public async Task Apply_WhenApplierRefusesStart_MarksFailedAndRetainsPreparation()
    {
        var preparation = ReadyPkg(hashChar: 'c');
        var applier = new StubLauncherUpdateApplier(isAvailable: false);
        using var harness = CreateHarness(preparation, applier);

        // 未就绪时静默忽略
        harness.Flow.Apply();
        Assert.Null(harness.LastErrorToast);
        Assert.Equal(0, harness.ShutdownRequests);

        await harness.RunToCompletionAsync();
        harness.Flow.Apply();

        Assert.False(harness.Dialog.IsReadyToRestart);
        Assert.False(harness.Dialog.SupportsInAppApply);
        Assert.Equal(harness.Localizer.T(LocalizationKeys.LauncherUpdateApplyFailed), harness.LastErrorToast);
        Assert.Same(preparation, harness.Flow.PendingPreparation);
        Assert.Equal(0, applier.StartCount);
        Assert.Equal(0, harness.ShutdownRequests);
    }

    [Fact]
    public async Task Begin_WhenProgressArrives_UpdatesDialogProgressAndMarksReady()
    {
        var preparation = ReadyPkg(hashChar: 'd');
        var progressReported = NewTcs();
        using var harness = CreateHarness((_, _, progress, _) =>
        {
            progress?.Report(new LauncherUpdateProgress(256, 1024, 512));
            progressReported.TrySetResult();
            return Task.FromResult(preparation);
        });

        await harness.RunToCompletionAsync();
        await WaitAsync(progressReported.Task);

        Assert.True(harness.Dialog.IsReadyToRestart);
        Assert.Same(preparation, harness.Flow.PendingPreparation);
    }

    [Fact]
    public async Task Cancel_WhenRunObservesCancellation_ResetsDialogApplyState()
    {
        var runStarted = NewTcs();
        using var harness = CreateHarness(async (_, _, _, ct) =>
        {
            runStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return LauncherSelfUpdatePreparation.Failed("unreachable", LauncherSelfUpdateFailureKind.Network);
        });

        harness.Flow.Begin("9.9.9", []);
        await WaitAsync(runStarted.Task);
        harness.Flow.Cancel();
        await harness.Flow.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.False(harness.Dialog.IsApplying);
        Assert.False(harness.Dialog.IsReadyToRestart);
        Assert.Null(harness.Flow.PendingPreparation);
    }

    [Fact]
    public async Task Begin_WhenPreparationThrowsUnexpectedException_ReportsErrorThroughPipeline()
    {
        var expected = new InvalidOperationException("unexpected disk failure");
        using var harness = CreateHarness((_, _, _, _) => Task.FromException<LauncherSelfUpdatePreparation>(expected));
        await harness.RunToCompletionAsync();

        Assert.False(harness.Dialog.IsReadyToRestart);
        Assert.False(harness.Dialog.SupportsInAppApply);
        Assert.Null(harness.Flow.PendingPreparation);
        Assert.Single(harness.Errors.Handled);
        Assert.Same(expected, harness.Errors.LastException);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Begin_WhenStaleRunEndsWithCancellationOrError_DoesNotOverwriteNewerReadyState(bool throwCancellation)
    {
        var firstStarted = NewTcs();
        var releaseFirst = NewTcs();
        var secondPreparation = ReadyPkg("C:/staged/v2.zip", 'e');
        var callCount = 0;

        using var harness = CreateHarness(async (_, _, _, ct) =>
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

        harness.Flow.Begin("1.0.0", []);
        await WaitAsync(firstStarted.Task);
        harness.Flow.Begin("2.0.0", []);
        await SpinUntilAsync(() => harness.Flow.PendingPreparation is not null);

        releaseFirst.TrySetResult();
        await harness.Flow.WaitForInFlightAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Dialog.IsReadyToRestart);
        Assert.Same(secondPreparation, harness.Flow.PendingPreparation);
        Assert.Empty(harness.Errors.Handled);
    }

    [Fact]
    public async Task WaitForInFlightAsync_RespectsTimeoutAndCompletesWhenInFlightRunFinishes()
    {
        var runStarted = NewTcs();
        var releaseRun = NewTcs<LauncherSelfUpdatePreparation>();
        using var harness = CreateHarness((_, _, _, _) => { runStarted.TrySetResult(); return releaseRun.Task; });

        harness.Flow.Begin("9.9.9", []);
        await WaitAsync(runStarted.Task);

        await harness.Flow.WaitForInFlightAsync(TimeSpan.FromMilliseconds(25));
        Assert.False(releaseRun.Task.IsCompleted);

        var waitTask = harness.Flow.WaitForInFlightAsync(TimeSpan.FromSeconds(5));
        releaseRun.TrySetResult(LauncherSelfUpdatePreparation.Failed("stopped", LauncherSelfUpdateFailureKind.Network));
        await WaitAsync(waitTask);
    }

    private static LauncherSelfUpdatePreparation ReadyPkg(
        string path = "C:/staged/pkg.zip", char hashChar = 'a', LauncherUpdateTarget target = LauncherUpdateTarget.WindowsPortable) =>
        LauncherSelfUpdatePreparation.Ready(target, path, new string(hashChar, 64));

    private static FlowHarness CreateHarness(LauncherSelfUpdatePreparation prep, StubLauncherUpdateApplier? applier = null) =>
        CreateHarness((_, _, _, _) => Task.FromResult(prep), applier);

    private static FlowHarness CreateHarness(
        Func<IReadOnlyList<ReleaseFile>, string, IProgress<LauncherUpdateProgress>?, CancellationToken, Task<LauncherSelfUpdatePreparation>> prepareAsync,
        StubLauncherUpdateApplier? applier = null) =>
        new(prepareAsync, applier ?? new StubLauncherUpdateApplier());

    private static Task WaitAsync(Task task) => task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

    private static async Task SpinUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                Assert.Fail("Timed out waiting for expected state.");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static TaskCompletionSource<T> NewTcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FlowHarness : IDisposable
    {
        public LocalizationService Localizer { get; } = new();
        public ToastService ToastService { get; } = new();
        public RecordingErrorHandlingService Errors { get; } = new();
        public LauncherUpdateDialogViewModel Dialog { get; }
        public ShellSelfUpdateFlow Flow { get; }
        public string? LastErrorToast { get; private set; }
        public int ShutdownRequests { get; private set; }

        public FlowHarness(
            Func<IReadOnlyList<ReleaseFile>, string, IProgress<LauncherUpdateProgress>?, CancellationToken, Task<LauncherSelfUpdatePreparation>> prepareAsync,
            StubLauncherUpdateApplier applier)
        {
            Dialog = new LauncherUpdateDialogViewModel(LauncherProfiles.Cafe, Localizer);
            Dialog.Show("9.9.9", [], LauncherUpdateInAppAvailability.Available);
            ToastService.ToastRaised += toast =>
            {
                if (toast.Severity == ToastSeverity.Error)
                {
                    LastErrorToast = toast.Message;
                }
            };
            Flow = new ShellSelfUpdateFlow(
                new DelegateSelfUpdateService(prepareAsync),
                applier,
                Dialog,
                ToastService,
                Localizer,
                Errors,
                () => ShutdownRequests++);
        }

        public async Task RunToCompletionAsync()
        {
            Flow.Begin("9.9.9", []);
            await Flow.WaitForInFlightAsync(TimeSpan.FromSeconds(5));
        }

        public void Dispose() => Flow.Dispose();
    }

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
