using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>为已获准的启动操作解析目标、校验文件并启动游戏。</summary>
public interface IGameLaunchService
{
    /// <summary>执行启动流程并返回校验与启动结果供调用方展示。</summary>
    Task<GameLaunchResult> StartAsync(GameOperationAttempt attempt, CancellationToken cancellationToken = default);
}
