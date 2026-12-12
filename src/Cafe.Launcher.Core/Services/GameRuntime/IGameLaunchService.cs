using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Resolves the target, verifies its files, and starts the game for an admitted launch attempt.</summary>
public interface IGameLaunchService
{
    /// <summary>Returns launch and verification evidence for the caller to present.</summary>
    Task<GameLaunchResult> StartAsync(GameOperationAttempt attempt, CancellationToken cancellationToken = default);
}
