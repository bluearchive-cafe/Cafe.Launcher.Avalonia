using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Testing;

/// <summary>
/// Windows 更新辅助程序的测试替身。<see cref="IsAvailable"/> 表示当前宿主是否具备可用的更新辅助程序，
/// 供自更新服务在提供应用内下载前查询（真实辅助程序仅随 win-x64 包分发）；
/// 已接收的更新准备信息会被记录下来，便于在不启动外部进程的情况下断言应用步骤。
/// </summary>
public sealed class StubLauncherUpdateApplier(bool isAvailable = true) : ILauncherUpdateApplier
{
    /// <summary>模拟当前宿主是否具备可用的更新辅助程序。</summary>
    public bool IsAvailable { get; set; } = isAvailable;

    public int StartCount { get; private set; }

    public LauncherSelfUpdatePreparation? LastPreparation { get; private set; }

    public bool TryStartApply(LauncherSelfUpdatePreparation preparation)
    {
        LastPreparation = preparation;
        if (!IsAvailable)
        {
            return false;
        }

        StartCount++;
        return true;
    }

    public void CleanupAbandonedHelperDirectories()
    {
    }
}
