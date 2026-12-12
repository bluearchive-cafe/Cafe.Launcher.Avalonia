namespace Cafe.Launcher.Core.Models;

/// <summary>
/// 安装生命周期语境下「哪种状态允许哪种操作」的唯一策略表。
/// 仅由 GameOperationAttempt 读取；旅程传递已准入的尝试，执行管线不重复询问；
/// 拒绝时「配哪句话」的文案职责留在各调用层——但「是否被拒绝」只有这一个来源，
/// 且用户已在确认框上点过确认之后仍被拒绝时，必须给出可见反馈（见 ADR-027）。
/// 新增 LauncherRuntimeState 或操作种类时，GameOperationPolicyTests 的全表测试
/// 会强制显式表态。
/// </summary>
internal static class GameOperationPolicy
{
    /// <summary>
    /// 判定给定安装状态下是否允许执行该操作。对照 CONTEXT.md 安装生命周期
    /// 词汇：可启动才允许启动；损坏或可启动允许修复；未安装、
    /// 需要强制更新、有可用更新允许安装/更新。卸载是本地操作，不依赖远端版本；
    /// 除未安装外均进入本地预检，由执行层检查路径、元数据、删除范围与运行进程。
    /// </summary>
    public static GameOperationDecision Decide(GameOperation operation, LauncherRuntimeState state) =>
        Allows(operation, state) ? GameOperationDecision.Allowed : GameOperationDecision.RejectedForCurrentState;

    private static bool Allows(GameOperation operation, LauncherRuntimeState state) => operation switch
    {
        GameOperation.Launch => state == LauncherRuntimeState.Ready,
        GameOperation.InstallOrUpdate => state is LauncherRuntimeState.NotInstalled
            or LauncherRuntimeState.BelowLowestVersion
            or LauncherRuntimeState.UpdateAvailable,
        GameOperation.Repair => state is LauncherRuntimeState.Corrupted or LauncherRuntimeState.Ready,
        GameOperation.Uninstall => state is LauncherRuntimeState.Corrupted
            or LauncherRuntimeState.IoFailure
            or LauncherRuntimeState.RemoteUnavailable
            or LauncherRuntimeState.BelowLowestVersion
            or LauncherRuntimeState.UpdateAvailable
            or LauncherRuntimeState.Ready,
        _ => false
    };
}
