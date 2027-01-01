# 架构设计

本文档描述 Cafe Launcher v2 的解决方案结构、项目依赖边界、组合根（DI）策略、核心子系统协作与测试分层。

## 1. 解决方案与模块分层

仓库在 [Cafe.Launcher.slnx](../../Cafe.Launcher.slnx) 中组织为 **5 个生产项目**与 **2 个测试项目**，遵循单向依赖与「表现层和业务逻辑解耦」原则：

```mermaid
flowchart TD
    Host["Cafe.Launcher<br/>(宿主入口 / 组合根 / 单实例 / 崩溃拉起)"]
    UI["Cafe.Launcher.UI<br/>(Avalonia 表现层 / M3 主题 / MVVM / Features)"]
    Core["Cafe.Launcher.Core<br/>(领域逻辑 / 下载 / 校验 / 兼容层 / 诊断 / 更新编排)"]
    Updater["Cafe.Launcher.Updater<br/>(独立自更新 CLI 可执行文件 / Native AOT)"]
    UpdaterCore["Cafe.Launcher.Updater.Core<br/>(更新计划 / 完整性校验 / 文件替换执行)"]

    Tests["Cafe.Launcher.Tests<br/>(xUnit v3 单元测试 + 覆盖率棘轮)"]
    Headless["Cafe.Launcher.HeadlessTests<br/>(Avalonia Headless UI 集成测试)"]

    Host --> UI
    Host --> Core
    Host --> UpdaterCore
    UI --> Core
    Core --> UpdaterCore
    Updater --> UpdaterCore

    Tests -.-> Host
    Tests -.-> Core
    Tests -.-> UpdaterCore
    Headless -.-> Host
```

### 各生产项目职责

| 项目 | 类型 | 职责边界 |
| --- | --- | --- |
| `Cafe.Launcher` | `WinExe` | 应用宿主入口（[Program.cs](../../src/Cafe.Launcher/Program.cs)）：解析命令行参数（`--launch-game`、`--crash-report`）、管理跨进程单实例锁与信号、在 DI 之前初始化 `LauncherDataRoot` 与 `UnifiedLogger`，并在组合根 [ServiceConfiguration.cs](../../src/Cafe.Launcher/Composition/ServiceConfiguration.cs) 装配 Core 与 UI 服务。 |
| `Cafe.Launcher.UI` | 类库 | Avalonia 表现层：按 `Features/`（`Shell`、`SetupWizard`、`GameOperations`、`ResourcePanel`、`Settings`、`Diagnostics`）划分视图与 ViewModel；承载 Material 3 配色与控件主题、四语言 `.resx` 资源、`libmpv` 动态视频背景以及独立的 Fluent 风格崩溃报告窗口。 |
| `Cafe.Launcher.Core` | 类库 | 平台与业务核心：不依赖 Avalonia。包含统一数据根（`LauncherDataRoot`）、HTTP 传输与重试策略、断点续传下载与 CRC64 校验、Linux Wine/Proton 兼容层探测与进程追踪、自更新信任链校验（`LauncherReleaseTrustValidator`）与 Serilog 结构化诊断导出。 |
| `Cafe.Launcher.Updater.Core` | 类库 | 零外部 NuGet 依赖、开启 `InvariantGlobalization` 的最小更新内核：负责解析命令行参数、校验目标安装包完整性（`PackageIntegrity`）、生成并执行原子替换/AppImage 替换计划（`UpdateApplier`）。 |
| `Cafe.Launcher.Updater` | `Exe` | 独立自更新助手可执行文件（Release 下在 `win-x64` 与 `linux-x64` 均启用 Native AOT），薄壳直接委派给 `UpdaterProgram.RunAsync`。 |

## 2. 启动生命周期与组合根

宿主 `Program.Main` 将启动清晰地分为 **Pre-DI** 与 **DI 装配** 两个阶段，确保即便 DI 容器或主窗口崩溃，日志与崩溃快照依然能准确写入同一个数据根目录：

