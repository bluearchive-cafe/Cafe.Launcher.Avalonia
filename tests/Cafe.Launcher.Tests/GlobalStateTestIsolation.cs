namespace Cafe.Launcher.Tests;

/// <summary>
/// 串行隔离所有改写进程级全局静态状态的测试（例如 <see cref="System.Globalization.CultureInfo"/>、
/// 环境变量、<c>LocalDiagnostics.SharedLoggerForTests</c>、<c>Program.FatalCrashExitRequested</c> 等），
/// 避免在 <c>ParallelMode.Collections</c> 下与其他并行集合互相污染。
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalStateTestIsolation
{
    public const string Name = "GlobalState";
}
