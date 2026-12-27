using System;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 暴露游戏安装、更新或修复任务完成通知的窄接口，供本地活动统计订阅而不依赖具体操作 VM。
/// </summary>
internal interface IGameOperationTaskEvents
{
    event Action<bool, GameOperationResult>? TaskFinished;
}
