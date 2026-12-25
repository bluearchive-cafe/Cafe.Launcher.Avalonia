using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Window operation requested for the launched game; <see cref="None"/> covers all no-op modes.</summary>
internal enum GameWindowStateTarget
{
    None,
    Maximized,
    Minimized
}

/// <summary>OS seam for finding and changing the game's top-level window without touching its process.</summary>
internal interface IGameWindowStateBackend
{
    nint FindGameWindow(RunningGameQuery query);

    void Maximize(nint window);

    void Minimize(nint window);

    bool IsMaximized(nint window);

    bool IsMinimized(nint window);

    string DescribeWindow(nint window);
}

/// <summary>
/// Polls for the game's main window after launch, then asks the OS to maximize or minimize it.
/// The window belongs to the game process; no process memory or files are changed.
/// </summary>
internal sealed class GameWindowStateService : IGameWindowStateService
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    internal static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(1500);
    internal static readonly TimeSpan StateCheckInterval = TimeSpan.FromMilliseconds(400);
    internal const int StateApplyAttempts = 6;

    private readonly IGameWindowStateBackend backend;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly Func<bool> isWindowsPlatform;
    private readonly ILauncherDiagnostics? diagnostics;

    public GameWindowStateService()
        : this(new WindowsGameWindowStateBackend(), Task.Delay, OperatingSystem.IsWindows, null)
    {
    }

    public GameWindowStateService(ILauncherDiagnostics? diagnostics)
        : this(new WindowsGameWindowStateBackend(), Task.Delay, OperatingSystem.IsWindows, diagnostics)
    {
    }

    internal GameWindowStateService(
        IGameWindowStateBackend backend,
        Func<TimeSpan, CancellationToken, Task> delayAsync,
        Func<bool>? isWindowsPlatform = null,
        ILauncherDiagnostics? diagnostics = null)
    {
        this.backend = backend;
        this.delayAsync = delayAsync;
        this.isWindowsPlatform = isWindowsPlatform ?? OperatingSystem.IsWindows;
        this.diagnostics = diagnostics;
    }

    public async Task ApplyAsync(string windowMode, RunningGameQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var target = windowMode switch
        {
            GameWindowModes.Maximized => GameWindowStateTarget.Maximized,
            GameWindowModes.Minimized => GameWindowStateTarget.Minimized,
            _ => GameWindowStateTarget.None
        };
        if (target == GameWindowStateTarget.None
            || !isWindowsPlatform()
            || query.KnownExeNames is null
            || query.KnownExeNames.Count == 0)
        {
            return;
        }

        await LogDebugAsync($"Waiting for {windowMode} game window. Known process names: {string.Join(", ", query.KnownExeNames)}");
        var attempts = Math.Max(1, (int)Math.Ceiling(WaitTimeout.TotalMilliseconds / PollInterval.TotalMilliseconds));
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var window = backend.FindGameWindow(query);
            if (window != 0)
            {
                await LogInfoAsync($"Found game window 0x{window.ToInt64():X} ({backend.DescribeWindow(window)}); waiting to apply {windowMode}.");
                await delayAsync(SettleDelay, cancellationToken).ConfigureAwait(false);
                await ApplyWithRetriesAsync(target, window, query, windowMode, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (attempt + 1 < attempts)
            {
                await delayAsync(PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        await LogWarningAsync($"No game window appeared within {WaitTimeout.TotalSeconds:0} seconds while applying {windowMode}.");
    }

    private async Task ApplyWithRetriesAsync(
        GameWindowStateTarget target,
        nint initialWindow,
        RunningGameQuery query,
        string windowMode,
        CancellationToken cancellationToken)
    {
        var window = initialWindow;
        for (var attempt = 0; attempt < StateApplyAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var refreshed = backend.FindGameWindow(query);
            if (refreshed != 0)
            {
                window = refreshed;
            }

            var inState = target == GameWindowStateTarget.Maximized
                ? backend.IsMaximized(window)
                : backend.IsMinimized(window);
            if (!inState)
            {
                if (target == GameWindowStateTarget.Maximized)
                {
                    backend.Maximize(window);
                    inState = backend.IsMaximized(window);
                }
                else
                {
                    backend.Minimize(window);
                    inState = backend.IsMinimized(window);
                }
            }

            if (inState)
            {
                await LogInfoAsync($"Applied {windowMode} to game window 0x{window.ToInt64():X}.");
                return;
            }

            if (attempt + 1 < StateApplyAttempts)
            {
                await delayAsync(StateCheckInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        await LogWarningAsync($"Game window did not enter the {windowMode} state.");
    }

    private Task LogDebugAsync(string message) =>
        diagnostics?.DebugAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;

    private Task LogInfoAsync(string message) =>
        diagnostics?.MessageAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;

    private Task LogWarningAsync(string message) =>
        diagnostics?.WarningAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;
}
