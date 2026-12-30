using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 已启动宿主进程的可观察句柄。<see cref="GameProcessTracker"/> 通过该接口跟踪进程，
/// 便于测试用替身驱动「注册→退出→耗时统计」的完整流程，而无需真正拉起进程。
/// </summary>
internal interface ITrackedProcess : IDisposable
{
    /// <summary>宿主进程是否已退出。</summary>
    bool HasExited { get; }

    /// <summary>进程退出码；无法读取时返回 -1。</summary>
    int ExitCode { get; }

    /// <summary>被观察进程退出时触发。</summary>
    event Action? Exited;

    /// <summary>开始监听进程退出；注册后应调用一次。</summary>
    void StartObserving();

    /// <summary>
    /// 尝试终止被观察进程及其进程树。终止成功或进程已退出时返回 true；
    /// 若操作系统拒绝终止，则返回 false 并通过 <paramref name="failureReason"/> 输出诊断原因。
    /// </summary>
    bool TryKill(out string? failureReason);
}

/// <summary>基于真实 <see cref="System.Diagnostics.Process"/> 的默认适配实现。</summary>
internal sealed class SystemTrackedProcess : ITrackedProcess
{
    private readonly Process process;
    private bool observing;

    public SystemTrackedProcess(Process process)
    {
        this.process = process;
    }

    public bool HasExited
    {
        get
        {
            try
            {
                return process.HasExited;
            }
            catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
            {
                return true;
            }
        }
    }

    public int ExitCode
    {
        get
        {
            try
            {
                return process.ExitCode;
            }
            catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
            {
                return -1;
            }
        }
    }

    public event Action? Exited;

    public void StartObserving()
    {
        if (observing)
        {
            return;
        }

        observing = true;
        try
        {
            process.EnableRaisingEvents = true;
            process.Exited += OnExited;
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
            // 退出监听为尽力而为；进程名扫描回退机制仍作为兜底依据。
        }
    }

    public bool TryKill(out string? failureReason)
    {
        var outcome = ProcessService.KillProcess(process);
        failureReason = outcome.FailureReason;
        return outcome.Succeeded;
    }

    public void Dispose()
    {
        try
        {
            process.Exited -= OnExited;
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
        }

        try
        {
            process.Dispose();
        }
        catch (Exception ex) when (ProcessService.IsProcessUnavailable(ex))
        {
        }
    }

    private void OnExited(object? sender, EventArgs e) => Exited?.Invoke();
}
