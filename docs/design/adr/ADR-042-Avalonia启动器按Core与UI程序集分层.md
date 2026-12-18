# ADR-042：Avalonia 启动器按 Core 与 UI 程序集分层

- 状态：✅ 已接受（命名统一见 [ADR-043](ADR-043-程序集与命名空间同名.md)，设置快照归属见 [ADR-063](ADR-063-Core持有已保存设置快照与可选观察者.md)，下载引擎与快捷方式归位 Core 见 [ADR-064](ADR-064-下载引擎与快捷方式服务归位Core.md)）
- 日期：2026-09-27
- 相关：[ADR-025](ADR-025-数据根由组合根解析并注入.md)、[ADR-043](ADR-043-程序集与命名空间同名.md)、[ADR-063](ADR-063-Core持有已保存设置快照与可选观察者.md)、[ADR-064](ADR-064-下载引擎与快捷方式服务归位Core.md)

## 背景

游戏协议、安装状态、下载、卸载与自更新逻辑不应因 Avalonia 控件、图片解码或本地化资源而绑定到桌面表现层；拆分为清晰的单向程序集边界可保证无表现依赖的可测试性与后续复用。

## 决策

1. **单向依赖图**：
   ```text
   Cafe.Launcher (WinExe) → Cafe.Launcher.UI → Cafe.Launcher.Core → Cafe.Launcher.Updater.Core
   Cafe.Launcher (WinExe) → Cafe.Launcher.Core / Cafe.Launcher.Updater.Core
   Cafe.Launcher.Updater  → Cafe.Launcher.Updater.Core
   ```
2. **Core 边界**：`Cafe.Launcher.Core` 不引用 Avalonia、MarkView、Material Icons 或 UI 资源；不反射入口程序集取版本（消费注入的 `LauncherBuildIdentity`），不自解析进程数据根（`AddLauncherCore` 强制传入 `LauncherDataRoot`）。用户可见文案以稳定 code 或领域结果交由 UI 本地化。
3. **UI 边界**：`Cafe.Launcher.UI` 承载 Views、Controls、ViewModels、Features、主题、本地化与运行期资产；宿主仅通过生命周期门面 `LauncherPresentationSession` 调用表现层，无服务定位。
4. **宿主边界**：`Cafe.Launcher` 仅保留入口、组合根、单实例转发、关闭延迟、崩溃报告进程拉起与图标流水线输入。
5. **注册顺序与公开面**：组合根先 `AddLauncherCore` 再 `AddLauncherPresentationServices`。补充说明（2026-12-18）：宿主首先解析表现层会话，容器先创建其依赖，退出时按捕获可释放对象的逆序清理。生产程序集间不开放 `InternalsVisibleTo`；Core 与 UI 的顶层 public 类型均受显式声明集契约测试守护，优先收回 `internal` 并经接口登记。Core 命名空间收口为 `Cafe.Launcher.Core.*` 并采用显式 `using`。

## 备选方案与取舍

- **按 `Features/*` 拆分多个程序集**：Shell 的下行聚合会形成循环依赖并迫使大量单实现浅接口。
- **提前拆出独立协议库或进程间 IPC**：在出现第二个真实消费者前属于过度抽象，单进程桌面应用无需跨进程 IPC。
- **Core 内反射入口程序集或自解析数据根**：在测试宿主与隔离崩溃进程下会静默误判版本或复制 ADR-025 解析点。

## 后果

- 新增后端能力默认落位 Core；源码扫描、本地化、覆盖率与第三方声明生成均以多工程根为范围并受契约测试守护。
