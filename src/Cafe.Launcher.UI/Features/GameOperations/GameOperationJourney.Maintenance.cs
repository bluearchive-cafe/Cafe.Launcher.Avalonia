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
    /// <summary>刷新启动器状态并向用户报告是否存在可用的游戏更新。</summary>
    public async Task CheckForUpdateAsync(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return;
        }

        await RunBusyAsync("Game update check failed.", GameIssueKind.UpdateCheck, async () =>
        {
            await RequestRefresh(GameOperationsRefreshMode.SkipPersistedResume);
            ReportUpdateCheck(host.CurrentSnapshot ?? snapshot);
        });
    }

    /// <summary>为已安装的游戏创建桌面快捷方式并报告结果。</summary>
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
        await RunBusyAsync("Desktop shortcut creation failed.", GameIssueKind.Shortcut, async () =>
        {
            var result = await shortcutService.CreateDesktopShortcutAsync(snapshot);
            switch (result.Status)
            {
                case GameShortcutStatus.Created:
                    ResolveIssue(GameIssueKind.Shortcut);
                    snackbarService.Show(localizer.T(LocalizationKeys.GameShortcutCreated), MessageSeverity.Success);
                    break;
                case GameShortcutStatus.UnsupportedPlatform:
                    snackbarService.Show(localizer.T(LocalizationKeys.GameShortcutUnsupported), MessageSeverity.Warning);
                    break;
                case GameShortcutStatus.GameNotResolved:
                    ReportIssue(localizer.T(LocalizationKeys.GameShortcutTargetMissing), $"Shortcut: {result.Status}", GameIssueKind.Shortcut);
                    break;
                case GameShortcutStatus.Failed:
                    ReportIssue(localizer.T(LocalizationKeys.GameShortcutFailed), $"Shortcut: {result.Status}", GameIssueKind.Shortcut);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(snapshot), result.Status, null);
            }
        });
    }

    /// <summary>在系统文件管理器中打开已安装的游戏目录。</summary>
    public bool OpenGameFolder(LauncherStatusSnapshot snapshot)
    {
        if (!PrepareShellOnly(snapshot))
        {
            return false;
        }

        try
        {
            if (shortcutService.TryOpenGameFolder(snapshot))
            {
                ResolveIssue(GameIssueKind.Folder);
                return true;
            }
            ReportIssue(localizer.T(LocalizationKeys.GameFolderMissing), "GameFolderMissing", GameIssueKind.Folder);
        }
        catch (Exception exception)
        {
            ReportIssue(localizer.T(LocalizationKeys.GameFolderMissing), ErrorDiagnostics.Describe(exception), GameIssueKind.Folder);
            _ = errorHandling.RecordAsync("Opening the game folder failed.", exception);
        }
        return false;
    }

    /// <summary>执行游戏安装或更新流程并呈现最终结果。</summary>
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
            // 在当前操作生命周期内顺带创建快捷方式；快捷方式创建失败不影响安装成功结果。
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

    /// <summary>执行已确认的修复流程，并在完成后刷新启动器状态。</summary>
    public async Task RepairAsync(LauncherStatusSnapshot snapshot)
    {
        using var operation = TryBeginOperation();
        if (operation is null)
        {
            return;
        }

        // 用户已经在确认框上点过确认：此时状态若又变得不允许，必须给可见反馈。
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
            await errorHandling.RecordAsync("Game repair failed.", exception);
            result = new GameOperationResult { Message = localizer.T(LocalizationKeys.GameTaskSystemFailure), ErrorCode = GameOperationErrorCode.System };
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
    /// 执行卸载预检；预检失败时就地提示执行层给出的具体原因并返回 <see langword="null"/>，
    /// 调用方收到 <see langword="null"/> 后直接中止流程，无需重复提示。
    /// </summary>
    public async Task<GameOperationResult?> ValidateUninstallAsync(LauncherStatusSnapshot snapshot)
    {
        if (GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Decision
            == GameOperationDecision.RejectedForCurrentState)
        {
            ShowOperationUnavailable();
            return null;
        }
        GameOperationResult validation;
        try
        {
            validation = uninstallResultFormatter.Format(await executor.ValidateUninstallAsync(snapshot.LocalGame.GamePath));
        }
        catch (Exception exception)
        {
            ReportIssue(localizer.T(LocalizationKeys.UninstallFailureGeneric), ErrorDiagnostics.Describe(exception), GameIssueKind.Uninstall);
            await errorHandling.RecordAsync("Uninstall validation failed.", exception);
            return null;
        }
        if (validation.Success)
        {
            ResolveIssue(GameIssueKind.Uninstall);
            return validation;
        }

        if (string.IsNullOrWhiteSpace(validation.Message))
        {
            ShowOperationUnavailable();
        }
        else
        {
            ReportIssue(validation.Message, $"Uninstall: {validation.ErrorCode}", GameIssueKind.Uninstall);
        }

        return null;
    }

    /// <summary>
    /// 测量游戏目录与可选受管兼容环境的实际占用大小，供确认框展示；与卸载删除目标同源。
    /// </summary>
    public async Task<UninstallFootprint?> MeasureUninstallFootprintAsync(LauncherStatusSnapshot snapshot)
    {
        try
        {
            return await executor.MeasureUninstallFootprintAsync(snapshot);
        }
        catch (Exception exception)
        {
            // 目标可能在文件管理器中发生变化。估算失败不影响卸载时的独立预检。
            await ErrorDiagnostics.RecordAsync(diagnostics, "GameUninstall", "Measuring uninstall size failed.", exception);
            return null;
        }
    }

    /// <summary>负责卸载准入与预检：先弹出确认框，再异步测量占用空间并回填展示。</summary>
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

    /// <summary>执行已确认的卸载流程，并在完成后刷新启动器状态。</summary>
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
                await ErrorDiagnostics.RecordAsync(diagnostics, "GameUninstall", "Refreshing launcher state after uninstall failed.", exception);
            }
            host.Present(new GameOperationPresentation.UninstallCompleted(result));
            return result;
        }
        catch (Exception exception)
        {
            // 与执行层同一口径：异常原文只进日志，界面只说本地化的原因与下一步。
            await ErrorDiagnostics.RecordAsync(diagnostics, "GameUninstall", "Game uninstall failed.", exception);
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
