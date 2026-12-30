using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>本地卸载预检、占用空间统计及已确认目标的清理删除服务。</summary>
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
