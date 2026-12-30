using System;
using System.Threading;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Services;

/// <summary>
/// 单实例启动桥：把「二次实例转发 → 首实例唤起」的握手收敛为一个调用序列——
/// 信号端点先于所有权判定创建（确保转发始终命中监听端点），未获所有权的实例转发
/// <c>--launch-game</c> 并触发显示窗口信号，获胜实例把已绑定的端点交给应用。
/// 所有权判定分平台实现：Windows 使用命名互斥量；Unix 上 .NET 的 <c>Local\</c>
/// 命名空间按 POSIX 会话隔离，因此改用数据根内锁套接字的内核原子绑定
/// （<see cref="CrossProcessLaunchSignal.TryBindExclusive"/>）。
/// 传输层采用双适配器：Windows 命名事件 / Unix 本地套接字
/// （<see cref="CrossProcessLaunchSignal"/>）；launch-game 与 show-window
/// 两个信号共用同一传输机制，仅名称不同。
/// </summary>
internal sealed class CrossProcessLaunchBridge : IDisposable
{
    private readonly string launchSignalName;
    private readonly string showSignalName;
    private readonly LauncherDataRoot dataRoot;
    private readonly CrossProcessLaunchSignal signal;
    private readonly CrossProcessLaunchSignal showSignal;
    private readonly CrossProcessLaunchSignal? lockSignal;
    private Mutex? mutex;
    private bool disposed;

    /// <summary>
    /// 创建桥并立即建立监听端点 —— 必须在判定单实例所有权之前调用,
    /// 否则第二个实例的转发可能抢在监听端点存在之前落空。
    /// </summary>
    internal CrossProcessLaunchBridge(
        string launchSignalName,
        string showSignalName,
        string lockSignalName,
        LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.launchSignalName = launchSignalName;
        this.showSignalName = showSignalName;
        this.dataRoot = dataRoot;
        signal = CrossProcessLaunchSignal.Listen(launchSignalName, dataRoot);
        showSignal = CrossProcessLaunchSignal.Listen(showSignalName, dataRoot);
        lockSignal = OperatingSystem.IsWindows()
            ? null
            : CrossProcessLaunchSignal.ListenAt(lockSignalName, dataRoot.Root);
    }

    /// <summary>获取当前进程持有的启动游戏信号端点（仅在赢得单实例所有权后有效）。</summary>
    internal CrossProcessLaunchSignal Signal => signal;

    /// <summary>获取当前进程持有的显示窗口信号端点（仅在赢得单实例所有权后有效）。</summary>
    internal CrossProcessLaunchSignal ShowSignal => showSignal;

    /// <summary>
    /// 探测单实例门禁。若当前进程赢得所有权，则绑定信号端点并返回 <c>true</c>；
    /// 否则在携带 <c>--launch-game</c> 时转发启动游戏信号、触发显示窗口信号，并返回 <c>false</c>。
    /// 门禁锁将一直持有到 <see cref="Dispose"/>，确保进程在整个生命周期内保持单实例所有权。
    /// </summary>
    internal bool TryEnterSingleInstance(string mutexName, string[] args)
    {
        if (!AcquireOwnership(mutexName))
        {
            if (Program.HasLaunchGameArgument(args))
            {
                CrossProcessLaunchSignal.Raise(launchSignalName, dataRoot);
            }

            CrossProcessLaunchSignal.Raise(showSignalName, dataRoot);
            return false;
        }

        signal.EnsureBound();
        showSignal.EnsureBound();
        return true;
    }

    /// <summary>
    /// Windows 以命名互斥量定胜负；Unix 以锁套接字绑定定胜负。
    /// </summary>
    private bool AcquireOwnership(string mutexName)
    {
        if (lockSignal is null)
        {
            mutex = new Mutex(true, mutexName, out var createdNew);
            return createdNew;
        }

        return lockSignal.TryBindExclusive();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        mutex?.Dispose();
        signal.Dispose();
        showSignal.Dispose();
        lockSignal?.Dispose();
    }
}
