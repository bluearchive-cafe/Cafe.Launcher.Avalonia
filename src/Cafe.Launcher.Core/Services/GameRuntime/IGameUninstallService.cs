using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Local uninstall preflight, size preview and deletion of the confirmed targets.</summary>
public interface IGameUninstallService
{
    Task<GameUninstallResult> ValidateAsync(string gamePath, CancellationToken cancellationToken = default);

    Task<UninstallFootprint> MeasureFootprintAsync(
        LauncherStatusSnapshot snapshot, CancellationToken cancellationToken = default);

    Task<GameUninstallResult> UninstallAsync(
        GameOperationAttempt attempt,
        UninstallScope scope,
        Action<UninstallProgress> progress,
        CancellationToken cancellationToken = default);
}
