using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

internal sealed class GameLaunchService : IGameLaunchService
{
    private readonly YostarGameProfile gameProfile;
    private readonly ManifestValidationService manifestValidationService;
    private readonly IGameRuntime gameRuntime;

    public GameLaunchService(
        YostarGameProfile gameProfile,
        ManifestValidationService manifestValidationService,
        IGameRuntime gameRuntime)
    {
        this.gameProfile = gameProfile;
        this.manifestValidationService = manifestValidationService;
        this.gameRuntime = gameRuntime;
    }

    internal async Task<GameLaunchResult> StartAsync(
        LauncherStatusSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        var admission = GameOperationAttempt.Evaluate(GameOperation.Launch, snapshot);
        return admission.Attempt is { } attempt
            ? await StartAsync(attempt, cancellationToken)
            : new GameLaunchResult.Rejected(snapshot.RuntimeState);
    }

    public async Task<GameLaunchResult> StartAsync(GameOperationAttempt attempt, CancellationToken cancellationToken = default)
    {
        var snapshot = attempt.SnapshotFor(GameOperation.Launch);
        var targetResolution = GameLaunchTargetResolution.Resolve(snapshot);
        if (!targetResolution.Resolved)
        {
            return new GameLaunchResult.TargetUnavailable(
                targetResolution.Status, targetResolution.ExpectedExecutablePath);
        }

        var target = targetResolution.Target!;

        var validation = await manifestValidationService.ValidateAsync(
            target.WorkingDirectory,
            snapshot.LocalGame,
            snapshot.Settings.LaunchCheckMode,
            snapshot.Settings.PatchUrlGroup,
            cancellationToken).ConfigureAwait(false);

        if (!validation.Success)
        {
            return new GameLaunchResult.ValidationFailed(validation);
        }

        var runtimeConfiguration = GameRuntimeConfiguration.FromSettings(snapshot.Settings.GameRuntime);

        // 使用稳定的运行时 ID 将兼容状态（前缀布局、UMU GAMEID）与游戏可执行文件名解耦，
        // 避免 EXE 改名导致既有兼容环境被孤立。
        var request = new GameLaunchRequest(
            GameId: gameProfile.RuntimeId,
            ExecutablePath: target.ExecutablePath,
            WorkingDirectory: target.WorkingDirectory,
            Arguments: GameWindowLaunchArguments.Build(
                target.Arguments, snapshot.Settings, snapshot.LauncherClientWidth, snapshot.LauncherClientHeight))
        {
            WindowMode = snapshot.Settings.GameWindowMode,
            WindowSize = snapshot.Settings.GameWindowMode == GameWindowModes.Windowed
                ? GameWindowLaunchArguments.ResolveWindowedSize(
                    snapshot.Settings, snapshot.LauncherClientWidth, snapshot.LauncherClientHeight)
                : null
        };

        GameRuntimeLaunchResult launchResult;
        try
        {
            launchResult = await gameRuntime
                .LaunchAsync(request, runtimeConfiguration, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return new GameLaunchResult.RuntimeThrew(
                validation, request, runtimeConfiguration.PreferredRunnerId, exception);
        }

        var knownExeNames = launchResult.Success
            ? RunningGameQuery.FromInstallation(snapshot.LocalGame.GameConfig, snapshot.Remote.GameConfig, target.WorkingDirectory).KnownExeNames
            : [];
        return new GameLaunchResult.RuntimeCompleted(
            validation, request, runtimeConfiguration.PreferredRunnerId, launchResult, knownExeNames);
    }
}
