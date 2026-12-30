using System.Collections.Generic;
using System.IO;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 游戏启动与快捷方式创建共用的启动目标：本地存在的可执行文件、工作目录及启动参数。
/// </summary>
internal sealed record GameLaunchTarget(
    string ExecutableName,
    string ExecutablePath,
    string WorkingDirectory,
    IReadOnlyList<string> Arguments);

/// <summary>从状态快照解析游戏启动目标的结果。</summary>
internal sealed record GameLaunchTargetResolution(
    GameLaunchTargetStatus Status,
    GameLaunchTarget? Target = null,
    string ExpectedExecutablePath = "")
{
    public bool Resolved => Status == GameLaunchTargetStatus.Resolved;

    /// <summary>
    /// 仅依据本地安装状态解析启动目标。刻意不参考远端游戏配置：只有当本地安装记录了
    /// 可执行文件名且对应文件存在于磁盘时，目标才可启动，确保快捷方式不会指向启动流程
    /// 会拒绝的安装。
    /// </summary>
    public static GameLaunchTargetResolution Resolve(LauncherStatusSnapshot snapshot)
    {
        var localGame = snapshot.LocalGame;
        var gamePath = localGame.GamePath;
        var executableName = localGame.GameConfig?.Name;
        if (string.IsNullOrWhiteSpace(gamePath) || string.IsNullOrWhiteSpace(executableName))
        {
            return new GameLaunchTargetResolution(GameLaunchTargetStatus.ExecutableNameEmpty);
        }

        // 纵深防御：拒绝包含路径分隔符的可执行文件名。
        if (executableName.Contains('/') || executableName.Contains('\\'))
        {
            return new GameLaunchTargetResolution(GameLaunchTargetStatus.ExecutableNameInvalid);
        }

        var executablePath = Path.Combine(gamePath, $"{executableName}.exe");
        if (!File.Exists(executablePath))
        {
            return new GameLaunchTargetResolution(
                GameLaunchTargetStatus.ExecutableMissing,
                ExpectedExecutablePath: executablePath);
        }

        return new GameLaunchTargetResolution(
            GameLaunchTargetStatus.Resolved,
            new GameLaunchTarget(
                executableName,
                executablePath,
                gamePath,
                localGame.GameConfig?.Params ?? []));
    }
}
