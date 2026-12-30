using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 游戏操作结果工厂，提供无状态的失败结果构造辅助方法。
/// </summary>
internal static class GameOperationOutcomes
{
    /// <summary>使用指定的错误信息与统计数据构造失败的 <see cref="GameOperationResult"/>。</summary>
    internal static GameOperationResult Failed(
        string message,
        GameOperationErrorCode errorCode,
        int affectedFileCount = 0,
        int failedFileCount = 0)
    {
        return new GameOperationResult
        {
            Success = false,
            Message = message,
            ErrorCode = errorCode,
            AffectedFileCount = affectedFileCount,
            FailedFileCount = failedFileCount
        };
    }
}
