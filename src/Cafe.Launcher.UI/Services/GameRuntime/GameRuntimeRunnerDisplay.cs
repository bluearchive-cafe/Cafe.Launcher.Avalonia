using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Services.GameRuntime;

/// <summary>
/// 游戏运行时标识与可用性状态的本地化展示辅助类。由设置页运行时状态列表与启动失败报告共用，
/// 确保两处界面对同一运行时的命名一致，且运行时更名时只需维护一处本地化映射。
/// </summary>
internal static class GameRuntimeRunnerDisplay
{
    /// <summary>
    /// 返回 <paramref name="runnerId"/> 对应的本地化运行时名称。未知标识原样返回
    /// （防止手动编辑配置文件后渲染为空名），空标识回退为自动选择标签。
    /// </summary>
    public static string RunnerName(LocalizationService localizer, string? runnerId) =>
        runnerId switch
        {
            GameRuntimeRunners.Umu => localizer.T(LocalizationKeys.GameRuntimeRunnerUmu),
            GameRuntimeRunners.Wine => localizer.T(LocalizationKeys.GameRuntimeRunnerWine),
            GameRuntimeRunners.Native => localizer.T(LocalizationKeys.GameRuntimeRunnerNative),
            GameRuntimeRunners.Auto => localizer.T(LocalizationKeys.GameRuntimeRunnerAuto),
            _ => string.IsNullOrWhiteSpace(runnerId)
                ? localizer.T(LocalizationKeys.GameRuntimeRunnerAuto)
                : runnerId
        };

    /// <summary>
    /// 返回运行时的本地化可用性状态。未知状态按不支持处理，与设置页状态列表行为保持一致。
    /// </summary>
    public static string Status(LocalizationService localizer, GameRunnerAvailabilityStatus status) =>
        status switch
        {
            GameRunnerAvailabilityStatus.Available => localizer.T(LocalizationKeys.GameRuntimeStatusAvailable),
            GameRunnerAvailabilityStatus.NotFound => localizer.T(LocalizationKeys.GameRuntimeStatusNotFound),
            GameRunnerAvailabilityStatus.Broken => localizer.T(LocalizationKeys.GameRuntimeStatusBroken),
            _ => localizer.T(LocalizationKeys.GameRuntimeStatusUnsupported)
        };
}
