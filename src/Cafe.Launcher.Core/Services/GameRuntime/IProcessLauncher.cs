using System.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 隔离“构造 ProcessStartInfo”与“实际启动进程”的接缝，
/// 便于运行器在不拉起真实可执行文件的情况下进行单元测试。
/// </summary>
internal interface IProcessLauncher
{
    /// <summary>启动由 <paramref name="startInfo"/> 描述的进程；启动失败时返回 null。</summary>
    Process? Start(ProcessStartInfo startInfo);
}

/// <summary>基于 <see cref="Process.Start(ProcessStartInfo)"/> 的默认 <see cref="IProcessLauncher"/> 实现。</summary>
internal sealed class DefaultProcessLauncher : IProcessLauncher
{
    public Process? Start(ProcessStartInfo startInfo) => Process.Start(startInfo);
}
