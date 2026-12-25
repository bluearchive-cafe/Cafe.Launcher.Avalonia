using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// Applies the configured post-launch window state to the game's own top-level window.
/// This uses OS window APIs only; it never injects into or modifies the game process.
/// </summary>
public interface IGameWindowStateService
{
    /// <summary>
    /// Waits briefly for the game's main window matching <paramref name="query"/> and applies
    /// the state for <paramref name="windowMode"/> (maximized or minimized). Other modes are no-ops.
    /// </summary>
    Task ApplyAsync(string windowMode, RunningGameQuery query, CancellationToken cancellationToken = default);
}
