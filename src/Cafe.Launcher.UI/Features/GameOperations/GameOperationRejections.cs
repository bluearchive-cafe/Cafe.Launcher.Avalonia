using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 统一「当前状态不允许该操作」的拒绝呈现。
/// </summary>
/// <remarks>
/// <para>准入判定由 <see cref="GameOperationAttempt.Evaluate"/> 完成，各操作旅程按类型化结果决定后续处理
/// （不对外暴露布尔判定，因为「被拒绝意味着什么」随调用点而异）；本类只统一拒绝后的文案与警告级别。</para>
/// <para>提供两种出口：有界面的路径就地警告用户，无界面的路径（下载、卸载结果映射）把拒绝表达
/// 成失败结果交给上层渲染。两者共用同一本地化文案，避免同一次拒绝在两条路径上表述不一致。</para>
/// </remarks>
internal static class GameOperationRejections
{
    /// <summary>就地把拒绝报给用户。</summary>
    public static void WarnUnavailable(LocalizationService localizer, SnackbarService snackbarService) =>
        snackbarService.Show(localizer.T(LocalizationKeys.OperationUnavailableForCurrentState), MessageSeverity.Warning);

    /// <summary>把拒绝表达成操作失败结果，供无界面的调用路径向上返回。</summary>
    public static GameOperationResult UnavailableResult(LocalizationService localizer) =>
        GameOperationOutcomes.Failed(
            localizer.T(LocalizationKeys.OperationUnavailableForCurrentState),
            GameOperationErrorCode.InvalidState);
}
