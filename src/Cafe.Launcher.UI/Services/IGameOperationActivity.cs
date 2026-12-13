using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 窗口关闭时检查操作状态并在用户确认后停止活动任务。
/// </summary>
internal interface IGameOperationActivity
{
    /// <summary>Gets whether a download or repair workflow is currently running.</summary>
    bool IsDownloadRunning { get; }

    /// <summary>True while a confirmed uninstall is scanning, deleting or finishing cleanup.</summary>
    bool IsUninstallExecuting { get; }

    /// <summary>
    /// 按给定意图立即停止活动工作流——「关窗并停止」与生命周期退出走这里。
    /// 调用方只表达意图，检查点去留由域翻译。
    /// </summary>
    void StopOperation(GameOperationStopIntent intent);
}
