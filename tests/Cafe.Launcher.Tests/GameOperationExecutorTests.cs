using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.Tests;

public sealed class GameOperationExecutorTests
{
    [Fact]
    public async Task DelegationMethods_ForwardStateEventsAndCallsToUnderlyingServices()
    {
        var launch = new StubLaunchService();
        var download = new StubDownloadService();
        var uninstall = new StubUninstallService();
        var tracker = new StubProcessTracker();
        var executor = new GameOperationExecutor(launch, download, uninstall, tracker);

        var runningChangedCount = 0;
        executor.IsRunningChanged += () => runningChangedCount++;
        download.IsRunning = true;
        download.IsPaused = true;
        download.RaiseIsRunningChanged();

        Assert.True(executor.IsDownloadRunning);
        Assert.True(executor.IsPaused);
        Assert.Equal(1, runningChangedCount);

        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: "BlueArchive.exe", isInstalled: true);
        var launchAttempt = AdmittedAttempt(GameOperation.Launch, snapshot);
        var repairAttempt = AdmittedAttempt(GameOperation.Repair, snapshot);
        var installSnapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: "BlueArchive.exe", isInstalled: false);
        var installAttempt = AdmittedAttempt(GameOperation.InstallOrUpdate, installSnapshot);

        Assert.Same(launch.Result, await executor.LaunchAsync(launchAttempt));
        Assert.Equal(4096L, await executor.GetInstallDownloadSizeAsync(snapshot, CancellationToken.None));
        Assert.Same(download.InstallResult, await executor.InstallOrUpdateAsync(installAttempt, _ => { }));
        Assert.Same(download.RepairResult, await executor.RepairAsync(repairAttempt, _ => { }));
        Assert.Same(download.ResumeResult, await executor.ResumePersistedAsync(snapshot, _ => { }, CancellationToken.None));
        Assert.Same(uninstall.ValidateResult, await executor.ValidateUninstallAsync(@"C:\Games\BlueArchive"));
        Assert.Equal(uninstall.FootprintResult, await executor.MeasureUninstallFootprintAsync(snapshot));

        executor.Pause();
        executor.Resume();
        executor.Stop(DownloadStopReason.UserRequested);

        Assert.Equal(1, download.PauseCount);
        Assert.Equal(1, download.ResumeCount);
        Assert.Equal(DownloadStopReason.UserRequested, download.LastStopReason);
    }

    [Fact]
    public async Task UninstallAsync_MapsAllUninstallStagesToGameOperationProgress()
    {
        var uninstall = new StubUninstallService
        {
            ProgressUpdates =
            [
                new UninstallProgress(UninstallStage.Scanning, 10, 1, 10),
                new UninstallProgress(UninstallStage.Deleting, 60, 6, 10),
                new UninstallProgress(UninstallStage.Cleanup, 100, 10, 10)
            ]
        };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            uninstall,
            new StubProcessTracker());
        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: "BlueArchive.exe", isInstalled: true);
        var attempt = AdmittedAttempt(GameOperation.Uninstall, snapshot);
        var reported = new List<GameOperationProgress>();

        var result = await executor.UninstallAsync(attempt, UninstallScope.GameDirectoryAndManagedCompatibility, reported.Add);

        Assert.Same(uninstall.UninstallResult, result);
        Assert.Equal(3, reported.Count);
        Assert.Equal(GameOperationKind.Uninstall, reported[0].OperationKind);
        Assert.Equal(GameOperationStage.UninstallScanning, reported[0].Stage);
        Assert.Equal(10, reported[0].Progress);
        Assert.Equal(1, reported[0].ProcessedEntryCount);
        Assert.Equal(10, reported[0].TotalEntryCount);
        Assert.True(reported[0].IsRunning);

        Assert.Equal(GameOperationStage.Uninstalling, reported[1].Stage);
        Assert.Equal(60, reported[1].Progress);
        Assert.Equal(GameOperationStage.UninstallCleanup, reported[2].Stage);
        Assert.Equal(100, reported[2].Progress);
    }

    [Fact]
    public async Task UninstallAsync_WhenStageIsUnknown_ThrowsArgumentOutOfRangeException()
    {
        var uninstall = new StubUninstallService
        {
            ProgressUpdates = [new UninstallProgress((UninstallStage)999, 50)]
        };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            uninstall,
            new StubProcessTracker());
        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: "BlueArchive.exe", isInstalled: true);
        var attempt = AdmittedAttempt(GameOperation.Uninstall, snapshot);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => executor.UninstallAsync(attempt, UninstallScope.GameDirectory, _ => { }));
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenQueryHasNoExeNamesAndNoTrackedProcess_ShortCircuitsWithoutScanning()
    {
        var tracker = new StubProcessTracker { HasLiveTrackedProcess = false };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            new StubUninstallService(),
            tracker);
        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: null, isInstalled: true);

        var running = await executor.FindRunningGameProcessesAsync(snapshot);

        Assert.NotNull(running);
        Assert.Empty(running);
        Assert.Equal(0, tracker.FindCalls);
    }

    [Theory]
    [InlineData("BlueArchive.exe", false)]
    [InlineData(null, true)]
    public async Task FindRunningGameProcessesAsync_WhenExeNameOrTrackedProcessExists_DelegatesToTracker(
        string? exeName,
        bool hasLiveTrackedProcess)
    {
        var tracker = new StubProcessTracker
        {
            HasLiveTrackedProcess = hasLiveTrackedProcess,
            RunningProcesses = ["BlueArchive"]
        };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            new StubUninstallService(),
            tracker);
        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: exeName, isInstalled: true);

        var running = await executor.FindRunningGameProcessesAsync(snapshot);

        Assert.Equal(["BlueArchive"], running);
        Assert.Equal(1, tracker.FindCalls);
    }

    [Fact]
    public async Task TerminateGameAsync_WhenQueryIsEmptyAndNoTrackedProcess_ShortCircuitsAsNotRunning()
    {
        var tracker = new StubProcessTracker { HasLiveTrackedProcess = false };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            new StubUninstallService(),
            tracker);
        var snapshot = CreateSnapshot(gamePath: null, exeName: null, isInstalled: false);

        var result = await executor.TerminateGameAsync(snapshot);

        Assert.NotNull(result);
        Assert.Equal(GameProcessTerminationStatus.NotRunning, result.Status);
        Assert.Empty(result.TerminatedProcessNames);
        Assert.Empty(result.FailedProcessNames);
        Assert.Equal(0, tracker.TerminateCalls);
    }

    [Theory]
    [InlineData(@"C:\Games\BlueArchive", null, false)]
    [InlineData(null, "BlueArchive.exe", false)]
    [InlineData(null, null, true)]
    public async Task TerminateGameAsync_WhenAnyTargetSignalExists_DelegatesToTracker(
        string? gamePath,
        string? exeName,
        bool hasLiveTrackedProcess)
    {
        var expected = new GameProcessTerminationResult(
            GameProcessTerminationStatus.Terminated,
            ["BlueArchive"],
            []);
        var tracker = new StubProcessTracker
        {
            HasLiveTrackedProcess = hasLiveTrackedProcess,
            TerminateResult = expected
        };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            new StubUninstallService(),
            tracker);
        var snapshot = CreateSnapshot(gamePath: gamePath, exeName: exeName, isInstalled: true);

        var result = await executor.TerminateGameAsync(snapshot);

        Assert.Equal(expected, result);
        Assert.Equal(1, tracker.TerminateCalls);
    }

    [Fact]
    public async Task FindRunningGameProcessesAsync_WhenCancelled_PropagatesCancellation()
    {
        var tracker = new StubProcessTracker { HasLiveTrackedProcess = true };
        var executor = new GameOperationExecutor(
            new StubLaunchService(),
            new StubDownloadService(),
            new StubUninstallService(),
            tracker);
        var snapshot = CreateSnapshot(gamePath: @"C:\Games\BlueArchive", exeName: "BlueArchive.exe", isInstalled: true);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => executor.FindRunningGameProcessesAsync(snapshot, cts.Token));
    }

    private static GameOperationAttempt AdmittedAttempt(GameOperation operation, LauncherStatusSnapshot snapshot)
    {
        var admission = GameOperationAttempt.Evaluate(operation, snapshot);
        Assert.Equal(GameOperationDecision.Allowed, admission.Decision);
        return Assert.IsType<GameOperationAttempt>(admission.Attempt);
    }

    private static LauncherStatusSnapshot CreateSnapshot(string? gamePath, string? exeName, bool isInstalled)
    {
        var gameConfig = exeName is null
            ? null
            : new GameLauncherConfig { Version = "1.0.0", Name = exeName };
        var local = new LocalInstallationState
        {
            Kind = isInstalled ? LocalInstallationStateKind.Valid : LocalInstallationStateKind.NotInstalled,
            GamePath = gamePath ?? "",
            GameConfig = gameConfig
        };
        var remote = new LauncherRemoteState
        {
            GameConfig = exeName is null
                ? null
                : new GameConfigResponse { GameLatestVersion = "1.0.0", GameStartExeName = exeName }
        };
        return new LauncherStatusSnapshot
        {
            RuntimeState = isInstalled ? LauncherRuntimeState.Ready : LauncherRuntimeState.NotInstalled,
            LocalGame = local,
            Remote = remote
        };
    }

    private sealed class StubLaunchService : IGameLaunchService
    {
        public GameLaunchResult Result { get; } = new GameLaunchResult.TargetUnavailable(GameLaunchTargetStatus.ExecutableNameEmpty, "");

        public Task<GameLaunchResult> StartAsync(GameOperationAttempt attempt, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result);
    }

    private sealed class StubDownloadService : IGameDownloadService
    {
        public bool IsRunning { get; set; }
        public bool IsPaused { get; set; }
        public event Action? IsRunningChanged;
        public GameDownloadResult InstallResult { get; } = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1);
        public GameDownloadResult RepairResult { get; } = new GameDownloadResult.Completed(GameOperation.Repair, 1);
        public GameDownloadResult ResumeResult { get; } = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1);
        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public DownloadStopReason? LastStopReason { get; private set; }

        public void RaiseIsRunningChanged() => IsRunningChanged?.Invoke();

        public Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken) =>
            Task.FromResult<long?>(4096L);

        public Task<GameDownloadResult> InstallOrUpdateAsync(
            GameOperationAttempt attempt, Action<GameOperationProgress> progress, CancellationToken cancellationToken = default) =>
            Task.FromResult(InstallResult);

        public Task<GameDownloadResult> RepairAsync(
            GameOperationAttempt attempt, Action<GameOperationProgress> progress, CancellationToken cancellationToken = default) =>
            Task.FromResult(RepairResult);

        public Task<GameDownloadResult?> ResumePersistedAsync(
            LauncherStatusSnapshot snapshot, Action<GameOperationProgress> progress, CancellationToken cancellationToken = default) =>
            Task.FromResult<GameDownloadResult?>(ResumeResult);

        public void Stop(DownloadStopReason reason) => LastStopReason = reason;
        public void Pause() => PauseCount++;
        public void Resume() => ResumeCount++;
    }

    private sealed class StubUninstallService : IGameUninstallService
    {
        public GameUninstallResult ValidateResult { get; } = new GameUninstallResult.Validated();
        public UninstallFootprint FootprintResult { get; } = new(1024, 256);
        public GameUninstallResult UninstallResult { get; } = new GameUninstallResult.Completed(new(10, 1024, []), null);
        public IReadOnlyList<UninstallProgress> ProgressUpdates { get; init; } = [];

        public Task<GameUninstallResult> ValidateAsync(string gamePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(ValidateResult);

        public Task<UninstallFootprint> MeasureFootprintAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken = default) =>
            Task.FromResult(FootprintResult);

        public Task<GameUninstallResult> UninstallAsync(
            GameOperationAttempt attempt,
            UninstallScope scope,
            Action<UninstallProgress> progress,
            CancellationToken cancellationToken = default)
        {
            foreach (var update in ProgressUpdates)
            {
                progress(update);
            }

            return Task.FromResult(UninstallResult);
        }
    }

    private sealed class StubProcessTracker : IGameProcessTracker
    {
        public event Action? TrackedProcessExited { add { } remove { } }
        public bool HasLiveTrackedProcess { get; set; }
        public GameLaunchExitInfo? LastExit => null;
        public IReadOnlyList<string> RunningProcesses { get; init; } = [];
        public GameProcessTerminationResult TerminateResult { get; init; } =
            new(GameProcessTerminationStatus.NotRunning, [], []);
        public int FindCalls { get; private set; }
        public int TerminateCalls { get; private set; }

        public void Register(GameProcess process) { }

        public Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
            RunningGameQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FindCalls++;
            return Task.FromResult(RunningProcesses);
        }

        public Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
            RunningGameQuery query, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TerminateCalls++;
            return Task.FromResult(TerminateResult);
        }
    }
}
