using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 自更新的表现层状态机与终点：管理单份在途下载/校验（代次隔离、取消与关窗排空），
/// 并把启动、进度与终局直接映射到更新对话框、toast、错误管道与正常关窗。
/// </summary>
internal sealed class ShellSelfUpdateFlow : IDisposable
{
    private readonly ILauncherSelfUpdateService selfUpdateService;
    private readonly ILauncherUpdateApplier updateApplier;
    private readonly LauncherUpdateDialogViewModel updateDialog;
    private readonly ToastService toastService;
    private readonly LocalizationService localizer;
    private readonly IErrorHandlingService errorHandling;
    private readonly Action requestShutdown;
    private readonly Lock stateLock = new();
    private readonly List<Task> inFlightTasks = [];
    private readonly CancellationTokenSource lifetimeCts = new();
    private CancellationTokenSource? preparationCts;
    private long runVersion;
    private bool disposed;

    /// <summary>Gets the verified preparation awaiting <see cref="Apply"/>, if any.</summary>
    internal LauncherSelfUpdatePreparation? PendingPreparation { get; private set; }

    public ShellSelfUpdateFlow(
        ILauncherSelfUpdateService selfUpdateService,
        ILauncherUpdateApplier updateApplier,
        DialogsViewModel dialogs,
        ToastService toastService,
        LocalizationService localizer,
        IErrorHandlingService errorHandling,
        WindowChromeViewModel windowChrome)
        : this(
            selfUpdateService,
            updateApplier,
            dialogs.LauncherUpdate,
            toastService,
            localizer,
            errorHandling,
            windowChrome.RequestShutdown)
    {
    }

    internal ShellSelfUpdateFlow(
        ILauncherSelfUpdateService selfUpdateService,
        ILauncherUpdateApplier updateApplier,
        LauncherUpdateDialogViewModel updateDialog,
        ToastService toastService,
        LocalizationService localizer,
        IErrorHandlingService errorHandling,
        Action requestShutdown)
    {
        this.selfUpdateService = selfUpdateService;
        this.updateApplier = updateApplier;
        this.updateDialog = updateDialog;
        this.toastService = toastService;
        this.localizer = localizer;
        this.errorHandling = errorHandling;
        this.requestShutdown = requestShutdown;
    }

    /// <summary>Starts a download-and-verify run for the release the user confirmed.</summary>
    public void Begin(string version, IReadOnlyList<ReleaseFile> files)
    {
        CancellationTokenSource? previousCts;
        CancellationTokenSource runCts;
        long versionNumber;
        lock (stateLock)
        {
            if (disposed)
            {
                return;
            }

            versionNumber = ++runVersion;
            previousCts = preparationCts;
            runCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCts.Token);
            preparationCts = runCts;
            PendingPreparation = null;
        }

        CancelSafely(previousCts);

