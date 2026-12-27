using System;
using System.IO;
using Cafe.Launcher.Core.Helpers;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal sealed partial class GameOperationJourney
{
    /// <summary>Executes the stop after the confirmation flow has completed.</summary>
    public void PerformStop()
    {
        executor.Stop(DownloadStopReason.UserRequested);
    }

    /// <summary>Attempts to continue a persisted download while respecting cancellation.</summary>
    public async Task ResumePersistedAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken)
    {
        using var operation = TryBeginOperation();
        if (operation is null)
        {
            return;
        }

        if (host.IsBusy)
        {
            return;
        }

        var started = 0;
        GameOperationResult? completed = null;
        try
        {
            host.Present(new GameOperationPresentation.Busy(true));
            var result = await executor.ResumePersistedAsync(
                snapshot,
                progress =>
                {
                    if (Interlocked.CompareExchange(ref started, 1, 0) == 0)
                    {
                        host.Present(new GameOperationPresentation.Preparing(progress.OperationKind, Automatic: true));
                    }
                    host.Present(new GameOperationPresentation.Progress(progress));
                },
                cancellationToken);
            if (result is null)
            {
                return;
            }

            if (Volatile.Read(ref started) == 0)
            {
                var kind = result.Operation == GameOperation.Repair ? GameOperationKind.Repair : GameOperationKind.Download;
                host.Present(new GameOperationPresentation.Preparing(kind, Automatic: true));
            }
            completed = downloadResultFormatter.Format(result);
            await RefreshAfterTaskAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (Volatile.Read(ref started) != 0) completed = new GameOperationResult { Message = localizer.T(LocalizationKeys.OperationStopped), ErrorCode = GameOperationErrorCode.Stopped };
        }
        catch (Exception exception)
        {
            await errorHandling.HandleErrorAsync("Persisted game download resume failed.", exception,
                new ErrorHandlingOptions { ShowToast = false });
            if (Volatile.Read(ref started) != 0) completed = new GameOperationResult { Message = localizer.F(LocalizationKeys.GameInstallOrUpdateFailed, exception.Message), ErrorCode = GameOperationErrorCode.System };
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
        }
        if (completed is not null) await ShowOperationResultAsync(completed);
    }

    /// <summary>Stops the active workflow, optionally clearing its persisted checkpoint.</summary>
    public void Stop(DownloadStopReason reason)
    {
        executor.Stop(reason);
    }

    /// <summary>Pauses the active download workflow.</summary>
    public void Pause()
    {
        executor.Pause();
    }

    /// <summary>Resumes the active download workflow.</summary>
    public void Resume()
    {
        executor.Resume();
    }

    private async Task<GameOperationResult?> RunInstallOrUpdateAttemptAsync(LauncherStatusSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return null;
        }

        var refreshHandled = false;
        var taskStarted = false;
        try
        {
            // 允许集只读策略表；拒绝后「对用户意味着什么」仍按状态就地分流——
            // 损坏给修复入口，IO/远端失败重读状态，其余状态报不可用（ADR-027）。
            var admission = GameOperationAttempt.Evaluate(GameOperation.InstallOrUpdate, snapshot);
            if (admission.Attempt is not { } attempt)
            {
                switch (snapshot.RuntimeState)
                {
                    case LauncherRuntimeState.Corrupted:
                        host.Present(new GameOperationPresentation.RepairConfirmation(localizer.T(LocalizationKeys.RepairWarning)));
                        return null;
                    case LauncherRuntimeState.IoFailure or LauncherRuntimeState.RemoteUnavailable:
                        refreshHandled = await RequestRefresh(GameOperationsRefreshMode.Normal);
                        return null;
                    default:
                        // 快照过期：旧安装结果仍可见时，当前状态可能已经变为 Ready。
                        // 拒绝必须报出来（ADR-027/029），同时保留旧结果。
                        ShowOperationUnavailable();
                        return null;
                }
            }

            // 装之前先说清楚「这次只会下清单里那部分」（2026-09-29 反馈轮）：卸载只删清单
            // 文件，重启安装时目录里往往还留着游戏自行下载的一大片，而清单里没有它们——
            // 于是用户看到的是「忙活一下就装好了」，因为他以为被删掉的东西其实从没被删过。
            host.Present(new GameOperationPresentation.Preparing());
            taskStarted = true;
            NotifyInstallOverExistingContent(snapshot);

            var outcome = await executor.InstallOrUpdateAsync(attempt,
                progress => host.Present(new GameOperationPresentation.Progress(progress)), cancellationToken);
            var result = downloadResultFormatter.Format(outcome);
            refreshHandled = await RefreshAfterTaskAsync();
            return result;
        }
        catch (Exception exception)
        {
            await errorHandling.HandleErrorAsync("Game install/update failed.", exception,
                new ErrorHandlingOptions
                {
                    ShowToast = !taskStarted,
                    ToastMessage = localizer.F(LocalizationKeys.GameInstallOrUpdateFailed, exception.Message)
                });
            if (!taskStarted) return null;
            return new GameOperationResult
            {
                Success = false,
                Message = localizer.F(LocalizationKeys.GameInstallOrUpdateFailed, exception.Message),
                ErrorCode = GameOperationErrorCode.System
            };
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
            if (!refreshHandled)
            {
                ApplySnapshotSafe(snapshot);
            }
        }
    }

}
