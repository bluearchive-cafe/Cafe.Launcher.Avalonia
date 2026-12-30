# 本地开发与测试指南

本文档面向参与 Cafe Launcher 开发的贡献者，说明环境搭建、日常脚本入口、测试与覆盖率门禁，以及 NuGet 供应链维护规范。

## 1. 环境准备

- **.NET SDK**：安装与根目录 [global.json](../../global.json) 匹配的 .NET SDK（测试运行器固定为 `Microsoft.Testing.Platform`）。
- **PowerShell 7 (`pwsh`)**：根目录与 `scripts/` 下的自动化脚本统一使用 `pwsh` 执行。
- **Windows 视频背景运行时**：在 Windows 上首次构建 `Cafe.Launcher.UI` 时，MSBuild 目标 `RestoreVideoBackgroundRuntime` 会自动调用 [Restore-VideoBackgroundRuntime.ps1](../../scripts/Restore-VideoBackgroundRuntime.ps1) 将校验后的 `libmpv` 还原至 `.artifacts/native/libmpv/`。
- **Native AOT 工具链（仅 Release / `verify.ps1` 需要）**：
  - Windows：安装 Visual Studio C++ 桌面开发工作负载（MSVC 链接器）。
  - Linux：安装 `clang`、`zlib1g-dev` 及 `libmpv2` 等系统依赖（完整清单见 [.github/workflows/release.yml](../../.github/workflows/release.yml)）。

## 2. 常用脚本入口

根目录提供了一套面向不同开发阶段的脚本，无需手工拼接冗长的 `dotnet` 命令：

| 脚本 | 用途 | 常用示例 |
| --- | --- | --- |
| [build.ps1](../../build.ps1) | 构建主程序（Debug） | `pwsh ./build.ps1 -IncludeUpdater` |
| [dev.ps1](../../dev.ps1) | 按领域执行快速反馈循环 | `pwsh ./dev.ps1 ui` / `i18n` / `updater` |
| [test.ps1](../../test.ps1) | 运行单元或无头测试，支持按类/方法筛选及失败重跑 | `pwsh ./test.ps1 -Suite Unit -FilterClass '*Download*'`<br>`pwsh ./test.ps1 -Suite Unit -LastFailed` |
| [coverage.ps1](../../coverage.ps1) | 采集 `Cafe.Launcher.Tests` 覆盖率并校验 Core 覆盖率棘轮 | `pwsh ./coverage.ps1` |
| [verify.ps1](../../verify.ps1) | 提交前全量本地门禁（对齐 CI） | `pwsh ./verify.ps1` |

### `dev.ps1` 三个快捷任务

- `pwsh ./dev.ps1 ui`：运行 `*UiStyleContractTests` + 全量 `Headless` 界面测试。
- `pwsh ./dev.ps1 i18n`：重新生成本地化目录并运行本地化契约校验。
- `pwsh ./dev.ps1 updater`：构建 `Cafe.Launcher.Updater` 并运行更新器相关单元测试。

### `verify.ps1` 做了什么？

`verify.ps1` 按顺序执行以下检查，且在结束时自动恢复 `packages.lock.json` 快照：

1. 本地化契约扫描（`Test-LocalizationContract.ps1`，无 dotnet 依赖、快速失败）。
2. 全解决方案还原 + Debug 构建（含自更新助手）。
3. 单元套件覆盖率采集与棘轮校验（`coverage.ps1`）。
4. Avalonia 无头测试套件（`Headless`）。
5. 当前平台 RID 的 Release 构建与 `*ResxResourceContractTests`。
6. Release + Native AOT 发布 `Cafe.Launcher.Updater` 并执行 `--help` 冒烟验证。

## 3. 测试与覆盖率规范

- **双测试套件**：
  - `Cafe.Launcher.Tests`：快速单元测试、契约测试与运行时测试（并行执行）。
  - `Cafe.Launcher.HeadlessTests`：Avalonia Headless UI 渲染、交互与视觉基线测试。若基线截图断言失败，会在 `TestResults/Golden/` 输出 `*-actual.png` 与 `*-diff.png`。
- **防挂起守卫**：`test.ps1` 与 `coverage.ps1` 均通过 Microsoft.Testing.Platform 的 `--hangdump` 扩展设置 5 分钟无活动超时，避免异步死锁永久卡住。
- **核心覆盖率棘轮**：[coverage.ps1](../../coverage.ps1) 仅对核心业务程序集（`Cafe.Launcher.Core` + `Cafe.Launcher.Updater.Core`）执行行覆盖率与分支覆盖率底线检查，不对表现层强制全局高棘轮。
- **严格数据目录隔离**：所有测试必须通过注入 `LauncherDataRoot` 或测试环境变量隔离目录，不得触碰本机真实 `%LOCALAPPDATA%\cafe-launcher` 或 `~/.local/share/cafe-launcher`。
- **测试编写约定**：不引入第三方 Mocking 框架，共享替身手写并置于 `tests/TestDoubles/`（如 `RecordingDiagnostics`、`StubDownloadTransport`、`StubRemoteHttpTransport`、`StubGameOperationExecutor`、`TestGameProcessTracker`、`MutableTimestampClock`）；临时目录与仓库资源优先复用 `TestDirectory` 与 `TestRepository`；主窗口测试通过 `MainWindowTestContext` / `LauncherTestGraph` 走真实 DI 装配并仅替换不确定接缝。异步等待统一使用 `TestWait.UntilAsync`（Headless 用 `HeadlessTestHost.WaitUntilAsync`）；平台受限用例用 `Assert.SkipUnless` / `Assert.SkipWhen` 显式跳过，禁止早期 `return`。
- **日志口径与 UI 线程**：生产日志统一经注入的 `LocalDiagnostics` 记录（仅 `Program.cs` 与 `UnifiedLogger` 自身可直调 `UnifiedLogger`），异步日志传 `CancellationToken.None`，严禁写入凭据、Cookie 或 URL 查询串；UI 交互热路径禁止 sync-over-async 阻塞界面线程。级别口径：`Fatal`（进程即将退出）、`Error`（关键流程失败/未处理异常）、`Warn`（可恢复异常）、`Info`（启停与关键流程成功）、`Debug`（中间状态、耗时、清单差异）、`Verbose`（默认关闭）。