```mermaid
sequenceDiagram
    participant OS as 操作系统 / CLI
    participant Main as Program.Main (Pre-DI)
    participant Root as LauncherDataRoot & UnifiedLogger
    participant SI as 单实例锁 / 跨进程信号
    participant DI as ServiceConfiguration (DI)
    participant App as Avalonia App / MainWindow

    OS->>Main: 启动进程（可选 --crash-report / --launch-game）
    alt 携带 --crash-report <path>
        Main->>App: 启动独立 CrashReportApp（Fluent 风格）
    else 常规启动
        Main->>Root: 解析单一进程数据根与 Pre-DI 日志器
        Main->>SI: 获取单实例所有权（Windows Mutex / Unix Socket）
        alt 已有实例运行
            SI-->>OS: 发送 ShowWindow 或 LaunchGame 信号后退出
        else 成为主实例
            Main->>DI: AddLauncherServices(existingLogger, dataRoot)
            DI->>DI: AddLauncherCore + AddLauncherPresentationServices
            Main->>App: 启动主窗口（首启时先展示 SetupWizard）
        end
    end
```

### 关键架构约束

1. **统一用户数据目录**：配置、日志、崩溃报告、缓存与受管兼容前缀的默认路径均从 [LauncherDataRoot](../../src/Cafe.Launcher.Core/Services/LauncherDataRoot.cs) 派生。组合根和指定的初始化代码负责解析进程数据目录；其他模块接受注入的实例。测试需另外隔离游戏目录和临时文件。设置写入、格式版本和损坏恢复见 [ADR-0002](adr/0002-storage.md)。
2. **组合根唯一身份注入**：产品档案（`LauncherProfiles.Cafe`）与游戏档案（`LauncherProfiles.BlueArchiveJapan`）仅在组合根注入，避免业务类型硬编码具体游戏或产品常量。
3. **Debug 单实例隔离**：Debug 构建自动为单实例端点附加 `_Dev` 后缀，防止本地调试误唤醒用户机器上已安装的正式版启动器。
4. **DI 生命周期与停机排空**：DI 管理的 Service 与 ViewModel 统一使用 `AddSingleton`。Microsoft DI 按**解析逆序**释放 `IDisposable`，组合根须最先解析 `LauncherPresentationSession`（由 [ServiceConfigurationTests.cs](../../tests/Cafe.Launcher.Tests/ServiceConfigurationTests.cs) 守护），正常退出前须异步等待 `PrepareForShutdownAsync` 完成在途任务收尾。

## 3. 核心子系统

### 下载、校验与游戏运行

- **传输层与断点续传**：`RemoteHttpTransport`、`DownloadTransport`、`RetryPolicy` 与 `DownloadCheckpointStore` 协同完成高可靠下载；下载前由 `DiskSpaceService` 进行空间预检，完成后经 `Crc64Service` 与 `OfficialHashService` 校验完整性。
- **跨平台游戏运行（`Services/GameRuntime/`）**：通过统一抽象区分 Windows 原生启动与 Linux 兼容层（`ProtonBuildDiscovery`、`CompatibilityEnvironmentPrecheck`、`PrefixMetadataStore`、`LinuxProcessScanner`），实现跨平台进程生命周期追踪与窗口状态管理。
- **关键行为与安全不变量**：
  - 本地安装状态遇 I/O 或权限错误时绝不按「未安装」处理（[LocalInstallationStateStoreTests.cs](../../tests/Cafe.Launcher.Tests/LocalInstallationStateStoreTests.cs)）。
  - 跨平台按所有权标记与进程家族识别游戏，卸载与修复写入边界须复查存活进程且绝不自动强杀；卸载默认删除整个游戏目录并保护符号链接与自定义 Prefix（[ADR-0004](adr/0004-game-process-identification-and-uninstall.md)、[GameUninstallServiceTests.cs](../../tests/Cafe.Launcher.Tests/GameUninstallServiceTests.cs)）。
  - 高级内网例外仅放宽 DNS 公网解析判定，仍强制校验协议、端口并禁止 userinfo（[RemoteHttpUrlValidatorTests.cs](../../tests/Cafe.Launcher.Tests/RemoteHttpUrlValidatorTests.cs)）。
  - 操作互斥准入并区分「停止任务」（放弃续传）与暂停/直接退出（保留续传记录，见[领域术语](../../GLOSSARY.md)）；`LauncherAgreement.CurrentVersion` 升级时对已有用户重新征询协议同意。

### 自更新信任链与独立更新助手

