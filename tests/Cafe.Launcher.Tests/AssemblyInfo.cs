using Xunit.Sdk;
using Xunit.v3;

// 启用 Collection 级并行执行：默认每个测试类为独立集合并行运行；
// 改写进程级全局静态状态的测试通过 DisableParallelization = true 集合串行隔离
// （见 GlobalStateTestIsolation 与 LocalizationServiceTestIsolation）：
// - CultureInfo / LocalizationService.SetLanguage 的进程级区域设置改写
// - Environment.SetEnvironmentVariable 改写的环境变量
// - LocalDiagnostics.SharedLoggerForTests 与 Program.FatalCrashExitRequested 等静态状态
// - SettingsViewModel.AppearancePreviewSettleTimeout 等测试期可写静态超时
[assembly: Parallelization(Mode = ParallelMode.Collections)]