## 4. 依赖管理与 NuGet 锁文件规则

版本和还原规则见 [Directory.Packages.props](../../Directory.Packages.props) 与 [Directory.Build.props](../../Directory.Build.props)。指定 RID 会改变锁文件中的依赖图，因此 [CI](../../.github/workflows/build.yml) 对无 RID 还原启用锁定模式，在指定 RID 的还原步骤中显式关闭。`verify.ps1` 和 `Build-Distribution.ps1` 结束时通过[快照](../../scripts/PackageLockSnapshot.ps1)恢复原始锁文件。

1. **集中声明版本**：新增或升级 NuGet 包时，只在 `Directory.Packages.props` 中声明 `<PackageVersion>`，不要在 `.csproj` 内写 `Version`。
2. **保持无 RID 锁文件**：提交的 `packages.lock.json` 固定为无 RID 的 `net10.0` 依赖图。若本地手动执行了带 `-r` 参数的 `dotnet restore` 导致锁文件写入 RID 段落，提交前须恢复锁文件或使用 `dotnet restore Cafe.Launcher.slnx`（无 `-r`）重新对齐。
3. **更新第三方许可声明**：新增、移除或升级生产项目 NuGet 依赖后，先还原无 RID 依赖图，避免将平台专用编译工具写入声明，再重新生成并提交变更：
   ```powershell
   dotnet restore Cafe.Launcher.slnx
   pwsh ./scripts/New-ThirdPartyNotices.ps1
   ```
4. **漏洞审计**：`NuGetAuditMode=all` 覆盖直接和传递依赖。还原时报告的漏洞警告按错误处理，请核对受影响的版本并升级依赖。

## 5. 工具链与依赖版本

升级时先修改 [SDK 配置](../../global.json)、[集中包配置](../../Directory.Packages.props)或对应的原生运行时清单，再同步下表。[InstallerContractTests](../../tests/Cafe.Launcher.Tests/InstallerContractTests.cs) 会核对版本。

| 工具/库 | 版本 | 用途 |
| --- | --- | --- |
| .NET SDK | 10.0.404 | 本地按 `latestFeature` 选择兼容 SDK，CI 使用指定版本 |
| Avalonia / Avalonia.Desktop | 12.2.2 | 桌面界面 |
| Avalonia.Controls.ColorPicker | 12.2.2 | 主题色选择器 |
| Avalonia.Themes.Fluent | 12.2.2 | 基础控件主题 |
| Avalonia.Headless.XUnit | 12.2.2 | 无头界面测试 |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | Debug 界面诊断 |
| MarkView.Avalonia | 12.5.1 | Markdown 渲染 |
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 源生成器 |
| Material.Icons.Avalonia | 3.0.2 | 图标 |
| Shirasagi0012.MaterialColorUtilities | 0.2.0 | 动态主题取色 |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | 依赖注入 |
| Serilog | 4.4.2 | 结构化日志 |
| Serilog.Sinks.Async | 2.2.0 | 异步日志写入 |
| Serilog.Sinks.File | 8.0.0 | 滚动日志文件 |
| libmpv（Windows x64） | 2026-12-08-afd386480c | [Windows 清单](../../native/libmpv/manifest.json) |
| libmpv（Linux x64 便携包） | mpv 0.41.0，ic-plugin-videocodecs v0.1.1 | [Linux 清单](../../native/libmpv/unix-manifest.json) |
| xunit.v3.mtp-v2 | 4.0.4 | 单元测试；无头测试的兼容版本见下文 |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | 两套测试共用的运行器集成 |
| Microsoft.Testing.Extensions.TrxReport | 2.5.3 | TRX 报告 |
| Microsoft.Testing.Extensions.HangDump | 2.5.3 | 无活动超时保护 |
| Microsoft.Testing.Extensions.CodeCoverage | 18.12.0 | 覆盖率采集 |
| Inno Setup | 7.0+ | [Windows 安装器编译要求](../../scripts/New-WindowsInstaller.ps1) |

`Avalonia.Headless.XUnit` 依赖特定的 xUnit 扩展接口。[无头测试项目](../../tests/Cafe.Launcher.HeadlessTests/Cafe.Launcher.HeadlessTests.csproj) 因此用 `VersionOverride` 单独指定 xUnit 版本。升级适配器时，先确认可以发现并执行无头测试，再调整该例外。
