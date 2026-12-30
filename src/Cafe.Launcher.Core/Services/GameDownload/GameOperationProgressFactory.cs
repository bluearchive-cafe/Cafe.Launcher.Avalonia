
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 游戏操作进度快照工厂，供下载会话与清单差异计算等模块共用。
/// </summary>
internal static class GameOperationProgressFactory
{
    /// <summary>为操作的阶段边界构造进度快照。</summary>
    internal static GameOperationProgress CreateProgress(
        GameOperationKind kind,
        GameOperationStage stage,
        int value)
    {
        return new GameOperationProgress
        {
            OperationKind = kind,
            Stage = stage,
            Progress = value,
            IsRunning = true,
            CanStop = kind is GameOperationKind.Download or GameOperationKind.Repair,
            CanPause = false
        };
    }
}
