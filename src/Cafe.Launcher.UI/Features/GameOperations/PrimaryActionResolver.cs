using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

internal enum PrimaryActionKind
{
    ShowTask,
    LaunchTaskResult,
    TerminateGame,
    StartGame,
    OpenInstallPreparation,
    InstallOrUpdate
}

internal readonly record struct PrimaryActionResolution(
    PrimaryActionKind Kind,
    string Text,
    string Icon,
    bool IsEnabled);

internal readonly record struct PrimaryActionContext(
    bool IsTaskExecuting,
    bool CanLaunchTaskResult,
    bool IsTaskResultOnPrimary,
    bool CanManageGame,
    bool IsGameSessionActive,
    LauncherRuntimeState? RuntimeState,
    string TaskActionText,
    string TaskTitle,
    string TaskIcon,
    string InstallButtonText,
    string InstallButtonIconKind);

/// <summary>
/// Pure primary CTA state machine for <see cref="GameOperationsViewModel"/>.
/// </summary>
internal static class PrimaryActionResolver
{
    public static PrimaryActionResolution ResolvePrimaryAction(
        in PrimaryActionContext context,
        LocalizationService localizer)
    {
        if (context.IsTaskExecuting)
        {
            return new PrimaryActionResolution(PrimaryActionKind.ShowTask, context.TaskActionText, context.TaskIcon, true);
        }

        if (context.CanLaunchTaskResult)
        {
            return new PrimaryActionResolution(PrimaryActionKind.LaunchTaskResult, localizer.T(LocalizationKeys.StartGame), "PlayCircle", true);
        }

        if (context.IsTaskResultOnPrimary)
        {
            return new PrimaryActionResolution(PrimaryActionKind.ShowTask, context.TaskTitle, context.TaskIcon, true);
        }

        var canManageGame = context.CanManageGame;
        if (context.IsGameSessionActive)
        {
            return new PrimaryActionResolution(PrimaryActionKind.TerminateGame, localizer.T(LocalizationKeys.TerminateGame), "StopCircleOutline", canManageGame);
        }

        return context.RuntimeState switch
        {
            LauncherRuntimeState.Ready => new PrimaryActionResolution(PrimaryActionKind.StartGame, localizer.T(LocalizationKeys.StartGame), "PlayCircle", canManageGame),
            LauncherRuntimeState.NotInstalled => new PrimaryActionResolution(PrimaryActionKind.OpenInstallPreparation, context.InstallButtonText, context.InstallButtonIconKind, canManageGame),
            _ => new PrimaryActionResolution(PrimaryActionKind.InstallOrUpdate, context.InstallButtonText, context.InstallButtonIconKind, canManageGame)
        };
    }
}