        var task = RunAsync(version, files, runCts, versionNumber);
        if (!task.IsCompleted)
        {
            lock (stateLock)
            {
                inFlightTasks.Add(task);
            }

            _ = task.ContinueWith(
                static (completed, state) =>
                {
                    var self = (ShellSelfUpdateFlow)state!;
                    lock (self.stateLock)
                    {
                        self.inFlightTasks.Remove(completed);
                    }
                },
                this,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    /// <summary>Hands the verified package to the helper, then exits through the normal close path.</summary>
    public void Apply()
    {
        // 与下载失败不同：没有就绪包时的“应用”是无人可应的按钮事件，保持沉默；
        // helper 拒收才是用户可见的失败。
        var preparation = PendingPreparation;
        if (preparation is null || preparation.Status != LauncherSelfUpdatePreparationStatus.Ready)
        {
            return;
        }

        if (!updateApplier.TryStartApply(preparation))
        {
            updateDialog.MarkFailed();
            toastService.ShowError(localizer.T(LocalizationKeys.LauncherUpdateApplyFailed));
            return;
        }

        PendingPreparation = null;
        // 主进程必须退出，helper 才能替换文件；走正常关窗路径保存窗口与设置。
        requestShutdown();
    }

    /// <summary>Cancels the in-flight preparation; the run resets the dialog on cancellation.</summary>
    public void Cancel()
    {
        CancellationTokenSource? cts;
        lock (stateLock)
        {
            cts = preparationCts;
        }

        CancelSafely(cts);
    }

    /// <summary>Waits up to <paramref name="timeout"/> for any in-flight preparation to settle.</summary>
    public async Task WaitForInFlightAsync(TimeSpan timeout)
    {
        Task[] tasks;
        lock (stateLock)
        {
            if (inFlightTasks.Count == 0)
            {
                return;
            }

            tasks = [.. inFlightTasks];
        }

        var allTasks = Task.WhenAll(tasks);
        if (allTasks.IsCompleted)
        {
            return;
        }

        using var timeoutCts = new CancellationTokenSource();
        var delayTask = Task.Delay(timeout, timeoutCts.Token);
        var completed = await Task.WhenAny(allTasks, delayTask).ConfigureAwait(false);
        if (ReferenceEquals(completed, allTasks))
        {
            await timeoutCts.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Clears helper copies left by a previous session before the shell starts.</summary>
    public void CleanupAbandonedHelpers()
    {
        if (OperatingSystem.IsWindows())
        {
            updateApplier.CleanupAbandonedHelperDirectories();
        }
    }

    /// <summary>Cancels the in-flight run and releases lifetime resources.</summary>
    public void Dispose()
    {
        lock (stateLock)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
        }

        Cancel();
        CancelSafely(lifetimeCts);
        lifetimeCts.Dispose();
    }

    private bool IsCurrentVersion(long versionNumber)
    {
        lock (stateLock)
        {
            return versionNumber == runVersion;
        }
    }

    private static void CancelSafely(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task RunAsync(
        string version,
        IReadOnlyList<ReleaseFile> files,
        CancellationTokenSource runCts,
        long versionNumber)
    {
        var token = runCts.Token;
        if (IsCurrentVersion(versionNumber))
        {
            updateDialog.BeginApply();
        }

        try
        {
            // Progress<T> 把回调投递回 Begin 被调用时捕获的上下文，对话框更新因此
            // 始终在 UI 线程上运行——这里的 await 不得加 ConfigureAwait(false)。
            var progress = new Progress<LauncherUpdateProgress>(update =>
            {
                if (IsCurrentVersion(versionNumber))
                {
                    updateDialog.ReportProgress(update.Fraction, update.BytesPerSecond);
                }
            });
            var preparation = await selfUpdateService
                .PrepareAsync(files, version, progress, token)
                .ConfigureAwait(true);
            if (token.IsCancellationRequested || !IsCurrentVersion(versionNumber))
            {
                // PrepareAsync 在取消或被新一轮取代后正常返回的窄竞态：不写终态，也不覆盖新一轮。
                return;
            }

            if (preparation.Status == LauncherSelfUpdatePreparationStatus.Ready)
            {
                lock (stateLock)
                {
                    if (versionNumber != runVersion)
                    {
                        return;
                    }

                    PendingPreparation = preparation;
                }

                updateDialog.MarkReady(preparation.Target is
                    LauncherUpdateTarget.LinuxDeb or LauncherUpdateTarget.LinuxRpm or LauncherUpdateTarget.LinuxArch);
                return;
            }

            updateDialog.MarkFailed();
            var errorKey = preparation.FailureKind == LauncherSelfUpdateFailureKind.UrlRejected
                ? LocalizationKeys.LauncherUpdateDownloadBlocked
                : LocalizationKeys.LauncherUpdateDownloadFailed;
            toastService.ShowError(localizer.T(errorKey));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (IsCurrentVersion(versionNumber))
            {
                updateDialog.ResetApply();
            }
        }
        catch (Exception exception)
        {
            if (IsCurrentVersion(versionNumber))
            {
                updateDialog.MarkFailed();
                _ = errorHandling.HandleErrorAsync("Launcher self-update failed.", exception,
                    new ErrorHandlingOptions { ToastMessage = localizer.T(LocalizationKeys.LauncherUpdateDownloadFailed) });
            }
        }
        finally
        {
            lock (stateLock)
            {
                if (ReferenceEquals(preparationCts, runCts))
                {
                    preparationCts = null;
                }
            }

            runCts.Dispose();
        }
    }
}
