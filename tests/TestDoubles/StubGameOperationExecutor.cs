using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Testing;

/// <summary>
/// <see cref="IGameOperationExecutor"/>（internal）的共享测试替身，由两个测试工程通过
/// csproj Link 共用。记录每个操作的调用次数与 Stop 参数；操作结果、抛出异常、完成门
/// （TaskCompletionSource）均可配置。默认构造与各 ViewModel 测试原有 fake 一致：所有
/// 操作返回未成功的默认结果；<see cref="Succeeding"/> 与旅程测试原
/// RecordingOperationExecutor 一致：所有操作默认成功。<see cref="IsDownloadRunning"/>
/// 仅在值真正变化时触发 <see cref="IsRunningChanged"/>（与原 Debug/GameOperations 两个
/// ViewModel 测试的 fake 一致）。
/// </summary>
internal sealed class StubGameOperationExecutor : IGameOperationExecutor
{
    public long? InstallDownloadBytes { get; set; }
    public TaskCompletionSource<long?>? InstallSizeCompletion { get; set; }

    public Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken) =>
        InstallSizeCompletion?.Task ?? Task.FromResult(InstallDownloadBytes);

    private bool isDownloadRunning;

    /// <inheritdoc />
    public event Action? IsRunningChanged;

    /// <summary>仅读时表示当前下载运行状态；写时值变化会触发 <see cref="IsRunningChanged"/>。</summary>
    public bool IsDownloadRunning
    {
        get => isDownloadRunning;
        set
        {
            if (isDownloadRunning == value)
            {
                return;
            }

            isDownloadRunning = value;
            IsRunningChanged?.Invoke();
        }
    }

    /// <inheritdoc />
    public bool IsPaused { get; set; }

    public int LaunchCallCount { get; private set; }

    /// <summary>Most recent admitted installation snapshot.</summary>
    public LauncherStatusSnapshot? LastInstallSnapshot { get; private set; }

    public int InstallCallCount { get; private set; }

    public int RepairCallCount { get; private set; }

    public int ValidateUninstallCallCount { get; private set; }

    public int UninstallCallCount { get; private set; }

    /// <summary>Gets 最近一次卸载收到的范围；尚未调用过卸载时为 null。</summary>
    public UninstallScope? LastUninstallScope { get; private set; }

    public string? LastUninstallGamePath { get; private set; }

    public int ResumeCallCount { get; private set; }

    public int StopCallCount { get; private set; }

    public int FindRunningGameCallCount { get; private set; }

    public int TerminateGameCallCount { get; private set; }

    /// <summary>FindRunningGameProcessesAsync 的返回结果；null 表示扫描超时。</summary>
    public IReadOnlyList<string>? FindRunningGameResult { get; set; } = [];

    /// <summary>设置后 FindRunningGameProcessesAsync 抛出该异常。</summary>
    public Exception? FindRunningGameException { get; set; }

    /// <summary>TerminateGameAsync 的返回结果；null 表示操作超时。</summary>
    public GameProcessTerminationResult? TerminateGameResult { get; set; } =
        new(GameProcessTerminationStatus.NotRunning, [], []);

    /// <summary>设置后 TerminateGameAsync 抛出该异常。</summary>
    public Exception? TerminateGameException { get; set; }

    /// <summary>设置后 TerminateGameAsync 返回其 Task。</summary>
    public TaskCompletionSource<GameProcessTerminationResult?>? TerminateGameCompletion { get; set; }

    /// <summary>Gets 最近一次 Stop 收到的停止原因；尚未调用过 Stop 时为 null。</summary>
    public DownloadStopReason? LastStopReason { get; private set; }

    /// <summary>Launch 的返回结果，默认模拟目标不可用。</summary>
    public GameLaunchResult LaunchResult { get; set; } = new GameLaunchResult.TargetUnavailable(GameLaunchTargetStatus.ExecutableNameEmpty, "");

    /// <summary>最近一次 Launch 收到的快照。</summary>
    public LauncherStatusSnapshot? LastLaunchSnapshot { get; private set; }

    /// <summary>设置后 Launch 同步抛出该异常，用于验证旅程的错误处理路径。</summary>
    public Exception? LaunchException { get; set; }

    public GameDownloadResult InstallResult { get; set; } = new GameDownloadResult.Rejected(GameOperation.InstallOrUpdate);

    /// <summary>设置后 InstallOrUpdate 同步抛出该异常（与原 GameOperationsViewModel fake 一致）。</summary>
    public Exception? InstallException { get; set; }

    /// <summary>设置后 InstallOrUpdate 返回其 Task，用于把操作挂起在下载阶段。</summary>
    public TaskCompletionSource<GameDownloadResult>? InstallCompletion { get; set; }

    public GameDownloadResult RepairResult { get; set; } = new GameDownloadResult.Rejected(GameOperation.Repair);

    /// <summary>修复的可控完成门，用于验证取消请求与实际收尾的区别。</summary>
    public TaskCompletionSource<GameDownloadResult>? RepairCompletion { get; set; }

    public GameUninstallResult ValidateUninstallResult { get; set; } = new GameUninstallResult.Rejected();

    public GameUninstallResult UninstallResult { get; set; } = new GameUninstallResult.StorageFailed();

    /// <summary>设置后 Uninstall 同步抛出该异常，用于验证旅程的抛出路径。</summary>
    public Exception? UninstallException { get; set; }

    /// <summary>设置后 Uninstall 返回其 Task，用于把操作挂起在卸载阶段。</summary>
    public TaskCompletionSource<GameUninstallResult>? UninstallCompletion { get; set; }

    /// <summary>Resume 的返回结果；null 表示无可恢复的持久化工作。</summary>
    public GameDownloadResult? ResumeResult { get; set; }

    /// <summary>Optional first progress report for testing automatic resume presentation.</summary>
    public GameOperationProgress? ResumeProgress { get; set; }

    /// <summary>续传的可控完成门。</summary>
    public TaskCompletionSource<GameDownloadResult?>? ResumeCompletion { get; set; }

    /// <summary>创建所有操作默认成功（并带典型成功消息）的替身，供直接走成功路径的旅程测试使用。</summary>
    public static StubGameOperationExecutor Succeeding() => new()
    {
        LaunchResult = SuccessfulLaunch(),
        InstallResult = new GameDownloadResult.Completed(GameOperation.InstallOrUpdate, 1),
        RepairResult = new GameDownloadResult.Completed(GameOperation.Repair, 1),
        ValidateUninstallResult = new GameUninstallResult.Validated(),
        UninstallResult = new GameUninstallResult.Completed(new(0, 0, []), null)
    };

    public static GameLaunchResult.RuntimeCompleted SuccessfulLaunch(
        string runnerId = "",
        IReadOnlyList<string>? knownExeNames = null,
        ManifestValidationStatus checkStatus = ManifestValidationStatus.Passed) => new(
            new ManifestValidationResult(checkStatus),
            new GameLaunchRequest("BlueArchive", "BlueArchive.exe", "", []),
            null,
            new GameRuntimeLaunchResult(true, runnerId, null,
                new GameRuntimeDiagnosticSnapshot(runnerId, null, null, null, null, "BlueArchive", "BlueArchive.exe", ""), []),
            knownExeNames ?? []);

    /// <inheritdoc />
    public Task<GameLaunchResult> LaunchAsync(
        GameOperationAttempt attempt,
        CancellationToken cancellationToken = default)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.Launch);
        LastLaunchSnapshot = snapshot;
        LaunchCallCount++;
        if (LaunchException is not null)
        {
            throw LaunchException;
        }

        return Task.FromResult(LaunchResult);
    }

    /// <inheritdoc />
    public Task<GameDownloadResult> InstallOrUpdateAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.InstallOrUpdate);
        LastInstallSnapshot = snapshot;
        InstallCallCount++;
        if (InstallException is not null)
        {
            throw InstallException;
        }

        return InstallCompletion?.Task ?? Task.FromResult(InstallResult);
    }

    /// <inheritdoc />
    public Task<GameDownloadResult> RepairAsync(
        GameOperationAttempt attempt,
        Action<GameOperationProgress> progress)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.Repair);
        RepairCallCount++;
        return RepairCompletion?.Task ?? Task.FromResult(RepairResult);
    }

    /// <inheritdoc />
    public Task<GameDownloadResult?> ResumePersistedAsync(
        LauncherStatusSnapshot snapshot,
        Action<GameOperationProgress> progress,
        CancellationToken cancellationToken)
    {
        ResumeCallCount++;
        if (ResumeProgress is { } update) progress(update);
        return ResumeCompletion?.Task ?? Task.FromResult(ResumeResult);
    }

    /// <inheritdoc />
    public Task<GameUninstallResult> ValidateUninstallAsync(string gamePath)
    {
        ValidateUninstallCallCount++;
        return Task.FromResult(ValidateUninstallResult);
    }

    /// <summary>彻底清除会删除的两个目录的返回尺寸；默认全 0。</summary>
    public UninstallFootprint MeasureFootprintResult { get; set; }

    /// <summary>设置后测量返回其 Task，用于把测量挂在「统计中」状态。</summary>
    public TaskCompletionSource<UninstallFootprint>? MeasureFootprintCompletion { get; set; }

    /// <summary>测量被调用的次数。</summary>
    public int MeasureFootprintCallCount { get; private set; }

    /// <inheritdoc />
    public Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot)
    {
        MeasureFootprintCallCount++;
        return MeasureFootprintCompletion?.Task ?? Task.FromResult(MeasureFootprintResult);
    }

    /// <inheritdoc />
    public Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<GameOperationProgress> progress)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.Uninstall);
        UninstallCallCount++;
        LastUninstallScope = scope;
        LastUninstallGamePath = snapshot.LocalGame.GamePath;
        if (UninstallException is not null)
        {
            throw UninstallException;
        }

        return UninstallCompletion?.Task ?? Task.FromResult(UninstallResult);
    }

    /// <inheritdoc />
    public void Stop(DownloadStopReason reason)
    {
        StopCallCount++;
        LastStopReason = reason;
        IsDownloadRunning = false;
    }

    /// <inheritdoc />
    public void Pause() => IsPaused = true;

    /// <inheritdoc />
    public void Resume() => IsPaused = false;

    /// <inheritdoc />
    public Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        FindRunningGameCallCount++;
        if (FindRunningGameException is not null)
        {
            throw FindRunningGameException;
        }

        return Task.FromResult(FindRunningGameResult);
    }

    /// <inheritdoc />
    public Task<GameProcessTerminationResult?> TerminateGameAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        TerminateGameCallCount++;
        if (TerminateGameException is not null)
        {
            throw TerminateGameException;
        }

        return TerminateGameCompletion?.Task ?? Task.FromResult(TerminateGameResult);
    }
}
