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
    /// <summary>Refreshes launcher state and reports whether a game update is available.</summary>
    public async Task CheckForUpdateAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await RunBusyAsync("Game update check failed.", LocalizationKeys.GameCheckUpdateFailed, async () =>
        {
            await RequestRefresh(GameOperationsRefreshMode.SkipPersistedResume);
            ReportUpdateCheck(host.CurrentSnapshot ?? snapshot);
        });
    }

    /// <summary>Creates the desktop shortcut for the installed game and reports the outcome.</summary>
    public async Task CreateDesktopShortcutAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await CreateDesktopShortcutCoreAsync(snapshot);
    }

    private async Task CreateDesktopShortcutCoreAsync(LauncherStatusSnapshot snapshot)
    {
        await RunBusyAsync("Desktop shortcut creation failed.", LocalizationKeys.GameShortcutFailed, async () =>
        {
            var result = await shortcutService.CreateDesktopShortcutAsync(snapshot);
            switch (result.Status)
            {
                case GameShortcutStatus.Created:
                    toastService.ShowSuccess(localizer.T(LocalizationKeys.GameShortcutCreated));
                    break;
                case GameShortcutStatus.UnsupportedPlatform:
                    toastService.ShowWarning(localizer.T(LocalizationKeys.GameShortcutUnsupported));
                    break;
                case GameShortcutStatus.GameNotResolved:
                    toastService.ShowWarning(localizer.T(LocalizationKeys.GameShortcutTargetMissing));
                    break;
                case GameShortcutStatus.Failed:
                    toastService.ShowError(localizer.F(LocalizationKeys.GameShortcutFailed, result.Detail));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(snapshot), result.Status, null);
            }
        });
    }

    /// <summary>Opens the installed game folder in the platform file manager.</summary>
    public void OpenGameFolder(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        try
        {
            if (!shortcutService.TryOpenGameFolder(snapshot))
            {
                toastService.ShowWarning(localizer.T(LocalizationKeys.GameFolderMissing));
            }
        }
        catch (Exception exception)
        {
            _ = errorHandling.HandleErrorAsync("Opening the game folder failed.", exception,
                new ErrorHandlingOptions { ToastMessage = localizer.F(LocalizationKeys.UnexpectedError, exception.Message) });
        }
    }

    /// <summary>Installs or updates the game and presents the terminal result.</summary>
    public async Task InstallOrUpdateAsync(LauncherStatusSnapshot snapshot, bool createDesktopShortcut = false)
    {
        using var operation = TryBeginOperation();
        if (operation is null)
        {
            return;
        }

        var result = await RunInstallOrUpdateAttemptAsync(snapshot);
        if (result is null)
        {
            return;
        }

        if (result.Success && createDesktopShortcut && !IsShuttingDown)
        {
            // Keep this follow-through inside the operation lifetime; shortcut failure cannot fail installation.
            var installed = host.CurrentSnapshot;
            if (installed is not null && GamePathValidator.PathComparer.Equals(installed.LocalGame.GamePath, snapshot.LocalGame.GamePath))
                await CreateDesktopShortcutCoreAsync(installed);
        }
        await ShowOperationResultAsync(result);
    }

    /// <summary>
    /// 请求修复：先过「当前状态还允许修复吗」的闸门，再经宿主打开确认框。闸门与确认后那道同址
    /// （见 <see cref="RepairAsync"/>），展示层不再各写一遍。
    /// </summary>
    public Task RequestRepairAsync(LauncherStatusSnapshot snapshot)
    {
        if (IsShuttingDown || RejectRepairIfUnavailable(snapshot))
        {
            return Task.CompletedTask;
        }

        host.Present(new GameOperationPresentation.RepairConfirmation(localizer.T(LocalizationKeys.RepairWarning)));
        return Task.CompletedTask;
    }

    /// <summary>Runs a confirmed repair and refreshes launcher state afterward.</summary>
    public async Task RepairAsync(LauncherStatusSnapshot snapshot)
    {
        using var operation = TryBeginOperation();
        if (operation is null)
        {
            return;
        }

        // 用户已经在确认框上点过确认：此时状态若又变得不允许，必须给可见反馈（ADR-027）。
        // 这道闸门必须早于 PrepareOperation，否则拒绝也会启动任务呈现并覆盖上一项结果。
        var admission = GameOperationAttempt.Evaluate(GameOperation.Repair, snapshot);
        if (admission.Attempt is not { } attempt)
        {
            ShowOperationUnavailable();
            return;
        }

        if (!PrepareOperation(snapshot, GameOperationKind.Repair))
        {
            return;
        }

        var refreshHandled = false;
        GameOperationResult? result = null;
        try
        {
            var outcome = await executor.RepairAsync(attempt,
                progress => host.Present(new GameOperationPresentation.Progress(progress)));
            result = downloadResultFormatter.Format(outcome);
            refreshHandled = await RefreshAfterTaskAsync();
        }
        catch (Exception exception)
        {
            await errorHandling.HandleErrorAsync("Game repair failed.", exception,
                new ErrorHandlingOptions { ShowToast = false });
            result = new GameOperationResult { Message = localizer.F(LocalizationKeys.GameRepairFailed, exception.Message), ErrorCode = GameOperationErrorCode.System };
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
            if (!refreshHandled)
            {
                ApplySnapshotSafe(snapshot);
            }
        }
        if (result is not null) await ShowOperationResultAsync(result);
    }

    /// <summary>
    /// 预检失败时就地报出执行层给出的具体原因，并返回 null（ADR-029）：调用方拿到 null
    /// 即中止流程、无需再表态——拒绝在原地可见，与 ADR-027 对确认后拒绝的处理同构。
    /// </summary>
    public async Task<GameOperationResult?> ValidateUninstallAsync(LauncherStatusSnapshot snapshot)
    {
        if (GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Decision
            == GameOperationDecision.RejectedForCurrentState)
        {
            ShowOperationUnavailable();
            return null;
        }
        var validation = uninstallResultFormatter.Format(await executor.ValidateUninstallAsync(snapshot.LocalGame.GamePath));
        if (validation.Success)
        {
            return validation;
        }

        if (string.IsNullOrWhiteSpace(validation.Message))
        {
            ShowOperationUnavailable();
        }
        else
        {
            toastService.ShowWarning(validation.Message);
        }

        return null;
    }

    /// <summary>
    /// 游戏目录与可选受管兼容环境的实测大小（ADR-046），供确认框展示；与删除目标同源。
    /// </summary>
    public Task<UninstallFootprint> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot) =>
        executor.MeasureUninstallFootprintAsync(snapshot);

    /// <summary>Owns uninstall admission and preflight; emits confirmation before waiting for size measurement.</summary>
    public async Task RequestUninstallAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot)) return;
        var requestId = ++uninstallRequestId;
        host.Present(new GameOperationPresentation.Busy(true));
        GameOperationResult? validated;
        try
        {
            validated = await ValidateUninstallAsync(snapshot);
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
        }

        if (validated is null || IsShuttingDown || host.IsBusy) return;
        host.Present(new GameOperationPresentation.UninstallConfirmation(requestId, snapshot));
        var size = await MeasureUninstallFootprintAsync(snapshot);
        if (!IsShuttingDown)
            host.Present(new GameOperationPresentation.UninstallSize(requestId, size));
    }

    /// <summary>Runs a confirmed uninstall and refreshes launcher state afterward.</summary>
    public async Task<GameOperationResult> ConfirmUninstallAsync(LauncherStatusSnapshot snapshot, UninstallScope scope)
    {
        if (IsShuttingDown || host.IsBusy || IsDownloadRunning)
        {
            var rejected = uninstallResultFormatter.Format(new GameUninstallResult.Rejected());
            host.Present(new GameOperationPresentation.UninstallCompleted(rejected));
            return rejected;
        }

        var admission = GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot);
        if (admission.Attempt is not { } attempt)
        {
            var rejected = uninstallResultFormatter.Format(new GameUninstallResult.Rejected());
            host.Present(new GameOperationPresentation.UninstallCompleted(rejected));
            return rejected;
        }

        host.Present(new GameOperationPresentation.UninstallExecuting());
        host.Present(new GameOperationPresentation.Busy(true));
        try
        {
            host.Present(new GameOperationPresentation.Preparing());
            var outcome = await executor.UninstallAsync(attempt, scope,
                progress => host.Present(new GameOperationPresentation.Progress(progress)));
            var result = uninstallResultFormatter.Format(outcome);
            // 刷新失败不改写已经确定的删除终态；用户始终能在原表面查看实际结果。
            try
            {
                await RequestRefresh(GameOperationsRefreshMode.Normal);
            }
            catch (Exception exception)
            {
                await diagnostics.ErrorAsync("GameUninstall", "Refreshing launcher state after uninstall failed.", exception);
            }
            host.Present(new GameOperationPresentation.UninstallCompleted(result));
            return result;
        }
        catch (Exception exception)
        {
            // 与执行层同一口径：异常原文只进日志，界面只说本地化的原因与下一步。
            await diagnostics.ErrorAsync("GameUninstall", "Game uninstall failed.", exception);
            var failed = uninstallResultFormatter.GenericFailure();
            host.Present(new GameOperationPresentation.UninstallCompleted(failed));
            return failed;
        }
        finally
        {
            host.Present(new GameOperationPresentation.Busy(false));
        }
    }

}