```mermaid
flowchart LR
    API["远端发布元数据"] --> Trust["LauncherReleaseTrustValidator<br/>(版本 / URL 前缀 / Tag / 单段包名)"]
    Trust --> DL["LauncherUpdateDownloader<br/>(下载包与校验清单)"]
    DL --> Prep["LauncherSelfUpdatePreparation<br/>(生成更新命令与暂存路径)"]
    Prep -->|Windows 或 AppImage| Helper["Cafe.Launcher.Updater<br/>(独立 Native AOT 进程)"]
    Helper --> Verify["UpdateApplier 等待主进程退出<br/>PackageIntegrity 复核摘要"]
    Verify --> Apply["运行安装器或替换文件并重启"]
    Prep -->|Linux 系统包| Pkg["LinuxPackageUpdate<br/>复核 SHA-256 → 调用包管理器"]
```

[安装包选择器](../../src/Cafe.Launcher.Core/Services/Update/LauncherUpdatePackageSelector.cs)按平台和安装方式选择更新包。Linux `.tar.gz` 便携版需要手动更新；缺少匹配的包或 `SHA256SUMS` 时也会转到外部下载。应用内更新的校验步骤见 [ADR-0001](adr/0001-standalone-native-aot-updater.md)。

### 表现层与双主题策略

- **MVVM 与编译绑定**：`Cafe.Launcher.UI` 与宿主均启用 `AvaloniaUseCompiledBindingsByDefault=true`，基于 `CommunityToolkit.Mvvm` 组织状态与命令。
- **[消息反馈](design-system.md#消息反馈)**：各功能持有页内错误和任务结果，决定何时展示与清除。[LauncherUpdatePresenter](../../src/Cafe.Launcher.UI/Services/LauncherUpdatePresenter.cs) 在会话内协调版本标记、关于页与更新对话框，按请求顺序和已保存的通道过滤过期结果。[SnackbarService](../../src/Cafe.Launcher.UI/Services/SnackbarService.cs) 只负责提交和撤销临时消息，[SnackbarHostViewModel](../../src/Cafe.Launcher.UI/ViewModels/SnackbarHostViewModel.cs) 在 UI 线程管理排队、计时与交互。任务结果入口通过 `ShellPresentationWiring` 请求各层自行关闭，`ShellModalCatalog` 统一注册确认与详情。
- **诊断边界**：[ErrorDiagnostics](../../src/Cafe.Launcher.UI/Services/ErrorDiagnostics.cs) 从异常链提取异常类型、错误码、HTTP 状态码和套接字错误等字段。本地记录使用固定操作描述，技术详情与复制内容只拼接允许的字段。避免将原始异常、进程输出、凭据、Cookie 或 URL 查询串带入消息、日志和剪贴板。
- **Material 3 与 Fluent 边界**：主界面使用 `Shirasagi0012.MaterialColorUtilities` 生成动态配色。[独立崩溃报告窗口](design-system.md#独立崩溃报告窗口)运行在独立 `--crash-report` 进程中并单独加载 Fluent 资源，减少对主应用初始化的依赖（见 [ADR-0003](adr/0003-isolated-crash-reporting.md)）。
- **视频背景安全边界**：仅播放本地媒体文件，显式禁用播放列表、外部媒体引用与网络协议（[VideoBackgroundRuntimeTests.cs](../../tests/Cafe.Launcher.Tests/VideoBackgroundRuntimeTests.cs)）。

## 4. 测试分层架构

- **`Cafe.Launcher.Tests`（单元与契约测试）**：基于 `xunit.v3.mtp-v2`（Microsoft.Testing.Platform），覆盖 `Core`、`Updater.Core`、组合根契约、UI 样式契约、本地化资源契约及 `libmpv` 运行时加载测试，并受 `coverage.ps1` 核心覆盖率棘轮约束。
- **`Cafe.Launcher.HeadlessTests`（无头 UI 测试）**：基于 `Avalonia.Headless.XUnit`，在无真实显示器的环境下验证视图渲染、交互流程、键盘焦点与命中区域。

## 5. 关联仓库

调整接口端点、发行资产命名或用户可见行为时，须同步核对以下配套仓库：

| 仓库 | 职责 |
| --- | --- |
| [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend) | 发行元数据代理、更新说明与公告资源转换 |
| [Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) | 发行包下载镜像、同步与下载统计 |
| [Cafe.Launcher.Avalonia_Release](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia_Release) | 分发仓库（保留兼容下载链接与发行产物） |
| [bluearchive-cafe/docs](https://github.com/bluearchive-cafe/docs) | 中英文用户文档站源码 |
