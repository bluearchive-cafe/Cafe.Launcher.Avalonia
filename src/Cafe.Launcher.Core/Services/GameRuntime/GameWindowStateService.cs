using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>操作系统窗口接缝：在不触碰游戏进程的前提下查找并调整其顶层窗口状态。</summary>
internal interface IGameWindowStateBackend
{
    nint FindGameWindow(RunningGameQuery query);

    void Minimize(nint window);

    bool IsMinimized(nint window);

    string DescribeWindow(nint window);
}

/// <summary>
/// 等待游戏主窗口出现并在需要时最小化；仅操作游戏进程所属窗口，
/// 不修改任何进程内存或文件。
/// </summary>
internal sealed class GameWindowStateService : IGameWindowStateService
{
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    internal static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(1500);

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

        if (windowMode != GameWindowModes.Minimized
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
                cancellationToken.ThrowIfCancellationRequested();
                window = backend.FindGameWindow(query);
                if (window == 0)
                {
                    continue;
                }

                if (!backend.IsMinimized(window))
                {
                    backend.Minimize(window);
                }
                return;
            }

            if (attempt + 1 < attempts)
            {
                await delayAsync(PollInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        await LogWarningAsync($"No eligible game window appeared within {WaitTimeout.TotalSeconds:0} seconds while applying {windowMode}.");
    }

    private Task LogDebugAsync(string message) =>
        diagnostics?.DebugAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;

    private Task LogInfoAsync(string message) =>
        diagnostics?.MessageAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;

    private Task LogWarningAsync(string message) =>
        diagnostics?.WarningAsync("GameLaunch", message, CancellationToken.None) ?? Task.CompletedTask;
}
