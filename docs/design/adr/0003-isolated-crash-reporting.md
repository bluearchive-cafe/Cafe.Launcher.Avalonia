# ADR-0003：不可恢复崩溃仅由隔离进程报告

不可恢复异常可能发生在主窗口尚未创建、主题资源损坏或 UI 调度器已不可用之时，在故障进程内直接弹出错误窗口并不可靠。因此宿主 [Program.cs](../../../src/Cafe.Launcher/Program.cs) 统一通过 `--crash-report` 模式拉起同一可执行文件的独立报告进程，绕过单实例锁与完整 DI 容器；原故障进程由 [FatalCrashService](../../../src/Cafe.Launcher.UI/Services/Diagnostics/FatalCrashService.cs) 写入快照后以非零状态退出。可恢复异常由主应用记录本地诊断，相关功能按[消息反馈规范](../design-system.md#消息反馈)在页内、任务卡或用户主动打开的详情中呈现。

## 快照与降级边界

[CrashReportStore](../../../src/Cafe.Launcher.UI/Services/Diagnostics/CrashReportStore.cs) 仅同步保存首次致命崩溃的主快照，后续故障追加旁路日志，避免循环拉起报告窗。快照脱敏用户目录路径，不采集环境变量或命令行，且绝不自动上传。数据目录不可写时回退至系统临时目录；两处皆失败仍可无快照启动报告窗。本地快照受数量（10 份）与保留期（30 天）约束。

## 独立窗口资源边界

报告进程运行独立的 [CrashReportApp](../../../src/Cafe.Launcher/CrashReportApp.axaml)，不加载主应用的 `App.axaml` 与 Material 3 动态主题，防止主界面资源故障波及崩溃报告。[CrashReportWindow](../../../src/Cafe.Launcher.UI/Views/CrashReportWindow.axaml) 仅使用自包含 Fluent 主题与局部 `Crash.*` 资源（详见[界面与 XAML 规范](../design-system.md#独立崩溃报告窗口)）。
