using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 游戏目录内安装状态（<c>game-launcher-config.json</c> 与 <c>manifest.json</c>）的唯一读写入口。
/// 同一路径的串行化与原子替换由实现负责。
/// </summary>
public interface ILocalInstallationStateStore
{
    /// <summary>两份文件均缺失时返回 <c>NotInstalled</c>，缺一份或内容损坏时返回 <c>Corrupted</c>，读取失败时返回 <c>IoFailure</c>。</summary>
    Task<LocalInstallationState> ReadAsync(
        string gamePath,
        CancellationToken cancellationToken = default);

    /// <summary>按提交内容重写两个状态文件（先写临时文件再原子替换）。</summary>
    Task<LocalInstallationState> CommitAsync(
        string gamePath,
        LocalInstallationStateCommit commit,
        CancellationToken cancellationToken = default);

    /// <summary>删除两个状态文件并返回删除后的状态。</summary>
    Task<LocalInstallationState> DeleteAsync(
        string gamePath,
        CancellationToken cancellationToken = default);
}
