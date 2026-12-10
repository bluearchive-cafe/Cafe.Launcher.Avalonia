using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>How an in-app self-update preparation run ended.</summary>
internal enum ShellSelfUpdateOutcome
{
    /// <summary>The staged package is verified and ready to apply.</summary>
    Ready,

    /// <summary>Verification or preparation failed; the release-page fallback applies.</summary>
    DownloadFailed,

    /// <summary>
    /// The update target resolved to a local or private address (a hosts entry or DNS
    /// hijack pointing at 127.0.0.1), so the download never started. Reported separately
    /// because it names a cause the user can fix, unlike a generic network failure.
    /// </summary>
    DownloadBlocked,

    /// <summary>The user or the shell lifetime cancelled the run; the dialog returns to neutral.</summary>
    Cancelled,

    /// <summary>An unexpected exception escaped the run; the error pipeline should report it.</summary>
    UnexpectedError
}

/// <summary>What happened when the shell tried to hand a ready package to the helper.</summary>
internal enum ShellSelfUpdateApplyResult
{
    /// <summary>No verified preparation is pending; requesting apply is a no-op.</summary>
    NotReady,

    /// <summary>The helper refused the package; the dialog reports the failure.</summary>
    StartFailed,

    /// <summary>The helper owns the package now; the shell must shut down so it can apply.</summary>
    Started
}

/// <summary>
/// The shell's in-app self-update state machine (AUD-ARCH-001): one pending preparation
/// and its cancellation token, from the confirmed release to the moment the helper takes
/// over. The coordinator knows nothing about dialogs, toasts, or localization — it raises
/// narrow outcome events and the shell lifecycle maps them onto presentation and shutdown.
/// A re-run replaces the previous run; the shell lifetime token (linked into every run)
/// cancels whatever is in flight when the window closes.
/// </summary>
internal sealed class ShellSelfUpdateCoordinator : IDisposable
{
    private readonly ILauncherSelfUpdateService selfUpdateService;
    private readonly ILauncherUpdateApplier updateApplier;
    private readonly CancellationToken lifetimeToken;
    private readonly Lock stateLock = new();
    private readonly List<Task> inFlightTasks = [];
    private CancellationTokenSource? preparationCts;
    private long runVersion;

    /// <summary>Raised synchronously when a run starts, before the first await.</summary>
    public event Action? PreparationStarted;

    /// <summary>Raised on the captured UI context as download progress arrives.</summary>
    public event Action<LauncherUpdateProgress>? ProgressReported;

    /// <summary>Raised once when a run reaches a terminal outcome.</summary>
    public event Action<ShellSelfUpdateOutcome, Exception?>? Finished;

    /// <summary>Gets the verified preparation awaiting <see cref="TryApplyPending"/>, if any.</summary>
    public LauncherSelfUpdatePreparation? PendingPreparation { get; private set; }

    /// <summary>Initializes the coordinator with the services it drives and the shell lifetime token.</summary>
    public ShellSelfUpdateCoordinator(
        ILauncherSelfUpdateService selfUpdateService,
        ILauncherUpdateApplier updateApplier,
        CancellationToken lifetimeToken)
    {
        this.selfUpdateService = selfUpdateService;
        this.updateApplier = updateApplier;
        this.lifetimeToken = lifetimeToken;
    }

    /// <summary>Starts a download-and-verify run; outcomes arrive through <see cref="Finished"/>.</summary>
    public void Begin(string version, IReadOnlyList<ReleaseFile> files)
    {
        CancellationTokenSource? previousCts;
        CancellationTokenSource runCts;
        long versionNumber;
        lock (stateLock)
        {
            versionNumber = ++runVersion;
            previousCts = preparationCts;
            runCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken);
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
                    var self = (ShellSelfUpdateCoordinator)state!;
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

    /// <summary>Cancels the in-flight run, if any; the run reports <see cref="ShellSelfUpdateOutcome.Cancelled"/>.</summary>
    public void CancelPreparation()
    {
        CancellationTokenSource? cts;
        lock (stateLock)
        {
            cts = preparationCts;
        }

        CancelSafely(cts);
    }

    /// <summary>Waits up to <paramref name="timeout"/> for in-flight preparation runs to settle.</summary>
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

    /// <summary>
    /// Hands a ready preparation to the apply seam. Not-ready requests stay silent —
    /// there is nothing to report about a button press for an absent package.
    /// </summary>
    public ShellSelfUpdateApplyResult TryApplyPending()
    {
        var preparation = PendingPreparation;
        if (preparation is null || preparation.Status != LauncherSelfUpdatePreparationStatus.Ready)
        {
            return ShellSelfUpdateApplyResult.NotReady;
        }

        if (!updateApplier.TryStartApply(preparation))
        {
            return ShellSelfUpdateApplyResult.StartFailed;
        }

        PendingPreparation = null;
        return ShellSelfUpdateApplyResult.Started;
    }

    /// <summary>Cancels the in-flight run; each run disposes its own token source in its finally block.</summary>
    public void Dispose() => CancelPreparation();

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
            PreparationStarted?.Invoke();
        }

        try
        {
            // Progress<T> 把回调投递回 Begin 被调用时捕获的上下文，事件处理器因此
            // 始终在 UI 线程上运行——这里的 await 不得加 ConfigureAwait(false)。
            var progress = new Progress<LauncherUpdateProgress>(update =>
            {
                if (IsCurrentVersion(versionNumber))
                {
                    ProgressReported?.Invoke(update);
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

                Finished?.Invoke(ShellSelfUpdateOutcome.Ready, null);
                return;
            }

            Finished?.Invoke(
                preparation.FailureKind == LauncherSelfUpdateFailureKind.UrlRejected
                    ? ShellSelfUpdateOutcome.DownloadBlocked
                    : ShellSelfUpdateOutcome.DownloadFailed,
                null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (IsCurrentVersion(versionNumber))
            {
                Finished?.Invoke(ShellSelfUpdateOutcome.Cancelled, null);
            }
        }
        catch (Exception exception)
        {
            if (IsCurrentVersion(versionNumber))
            {
                Finished?.Invoke(ShellSelfUpdateOutcome.UnexpectedError, exception);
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
