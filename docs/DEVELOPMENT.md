# 开发指南

本指南覆盖开发环境准备、构建与测试命令、覆盖率门禁、视频背景运行库、依赖升级、CI、提交评审与发布流程。实现边界见[开发规范](../PROJECT_CONVENTIONS.md)，行为契约见[领域契约](../CONTEXT.md)，全部文档入口见[文档导航](README.md)。

## 环境与启动

Windows x64 为正式支持平台，Linux x64 为实验性支持。开始前请安装 [global.json](../global.json) 指定的 .NET SDK（`latestFeature` 允许同主次版本内使用较新 feature band）与 **PowerShell 7 (`pwsh`)**。完整工具链与依赖版本见[开发规范 §12](../PROJECT_CONVENTIONS.md#12-工具链与依赖)。

所有仓库脚本统一使用 `pwsh` 执行（在 Bash 下亦同）。Windows PowerShell 5.1 不支持 `??` 且可能错误解码中文输出。脚本默认关闭 .NET、MTP 与 Avalonia 遥测；全仓开启可空引用、编译绑定与警告视为错误（含 `AVLN3001`）。

在仓库根目录执行：

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

- `build.ps1` 先还原依赖再以 Debug 构建宿主引用图；已还原时可传 `-NoRestore` 跳过重复还原。
- `build.ps1` 默认**不**构建独立更新助手；需一并构建时传 `pwsh ./build.ps1 -IncludeUpdater`，只改助手时运行 `pwsh ./dev.ps1 updater`（构建助手并执行更新相关单元测试）。
- Windows x64 首次构建需本机具备 `curl` 与 7-Zip（`7z` 或 `7zz`），用于自动获取随包视频运行库（详见[视频背景运行库与专项验证](#视频背景运行库与专项验证)）。

### 调试与数据隔离

- **单实例隔离**：Debug 构建自动为单实例互斥体与信号追加 `_Dev` 后缀（如 `Local\Cafe_Launcher_SI_Dev`），避免调试时唤醒已安装的生产启动器。需并行运行多个 Debug 实例时，设置 `CAFE_LAUNCHER_DEV_INSTANCE`（如 `worktree2`），后缀变为 `_Dev_worktree2`。Release 构建不加后缀，保持与安装器 `AppMutex` 一致的生产契约。
- **用户数据隔离**：如需隔离设置、日志与缓存，设置 `CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY` 指向浅短目录（过长路径会触发 Unix 域套接字长度上限）：

```powershell
$env:CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY = (Join-Path $env:TEMP 'cafe-dev-data')
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

- **IDE 配置**：VS Code 默认 F5 配置「Cafe Launcher (Debug，隔离开发实例)」自动运行 `build (launcher)` 并注入 `CAFE_LAUNCHER_DEV_INSTANCE=vscode`，同时内置 `build`、`build (launcher)`、`build (updater)`、`watch`、`test: unit`、`test: headless`、`test: last failed unit`、`test: last failed headless`、`dev: i18n`、`dev: ui`、`dev: updater`、`verify` 等任务。Visual Studio / Rider 的 `Properties/launchSettings.json` 同样预置了隔离实例环境变量。

## 命令与验证

日常改动先跑受影响的聚焦检查，提交评审前运行完整验证：

```powershell
pwsh ./verify.ps1
```

`verify.ps1` 按顺序执行：四语言本地化契约检查 → Debug 构建（含独立更新助手 `build.ps1 -IncludeUpdater`）→ Unit 覆盖率与 Headless 测试 → 本机架构 RID（`win-x64` / `win-arm64` / `linux-x64` / `linux-arm64`）下宿主、单元测试工程与更新助手的还原和 Release 发布 → Release 资源契约与更新助手 `--help` 冒烟。RID 还原对 `packages.lock.json` 的改写会在 `finally` 中由 `PackageLockSnapshot.ps1` 按验证前字节自动复原。交付说明须如实列出通过项、失败项与未覆盖的平台或场景。

### 按改动类型选择检查

| 改动类型 | 优先运行的检查 |
| --- | --- |
| XAML、样式或控件模板 | `UiStyleContractTests`；较大 UI 改动运行 `pwsh ./dev.ps1 ui` |
| 资源键、占位符或翻译 | `pwsh ./dev.ps1 i18n`（或在本地构建传 `-p:UpdateLocalizationCatalog=true`） |
| 依赖版本或锁文件 | 按[依赖与 CI](#依赖与-ci)同步后运行 `InstallerContractTests` |
| 独立更新助手 | `pwsh ./dev.ps1 updater` |
| 重跑上次失败用例 | `pwsh ./test.ps1 -Suite Unit -LastFailed` 或 `-Suite Headless -LastFailed` |
| 视频播放器生命周期 | 按[视频背景运行库与专项验证](#视频背景运行库与专项验证)执行真机留存复测 |
| 其他逻辑改动 | `pwsh ./test.ps1 -Suite Unit -FilterClass '*<Target>Tests'` |
| 交付前 | `pwsh ./verify.ps1` |

### 常用命令速查

| 目的 | 命令 |
| --- | --- |
| 运行 Unit 与 Headless 全部测试 | `pwsh ./test.ps1` |
| 仅运行单个测试套件 | `pwsh ./test.ps1 -Suite Unit` 或 `-Suite Headless` |
| 按类或方法筛选（逗号分隔多类） | `pwsh ./test.ps1 -Suite Unit -FilterClass '*FooTests,*BarTests'`；方法用 `-FilterMethod` |
| 使用 Release 配置跑测试 | `pwsh ./test.ps1 -Configuration Release` |
| 重跑上次失败的测试（需指定单一套件） | `pwsh ./test.ps1 -Suite Unit -LastFailed` |
| 检查 UI 样式并运行 Headless | `pwsh ./dev.ps1 ui` |
| 构建更新助手并跑更新单元测试 | `pwsh ./dev.ps1 updater` |
| 同时构建宿主与独立更新助手（Debug） | `pwsh ./build.ps1 -IncludeUpdater` |
| 生成本地化目录并校验四语言契约 | `pwsh ./dev.ps1 i18n` |
| 仅校验四语言键、占位符与 XAML 引用 | `pwsh ./scripts/Test-LocalizationContract.ps1` |
| 运行核心业务覆盖率门禁（Unit） | `pwsh ./coverage.ps1`（已还原时可加 `-NoRestore`） |
| 打包 Windows / Linux 发行物 | `pwsh ./scripts/Build-Distribution.ps1 -Rids win-x64`（或 `linux-x64`） |
| 从 Windows 发布目录构建 Inno 安装器 | `pwsh ./scripts/New-WindowsInstaller.ps1` |
| 从图标源重新生成多平台图标资产 | `pwsh ./scripts/New-AppIconAssets.ps1` |

传给 `dotnet` 的工程路径统一使用正斜杠以兼容 Windows 与 Linux。

### 测试运行器与覆盖率说明

- `test.ps1` 基于原生 Microsoft.Testing.Platform 2，默认启用五分钟无活动挂起保护，空筛选直接失败。`-LastFailed` 读取对应套件最近一次 `TestResults/Tests/{Unit|Headless}.trx` 中的失败方法并重跑（不能与 `-FilterClass` / `-FilterMethod` / `-Suite All` 同用）。直接调用 `dotnet test` 时须使用 `--project <csproj>` 与 `--filter-class` 并保留挂起保护参数，禁止使用 VSTest 筛选语法。
- Avalonia 12 无参 `DispatcherTimer` 绑定创建线程。横幅轮播与游戏任务计时器在 UI 线程创建；轮播 ViewModel 通过 `PresentationEnvironment` 获取计时器，单元测试注入手动计时器，Headless 验证真实线程约束。
- `coverage.ps1` 仅对 `Unit` 套件采集 Cobertura 覆盖率，不对串行 `HeadlessTests` 插桩；棘轮仅守护 `Cafe.Launcher.Core` + `Cafe.Launcher.Updater.Core`，全单元套件覆盖率以参考值打印。口径与平台门槛见[开发规范 §12.3](../PROJECT_CONVENTIONS.md#123-覆盖率)。
- `HeadlessTests` 聚焦主窗口、对话框、设置、向导、游戏操作、卸载交互流、覆盖层焦点陷阱、系统托盘、隔离崩溃窗口与 UI 线程契约；Headless 在 Windows CI 验证，Linux CI 仅运行 Unit。`dotnet format` 按需作用于本次改动文件，不作为 CI 门禁。

## 视频背景运行库与专项验证

### 运行库获取与打包

- **Windows x64**：构建自动调用 [Restore-VideoBackgroundRuntime.ps1](../scripts/Restore-VideoBackgroundRuntime.ps1)（需 `curl` 与 `7z`/`7zz`），从 GitHub 下载 [manifest.json](../native/libmpv/manifest.json) 固定的 LGPL 构建并缓存至 `.artifacts/native/libmpv`，分别校验压缩包与 DLL 的 SHA-256（需代理时可先手动传入 `-Proxy`）。应用运行时绝不联网下载播放器。发布目录须包含 `libmpv/win-x64/libmpv-2.dll`、清单、来源与许可证。
- **Linux x64**：DEB、RPM、Arch 系统包声明发行版 libmpv 依赖；tar.gz 与 AppImage 通过 [Restore-UnixVideoRuntime.ps1](../scripts/Restore-UnixVideoRuntime.ps1) 获取 [unix-manifest.json](../native/libmpv/unix-manifest.json) 固定的 LGPL 运行库（含 libva 与 Debian ALSA 后备库）并逐文件校验 SHA-256（还原需 `tar`、`curl`，Unix 还需 `ar` 与 `xz`，Windows 需 7-Zip）。随包 libmpv 最高需要 glibc 2.35 与 `GLIBCXX_3.4.29`，加载失败时回退系统固定路径的 libmpv；仍不可用或安全选项设置失败时回退静态背景。
- **安全与兼容**：运行时只查应用目录与固定系统路径，不搜索用户目录；传给 libmpv 的路径先归一化为本地绝对路径，禁止顶层 URL 绕过嵌套协议限制。Ubuntu 24.04 的 libmpv 0.37 旧版背景色属性与截图参数兼容由原生测试覆盖。升级运行库须同步清单、许可证、来源说明与[开发规范 §12](../PROJECT_CONVENTIONS.md#12-工具链与依赖)并完成原生冒烟。

### Native AOT 与发行物校验

- [Build-Distribution.ps1](../scripts/Build-Distribution.ps1) 按目标 RID 显式传入 `BackgroundVideoRid`，避免引用工程清除 `RuntimeIdentifier` 后错选宿主资源。
- **Windows x64** 主程序与更新助手在 Windows 主机以 Native AOT 发布（需 Visual Studio「使用 C++ 的桌面开发」与 Windows SDK）。便携 ZIP 与 Inno 安装器均从同一发布目录收录 `Cafe.Launcher.exe` 与 `Cafe.Launcher.Updater.exe`，打包前必须通过：

```powershell
pwsh ./scripts/Test-WindowsPublishOutput.ps1 -PublishDir <发布目录>
```

校验脚本核对主程序、更新助手、播放器、清单与许可证，并拒绝混入旧托管产物的目录。`native/libmpv/COPYING*` 固定 LF 行尾以保证跨平台哈希一致。

- **Windows 原生行为验收**：验证 Native AOT 产物时应实际创建桌面快捷方式（原生 Shell Link COM）并核对 `run.bat` 目标、工作目录与图标；验证 Inno 从旧托管版覆盖升级到 Native AOT 时，应使用独立安装目录、数据目录与游戏目录，确认新版可启动、[旧文件清单](../installer/windows/LegacyJitFiles.iss)已清理且用户数据与游戏目录无损。
- **Linux x64** Release 主程序保持自包含 .NET；仅 AppImage 附带 Native AOT 更新助手 `usr/bin/Cafe.Launcher.Updater`（构建需 `clang` 与 `zlib1g-dev`），tar.gz 与系统包不附带。DEB / RPM / Arch 自更新复用 `/usr/bin/cafe-launcher` 包装器标记，在交互终端调用 `sudo` 与对应包管理器（RPM 路径要求 Fedora 系 DNF）；内嵌 `/bin/sh` 脚本须统一 LF 行尾。

### 播放器留存复测

涉及播放器生命周期改动时，须在 Windows x64 真机窗口复测（保持窗口在前台，失焦会暂停播放）。可用 FFmpeg 生成 1080p30 测试视频或通过 `-VideoPath` 指定本地视频：

```powershell
New-Item -ItemType Directory -Force .artifacts/video-background
ffmpeg -f lavfi -i 'testsrc2=size=1920x1080:rate=30' -t 20 -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -an -n .artifacts/video-background/test-1080p30.mp4
pwsh ./scripts/Test-VideoBackgroundRetention.ps1 -ExerciseSettings -Cycles 8 -SteadySeconds 60
```

脚本以 `VideoRetentionTest=true` 在 `.artifacts/video-retention-build` 单独构建带复测入口的 Debug 版本（普通 Debug/Release 均不含该入口），使用隔离数据目录记录真实帧率、播放器/渲染器计数、原生分配、进程内存与 GPU 内存，逐轮检验释放、重建与设置保存/放弃。要求与边界见[视频背景研究记录](research/video-background-prototype.md#复测要求)，未关闭风险以[审计台账](../CODEBASE_AUDIT.md)为准。

## 依赖与 CI

- NuGet 版本集中声明于 [Directory.Packages.props](../Directory.Packages.props)，工程文件不单独写 `Version`（仅 Headless 的 xUnit 保留 `VersionOverride` 例外）。根 [Directory.Build.props](../Directory.Build.props) 统一仓库级属性（含 `IsPackable=false`、Release `DebugType=none` 与无 RID 锁文件约定）；[tests/Directory.Build.props](../tests/Directory.Build.props) 统一 MTP 属性与公共测试包。
- `.NET SDK` 以 [global.json](../global.json) 为唯一来源，libmpv 版本以 `native/libmpv/*.json` 为准，CI 启用 `RestoreLockedMode`（锁文件漂移触发 `NU1004`）。

升级依赖顺序：

1. 更新 [Directory.Packages.props](../Directory.Packages.props)（或 [global.json](../global.json) / 工作流 `dotnet-version`），执行 `dotnet restore` 并核对 `packages.lock.json` 变更。
2. 同步[开发规范 §12 版本表](../PROJECT_CONVENTIONS.md#12-工具链与依赖)，运行 `InstallerContractTests` 校验一致性。
3. 运行 `pwsh ./scripts/New-ThirdPartyNotices.ps1` 再生 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)。
4. 检查锁文件差异：`verify.ps1` 与 `Build-Distribution.ps1` 均会自动恢复 RID 段改写；仅手动执行带 `-r` 的 `dotnet restore` 时需自行剔除 RID 副作用。

CI 工作流定义在 [.github/workflows/](../.github/workflows/)，第三方 Action 全部锁定 40 位提交 SHA，缓存键取中央包版本文件并关闭 `setup-dotnet` 重复缓存；测试与覆盖率报告保留 7 天，发布中转产物保留 1 天。

## 提交与评审

- 提交信息遵循 **Conventional Commits**，描述与正文可使用中文，例如：`fix(settings): 修复切换语言后法律信息不显示`。Dependabot 合并使用 `chore(deps): ...`。
- PR 评审需说明实际问题、最终行为、关联 Issue 与验证结果；可见 UI 变动附截图。
- 提交问题前先搜索 [Issues](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues)，附版本、平台与复现步骤；用户排障指引由[反馈指南](https://docs.bluearchive.cafe/cafe-launcher/feedback)维护。

## 发布

仅在明确发布版本时执行 `pwsh ./release.ps1 <semver>`。脚本会校验 [CHANGELOG_RELEASE.md](../CHANGELOG_RELEASE.md) 已具备目标版本标题，随后更新版本号、提交、打标签并原子推送（预发布递增预发布号，如 `1.1.0-beta.7` → `1.1.0-beta.8`）。

- 默认遇到工作区脏状态或同名标签即中止；`-Force` 允许覆盖本地改动与同名标签（远端标签须仍指向预检对象，分支必须快进）。`-DryRun` 仅预览，`-SkipPush` 仅本地提交并打标签。
- [CHANGELOG_RELEASE.md](../CHANGELOG_RELEASE.md) 仅维护当前版本：正文面向用户、使用界面规范术语，保留 `> [!WARNING]`，且在普通说明句之外将工程与架构细节统一放入末尾唯一的 `<details>` 折叠块（应用内查看器忽略原始 HTML 块）。
- 发布横幅以 16:9 成品 PNG（宽 1920–2400 px）提交至 `docs/assets/release-banners/<tag>.png`（历史横幅保留原名），在发布说明中引用对应标签的 raw 地址，提交前通过 `ReleaseChangelogContractTests` 与 `ReleaseBannerContractTests`。

## 文档职责

[文档导航](README.md)负责统一查找入口；每条规则只在唯一权威文档维护，其余文档只做引用。

| 文档 | 权威范围 |
| --- | --- |
| [中文 README](../README.md) / [English README](../README.en.md) | 产品简介、平台支持、下载、快速开始与参与开发入口 |
| [AGENTS.md](../AGENTS.md) | 编码代理任务路由与工作循环 |
| 本指南 | 环境、命令、测试、覆盖率、视频运行库、依赖、CI、提交与发布 |
| [PROJECT_CONVENTIONS.md](../PROJECT_CONVENTIONS.md) | 程序集边界、编码、XAML、日志、本地化、DI、持久化、网络与测试规范 |
| [CONTEXT.md](../CONTEXT.md) | 领域概念与必须保持的产品行为契约 |
| [UBIQUITOUS_LANGUAGE.md](../UBIQUITOUS_LANGUAGE.md) | 界面术语、四语言译名与翻译口径 |
| [设计规范](design/design-system-spec.md) | 现行设计 Token、组件规格、表面解剖与无障碍标准 |
| [视觉走查清单](design/design-walkthrough-checklist.md) | 交付前手工与无头视觉验收检查项 |
| [设计资料索引](design/README.md) | `docs/design/` 现行规范与归档记录索引 |
| [ADR 索引](design/adr/README.md) | 核心架构决策索引与准入准则（正文保留决策背景） |
| [CODEBASE_AUDIT.md](../CODEBASE_AUDIT.md) | 当前审计发现、已接受风险与台账维护规则 |
| [研究记录索引](research/README.md) | 专项实测报告与验证边界 |
| [隐私政策](../PRIVACY.md) | 信息处理、网络访问、本地留存与用户选择 |
| [用户协议](../TERMS.md) | 使用条件、许可分发、账号风险与免责条款 |

变更架构、命令或规则时须同步对应权威文档与 `AGENTS.md` 路由；移动文件或重命名标题时检查全仓相对链接与锚点。[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) 由脚本生成，[CHANGELOG_RELEASE.md](../CHANGELOG_RELEASE.md) 随发布维护，[CODEBASE_AUDIT.md](../CODEBASE_AUDIT.md) 仅通过实际审计更新。

### 配套用户文档站

用户操作文档源码位于 [bluearchive-cafe/docs](https://github.com/bluearchive-cafe/docs)（本地配套工作区 `cafe-docs`）。涉及用户可见行为变化时，须在配套工作区可用或发布前同步 `docs/cafe-launcher/` 与 `docs/en/cafe-launcher/`；本仓库独立迭代可先完成实现与验证，并在交付说明中记录待同步项。

更新用户文档须以当前 XAML、ViewModel、设置模型与发布工作流为准，中英文保持同等范围、章节锚点与旧入链，截图与现版本不一致时显式标注，开发实现细节留在本仓库。在文档站仓库验证：

```powershell
npm ci
npm run docs:build
```

构建后核对中英文内部链接、锚点与语言切换；本地同步不等于上线，推送后由文档站工作流自动部署。
