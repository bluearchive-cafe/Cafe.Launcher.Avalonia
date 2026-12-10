using System.Runtime.CompilerServices;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Testing;

internal static class TestUserDataIsolation
{
    // 层级必须保持浅短：LauncherDataRoot 会派生 Unix 域套接字路径
    // （CrossProcessLaunchSignal，形如 <Root>/cl-signal-<12hex>.sock），AF_UNIX 的
    // sockaddr_un 路径上限是 108 字节——目录过深会让绑定永远失败（AUD-CI-002）。
    private static readonly string userDataDirectory = Path.Combine(
        Path.GetTempPath(),
        "cl-tests",
        Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void Initialize()
    {
        Directory.CreateDirectory(userDataDirectory);
        Environment.SetEnvironmentVariable(
            LauncherDataRoot.TestOverrideEnvironmentVariable,
            userDataDirectory);
        AppDomain.CurrentDomain.ProcessExit += static (_, _) =>
        {
            try
            {
                if (Directory.Exists(userDataDirectory))
                {
                    Directory.Delete(userDataDirectory, recursive: true);
                }
            }
            catch
            {
                // 进程退出阶段可能有尚未释放的日志/套接字句柄，清理失败忽略即可。
            }
        };
    }
}
