using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public void DownloadRunningChanged_FromWorkerThread_NotifiesOnUiThread()
    {
        var executor = new ThreadAwareGameOperationExecutor();
        using var context = CreateContext(executor);
        bool? notificationHasUiAccess = null;
        context.ViewModel.Operations.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(GameOperationsViewModel.IsDownloadRunning))
            {
                notificationHasUiAccess = Dispatcher.UIThread.CheckAccess();
            }
        };

        var worker = Task.Run(() => executor.SetDownloadRunning(true));
        Assert.True(worker.Wait(TimeSpan.FromSeconds(5)));

        Assert.Null(notificationHasUiAccess);
        Dispatcher.UIThread.RunJobs();
        Assert.True(notificationHasUiAccess);
        Assert.True(context.ViewModel.Operations.IsDownloadRunning);
    }

    [AvaloniaFact]
    public void DownloadRunningChanged_WhenNewerStateArrives_DropsStaleWorkerNotification()
    {
        var executor = new ThreadAwareGameOperationExecutor();
        using var context = CreateContext(executor);
        using var workerRaisedNotification = new ManualResetEventSlim();
        using var completeWorker = new ManualResetEventSlim();
        var notificationCount = 0;
        context.ViewModel.Operations.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(GameOperationsViewModel.IsDownloadRunning))
            {
                notificationCount++;
            }
        };

        var worker = Task.Run(() =>
        {
            executor.SetDownloadRunning(true);
            workerRaisedNotification.Set();
            completeWorker.Wait();
        });
        Assert.True(workerRaisedNotification.Wait(TimeSpan.FromSeconds(5)));
        executor.SetDownloadRunning(false);
        completeWorker.Set();
        Assert.True(worker.Wait(TimeSpan.FromSeconds(5)));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, notificationCount);
        Assert.False(context.ViewModel.Operations.IsDownloadRunning);
    }

    [AvaloniaFact]
    public void DownloadRunningChanged_AfterOperationsDisposed_IgnoresStaleJourneyCallback()
    {
        var executor = new ThreadAwareGameOperationExecutor();
        using var context = CreateContext(executor);
        var notificationCount = 0;
        context.ViewModel.Operations.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(GameOperationsViewModel.IsDownloadRunning))
            {
                notificationCount++;
            }
        };

        context.ViewModel.Operations.Dispose();
        context.ViewModel.Operations.Dispose();
        executor.RaiseStaleRunningChanged();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0, notificationCount);
    }

    [AvaloniaFact]
    public void ApplyProgress_FromWorkerThread_QueuesUiUpdate()
    {
        using var context = CreateContext();
        var worker = Task.Run(() => context.ViewModel.Operations.ApplyProgress(new GameOperationProgress
        {
            OperationKind = GameOperationKind.Download,
            Stage = GameOperationStage.Downloading,
            Progress = 50
        }));
        Assert.True(worker.Wait(TimeSpan.FromSeconds(5)));
        Assert.False(context.ViewModel.Operations.IsProgressPanelVisible);

        Dispatcher.UIThread.RunJobs();

        Assert.True(context.ViewModel.Operations.IsProgressPanelVisible);
        Assert.Equal(50, context.ViewModel.Operations.ProgressValue);
    }

    private sealed class ThreadAwareGameOperationExecutor : IGameOperationExecutor
    {
        private bool isDownloadRunning;
        private Action? isRunningChanged;
        private Action? staleIsRunningChanged;

        public bool IsDownloadRunning => isDownloadRunning;
        public bool IsPaused => false;

        public event Action? IsRunningChanged
        {
            add
            {
                isRunningChanged += value;
                staleIsRunningChanged = value;
            }
            remove => isRunningChanged -= value;
        }

        public void SetDownloadRunning(bool value)
        {
            isDownloadRunning = value;
            isRunningChanged?.Invoke();
        }

        public void RaiseStaleRunningChanged() => staleIsRunningChanged?.Invoke();

        public Task<long?> GetInstallDownloadSizeAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken) =>
            Task.FromResult<long?>(null);

        public Task<GameLaunchResult> LaunchAsync(
            GameOperationAttempt attempt,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<GameOperationResult> InstallOrUpdateAsync(
            GameOperationAttempt attempt,
            Action<GameOperationProgress> progress,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<GameOperationResult> RepairAsync(
            GameOperationAttempt attempt,
            Action<GameOperationProgress> progress) =>
            throw new NotSupportedException();
        public Task<GameOperationResult?> ResumePersistedAsync(
            LauncherStatusSnapshot snapshot,
            Action<GameOperationProgress> progress,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<GameOperationResult> ValidateUninstallAsync(string gamePath) =>
            throw new NotSupportedException();
        public Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot) =>
            throw new NotSupportedException();
        public Task<GameOperationResult> UninstallAsync(
            GameOperationAttempt attempt,
            UninstallScope scope,
            Action<GameOperationProgress> progress) =>
            throw new NotSupportedException();

        public void Stop(DownloadStopReason reason)
        {
        }

        public void Pause()
        {
        }

        public void Resume()
        {
        }

        public Task<IReadOnlyList<string>?> FindRunningGameProcessesAsync(
            LauncherStatusSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GameProcessTerminationResult?> TerminateGameAsync(
            LauncherStatusSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
