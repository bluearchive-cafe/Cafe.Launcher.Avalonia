# ADR-064: 下载引擎与快捷方式服务归位 `Cafe.Launcher.Core`

- **状态**：已接受（修订 [ADR-042](ADR-042-Avalonia启动器按Core与UI程序集分层.md) 的模块归属边界）
- **日期**：2026-12-13

## 背景

ADR-042 确立了 `Cafe.Launcher.Core` 承载全部无表现层依赖的核心服务（游戏启动、卸载、校验、状态与设置），但游戏下载/修复引擎（`GameDownloadService`、`DownloadSession`、`DownloadExecutor`、`ManifestDiffCalculator` 等 16 个文件，约 2,400 LOC）与桌面快捷方式服务（`GameShortcutService` + `WindowsShellLink`，约 580 LOC）仍停留在 `Cafe.Launcher.UI/Features/GameOperations/`：

1. 下载引擎已无任何 Avalonia 或 `LocalizationService` 依赖，仅使用 3 个纯数据进度/阶段类型；留在 UI 导致 `IDownloadCheckpointStore`、`IRemoteManifestService`、`ILauncherApiClient` 被迫作为跨程序集公开接口暴露；
2. 卸载服务（`Core`）需要清理桌面快捷方式，不得不定义倒置接口 `IGameShortcutCleanup` 反向调用 `UI` 的 `GameShortcutService`。

## 决策

1. **下载引擎归位 `Core`**：将 `GameDownloadService` 及全部下载/修复会话、执行器、清单对比与纯数据进度模型（`GameOperationProgress`、`GameOperationKind`、`GameOperationStage`、`GameOperationErrorCode`、`DownloadStopReason`）迁入 `Cafe.Launcher.Core.Services.GameDownload` 与 `Cafe.Launcher.Core.Models`，对外仅暴露窄契约 `IGameDownloadService`。
2. **快捷方式服务归位 `Core`**：将 `GameShortcutService` 与 `WindowsShellLink` 迁入 `Cafe.Launcher.Core.Services.GameRuntime`，对外暴露 `IGameShortcutService` 并删除倒置接口 `IGameShortcutCleanup`；所需的当前语言/历史语言显示名通过可选的 `GameShortcutDisplayNames` 委托由表现层注入（Core-only 宿主缺省回退到 `YostarGameProfile.GameName`）。
3. **收拢内化接口**：`IDownloadCheckpointStore`、`IRemoteManifestService`、`ILauncherApiClient` 在下载引擎归位后仅在 `Core` 内部使用且无测试替身，随本次迁移收敛为 `internal` 具体实现。

## 权衡与后果

- **优点**：游戏安装、更新、修复、启动、卸载与快捷方式全部统一归属 `Core`；消除 `IGameShortcutCleanup` 倒置接缝与 3 个不再跨程序集的公开接口；`UI/Features/GameOperations` 专注编排与呈现。
- **代价**：`GameOperationProgress` 等纯数据模型提升为 `Core.Models` 公开类型；`UI` 组合根多一处轻量的 `GameShortcutDisplayNames` 委托登记。
