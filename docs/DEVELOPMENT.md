# 开发指南

本指南说明如何准备环境、运行验证并交付 Cafe Launcher。实现约束见 [PROJECT_CONVENTIONS.md](../PROJECT_CONVENTIONS.md)，产品行为见 [CONTEXT.md](../CONTEXT.md)，全部文档入口见[文档导航](README.md)。

## 环境与启动

Windows 是支持平台，macOS 与 Linux 构建为实验性。先安装 [global.json](../global.json) 指定的 .NET SDK 和 PowerShell 7；SDK 的 `latestFeature` 策略允许在同一 major/minor 内使用较新的 feature band。工具链版本见[规范 §12](../PROJECT_CONVENTIONS.md#12-工具链与依赖)。

所有仓库脚本都使用 `pwsh`，从 Bash 调用时也一样。Windows PowerShell 5.1 无法解析脚本中的 `??`，也可能错误解码中文输出。脚本关闭 .NET、MTP 与 Avalonia 遥测；构建启用可空引用、编译绑定和警告视为错误。

在仓库根目录运行：

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

`build.ps1` 先还原依赖，再以 Debug 构建宿主引用图（已还原依赖时可传 `-NoRestore` 跳过重复还原）。它不默认构建独立更新助手；需要一并构建时传 `pwsh ./build.ps1 -IncludeUpdater`，只改助手时用 `pwsh ./dev.ps1 updater`（构建助手并运行更新相关单元测试）。

### 调试与数据隔离

Debug 构建默认使用独立的单实例标识后缀（`_Dev`，如 `Local\Cafe_Launcher_SI_Dev`），调试或 `dotnet run` 不会唤醒本机已安装的生产启动器，也不会被生产实例拦截。需要同时运行多个 Debug 实例时，设置环境变量 `CAFE_LAUNCHER_DEV_INSTANCE`（例如 `worktree2`），后缀会变为 `_Dev_worktree2`，互斥体与显示/启动信号相互隔离。Release 构建不带后缀，保持与安装器 `AppMutex` 一致的生产契约。

需要隔离设置、日志和缓存等用户数据时，设置 `CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY`（测试隔离覆盖变量，生产默认不设置）指向浅短目录（路径过深会触发 Unix 域套接字长度上限）：

```powershell
$env:CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY = (Join-Path $env:TEMP 'cafe-dev-data')
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

在 VS Code 中打开本仓库后，默认 F5 配置「Cafe Launcher (Debug，隔离开发实例)」先执行 `build (launcher)` 任务，并自动带上 `CAFE_LAUNCHER_DEV_INSTANCE=vscode`；另有「Debug，默认单实例」与 Attach 配置。任务列表还内置了 `build`、`build (launcher)`、`build (updater)`、`watch`、`test: unit`、`test: headless`、`test: last failed unit`、`test: last failed headless`、`dev: i18n`、`dev: ui`、`dev: updater` 和 `verify`。在 Visual Studio / Rider 中调试项目时，`Properties/launchSettings.json` 同样注入了隔离实例环境变量。

Windows x64 首次构建还需要 curl 与 7-Zip，见下方[视频背景运行库与专项验证](#视频背景运行库与专项验证)。

## 命令与验证

先运行受影响的检查，再运行完整验证。请求评审前执行：

```powershell
pwsh ./verify.ps1
```

验证顺序为：本地化契约 → Debug 构建（含独立 Updater，`build.ps1 -IncludeUpdater`）→ 两套测试与覆盖率 → 当前平台本机架构 RID（`win-x64`／`win-arm64`／`osx-x64`／`osx-arm64`／`linux-x64`／`linux-arm64`）下宿主、单元测试工程与独立 Updater 的还原和 Release 发布；最后运行 Release 资源契约及 Updater `--help` 冒烟测试。成功构建必须零警告；交付时记录通过项、失败项和未覆盖的平台或场景。覆盖率口径与平台门槛见[规范 §12.3](../PROJECT_CONVENTIONS.md#123-覆盖率)；RID 还原改写的 `packages.lock.json` 会在 `finally` 中通过 `PackageLockSnapshot.ps1` 按验证前字节自动恢复，无需手动 `git restore`。

### 按改动类型选择检查

| 改动 | 先运行 |
| --- | --- |
| XAML、样式或控件模板 | `UiStyleContractTests`；较大 UI 改动运行 `pwsh ./dev.ps1 ui` |
| 有意改变视觉 | `pwsh ./test.ps1 -UpdateGolden`，审阅并提交 `tests/Cafe.Launcher.HeadlessTests/Baselines/` 中的 PNG |
| 资源键、占位符或翻译 | `pwsh ./dev.ps1 i18n`（或在本地构建时传 `-p:UpdateLocalizationCatalog=true` 自动刷新） |
| 依赖版本或锁文件 | 按[依赖与 CI](#依赖与-ci)执行，并运行 `InstallerContractTests` |
| 独立更新助手 | `pwsh ./dev.ps1 updater`（构建助手并跑更新相关单元测试） |
| 上次失败的用例 | `pwsh ./test.ps1 -Suite Unit -LastFailed` 或 `-Suite Headless -LastFailed` |
| 播放器生命周期 | 按[视频背景运行库与专项验证](#视频背景运行库与专项验证)执行生产场景复测 |
| 其他行为变更 | `pwsh ./test.ps1 -Suite Unit -FilterClass '*<Target>Tests'` 等聚焦检查 |
| 交付前 | `pwsh ./verify.ps1` |

### 常用命令

| 目的 | 命令 |
| --- | --- |
| 运行 Unit 与 Headless 两套测试 | `pwsh ./test.ps1` |
| 只运行一个套件 | `pwsh ./test.ps1 -Suite Unit` 或 `-Suite Headless` |
| 按类或方法筛选 | `pwsh ./test.ps1 -Suite Unit -FilterClass '*VersionComparerTests'`；方法用 `-FilterMethod` |
| 使用发布 CI 配置 | `pwsh ./test.ps1 -Configuration Release` |
| 检查 UI 样式并运行 Headless | `pwsh ./dev.ps1 ui` |
| 构建独立更新助手并跑更新相关单元测试 | `pwsh ./dev.ps1 updater` |
| 同时构建宿主与独立更新助手（Debug） | `pwsh ./build.ps1 -IncludeUpdater` |
| 重跑上次失败的测试 | `pwsh ./test.ps1 -Suite Unit -LastFailed`（需指定单一 `-Suite`） |
| 一次指定多个筛选类 | `pwsh ./test.ps1 -Suite Unit -FilterClass '*FooTests,*BarTests'`（逗号分隔） |
| 刷新本地化目录并检查四语言契约 | `pwsh ./dev.ps1 i18n` |
| 仅检查四语言键与占位符 | `pwsh ./scripts/Test-LocalizationContract.ps1` |
| 运行覆盖率门禁 | `pwsh ./coverage.ps1`（已还原时可加 `-NoRestore`） |
| 再生 Windows 黄金截图 | `pwsh ./test.ps1 -UpdateGolden` |
| 打包 Windows 发行物（Windows 主机） | `pwsh ./scripts/Build-Distribution.ps1 -Rids win-x64` |
| 打包 macOS 与 Linux 发行物 | `pwsh ./scripts/Build-Distribution.ps1 -Rids osx-arm64,linux-x64` |
| 用 Windows 发布目录制作安装器 | `pwsh ./scripts/New-WindowsInstaller.ps1` |
| 从宿主图标源再生平台图标 | `pwsh ./scripts/New-AppIconAssets.ps1` |

验证脚本传给 `dotnet` 的工程路径使用正斜杠，兼容 Windows、macOS 与 Linux；不要把仅 PowerShell 能归一化的反斜杠路径直接传给原生命令。

`test.ps1` 使用原生 Microsoft.Testing.Platform，保留五分钟无活动挂起保护，空筛选返回失败。类名和方法名筛选支持首尾 `*`，`-FilterClass` 额外接受逗号分隔的多个模式（展开为多个原生 `--filter-class`）。`-LastFailed` 读取对应套件最近一次 `TestResults/Tests/{Unit|Headless}.trx` 中 `Failed`/`Error`/`Timeout` 的方法并重跑（Theory 多行失败合并到方法级），不能与 `-FilterClass`、`-FilterMethod` 或 `-UpdateGolden` 同用，也不能配 `-Suite All`；未找到失败项时打印说明并以 0 退出。部分测试失败时脚本结尾也会打印对应的 `-LastFailed` 命令。直接调用时使用 `dotnet test --project <csproj>` 与 `--filter-class`，并保留挂起保护参数；不要使用 VSTest 筛选参数。运行带 `--no-restore` 的命令前先还原依赖。

Avalonia 12 的无参 `DispatcherTimer` 绑定创建线程。横幅轮播和游戏任务计时器在 UI 线程创建。轮播 ViewModel 通过 `PresentationEnvironment` 创建并持有计时器，普通单元测试在同一接缝提供手动计时器，Headless 验证真实计时器的线程约束。[Avalonia 12.2.2 源码](https://github.com/AvaloniaUI/Avalonia/blob/12.2.2/src/Avalonia.Base/Threading/DispatcherTimer.cs#L12-L18)

Windows CI 的 Debug 阶段通过 `coverage.ps1`（支持 `-NoRestore`）运行 Unit 与 Headless 并生成 TRX 与 Cobertura 报告，收集失败时报错并保留已有产物；范围、口径与门槛见[规范 §12.3](../PROJECT_CONVENTIONS.md#123-覆盖率)，测试设施见[规范 §8](../PROJECT_CONVENTIONS.md#8-测试)。

XAML 或样式变更先运行 `UiStyleContractTests`，较大 UI 改动运行 `dev.ps1 ui`。只有有意改变视觉时才使用 `-UpdateGolden`；该参数不能与筛选或 `-Suite Unit` 混用。Headless 与黄金截图在 Windows 验证，Linux CI 只运行 Unit。`dotnet format` 按需用于本次触及的文件，不是 CI 门禁。

设置页布局矩阵可用 `pwsh ./test.ps1 -Suite Headless -FilterMethod '*Visual_Settings_AllCategoriesKeepCopyAndActionsSeparate'` 单独运行。每个语言和主题组合使用独立窗口，在窗口内遍历两档尺寸、三档文字缩放和六个设置分类。

设置下拉菜单矩阵可用 `pwsh ./test.ps1 -Suite Headless -FilterMethod '*SettingsSelect_AllCategoriesLanguagesAndTextScales_KeepChecksAndReadableRows'` 单独运行。每种语言使用一个窗口验证亮暗主题，每个分类依次验证 100%、150%、200% 字号下的真实下拉菜单。

设置页标题对齐矩阵可用 `pwsh ./test.ps1 -Suite Headless -FilterMethod '*Visual_SettingsHeader_TitlesAndCloseButtonShareVerticalCenter'` 单独运行。每种语言复用一个 1024×640 窗口，在 100%、150%、200% 字号下遍历全部六个设置分类。

任务悬浮卡片布局矩阵可用 `pwsh ./test.ps1 -Suite Headless -FilterMethod '*GameTask_FloatsAboveSplitButtonWithoutMovingIt'` 单独运行。每个语言和主题组合复用一个窗口，在两档尺寸和 100%、125%、150% 字号下检查主操作执行前后的卡片与拆分按钮位置。

描边和分隔线的像素对齐可用 `pwsh ./test.ps1 -Suite Headless -FilterMethod '*Visual_DecorativeBordersAndDividers_SnapToDevicePixels'` 单独检查。测试复用一个窗口，每个界面状态依次检查 100%、125%、150%、175%、200% 显示缩放下的边界坐标；切换缩放时先隐藏窗口，跳过显示状态下的 Skia 整帧渲染，重新显示仍会按新 DPI 触发布局。

## 视频背景运行库与专项验证

Windows x64 构建自动调用 [Restore-VideoBackgroundRuntime.ps1](../scripts/Restore-VideoBackgroundRuntime.ps1)。脚本需要 curl 与 `7z` 或 `7zz`，首次从 GitHub 获取固定 LGPL 构建，缓存在 `.artifacts/native/libmpv`，分别校验压缩包和 DLL 的 SHA-256。需要代理时可先手动调用恢复脚本并传入 `-Proxy`。应用运行时不下载播放器。

升级运行库时，同步 [manifest.json](../native/libmpv/manifest.json)、许可证和来源说明，并完成原生冒烟验证。发布输出应包含 `libmpv/win-x64/libmpv-2.dll`、清单、来源和许可证；产品播放与缩略图规则见[领域契约](../CONTEXT.md#设置与操作)。Linux 的 deb、rpm 和 Arch 安装包声明系统 libmpv 依赖；Linux tar.gz、AppImage 和 macOS ZIP 通过 [Restore-UnixVideoRuntime.ps1](../scripts/Restore-UnixVideoRuntime.ps1) 获取 [unix-manifest.json](../native/libmpv/unix-manifest.json) 固定的 LGPL 运行库和许可证，逐文件验证 SHA-256。Linux 随包提供 libva 和 Debian ALSA 后备库（清单记录二进制包与对应源代码地址）；仍依赖操作系统的图形、字体、音频服务及 ALSA 配置。还原 Linux 运行库需要 `tar`、`curl`；Unix 上还需 `ar` 与 `xz`，Windows 上需要 7-Zip。macOS ZIP 同时生成包含 ZIP 校验值的 Homebrew Cask。运行时仅检查应用目录和固定系统路径，不搜索用户目录；缺少库、依赖或必要的本地媒体安全选项时回退到静态背景。各平台仍需实际设备验证。

Linux 随包 libmpv 的 ELF 依赖最高需要 glibc 2.35 与 `GLIBCXX_3.4.29`；若无法加载，会尝试系统固定位置的 libmpv。Ubuntu 24.04 的 libmpv 0.37 使用旧的背景色属性和截图命令参数，本地媒体安全限制、首帧与属性兼容由原生测试覆盖。媒体路径在传给 libmpv 前归一化为本地绝对路径，避免顶层 URL 绕过嵌套协议限制；安全选项设置失败时不跳过该限制。

[Build-Distribution.ps1](../scripts/Build-Distribution.ps1) 按目标 RID 显式传递 `BackgroundVideoRid`，避免引用工程清除 `RuntimeIdentifier` 后误选构建机资源。Windows x64 主程序和更新助手在 Windows 主机上以 Native AOT 发布，需要 Visual Studio 的「使用 C++ 的桌面开发」工作负载及 Windows SDK。发布 CI 在 Windows 作业中生成便携 ZIP 和 Inno 安装包，两者从同一发布目录收录 `Cafe.Launcher.exe` 和 `Cafe.Launcher.Updater.exe`。Windows ZIP 和安装器打包前都运行：

```powershell
pwsh ./scripts/Test-WindowsPublishOutput.ps1 -PublishDir <发布目录>
```

Windows 游戏快捷方式通过原生 Shell Link COM 接口写入 `.lnk`。验证主程序的 Native AOT 发布产物时，应实际创建快捷方式并核对 `run.bat` 目标、游戏工作目录与图标。

验证 Inno 从托管版覆盖升级到 Native AOT 时，使用独立的安装目录、用户数据目录和游戏目录。确认新版能启动，[旧文件清单](../installer/windows/LegacyJitFiles.iss)中的文件已清除，且用户数据和游戏文件未变。安装器仅在识别到旧安装标记与托管入口文件后执行清理。

校验脚本检查主程序、更新助手、播放器、清单和许可证，也会拒绝包含旧托管产物的目录。使用 `-SkipPublish` 或单独调用安装器脚本时，需传入干净的 Native AOT 发布目录。`native/libmpv/COPYING*` 固定使用 LF，保证跨平台校验同一字节序列。Debug 通常使用本机安装的 .NET；macOS 与 Linux 的 Release 主程序继续使用自包含 .NET。

Linux x64 的 AppImage 单独收录 Native AOT 更新助手 `usr/bin/Cafe.Launcher.Updater`；发布它需要 `clang` 和 zlib 开发包（Ubuntu 为 `zlib1g-dev`）。打包及发布 CI 冒烟测试助手的私有协议入口；tar.gz、DEB、RPM 和 Arch 包不携带该助手。DEB、RPM、Arch 自更新复用各包的 `/usr/bin/cafe-launcher` 包装器标记与安装路径，在交互终端调用 `sudo` 和相应包管理器，不依赖软件源中存在 Cafe Launcher；RPM 路径要求 Fedora 系的 DNF。传给 `/bin/sh` 的内嵌脚本必须先统一为 LF，不依赖 C# 源文件的检出行尾。

涉及播放器生命周期时，在 Windows x64 上用真实窗口复测。需要 FFmpeg 生成本地测试片，也可以用 `-VideoPath` 指定现有的 1080p30 视频。复测期间保持窗口在前台，失焦会暂停播放。

```powershell
New-Item -ItemType Directory -Force .artifacts/video-background
ffmpeg -f lavfi -i 'testsrc2=size=1920x1080:rate=30' -t 20 -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -an -n .artifacts/video-background/test-1080p30.mp4
pwsh ./scripts/Test-VideoBackgroundRetention.ps1 -ExerciseSettings -Cycles 8 -SteadySeconds 60
```

脚本通过 `VideoRetentionTest=true` 在 `.artifacts/video-retention-build` 单独构建 Debug 版本，使用隔离的测试数据目录和随包播放器。测试记录真实帧率、播放器和渲染器数量、原生分配、进程内存及 GPU 内存，逐轮检查释放、重建、设置保存和放弃。普通 Debug 与 Release 均不含复测入口。短时保留量检查不能证明长时间播放的内存有界。

要求与实验边界见[视频背景验证记录](research/video-background-prototype.md#复测要求)，当前尚未关闭的风险以[审计台账](../CODEBASE_AUDIT.md)为准。

## 依赖与 CI

NuGet 版本集中维护在 [Directory.Packages.props](../Directory.Packages.props)，工程文件不单独写 `Version`；Headless xUnit 的 `VersionOverride` 是已记录例外。公共 MSBuild 属性按归属集中：根 [Directory.Build.props](../Directory.Build.props) 统一 `IsPackable=false` 与 Release `DebugType=none`（并声明 `packages.lock.json` 只提交无 RID 形态），`tests/Directory.Build.props` 集中测试工程的 Microsoft.Testing.Platform 属性与公共测试包引用。CI 使用 `RestoreLockedMode`，升级时按顺序完成：

1. 修改中央版本，运行 `dotnet restore`，检查并提交相应 `packages.lock.json`；`NU1004` 表示锁文件未同步。
2. 同步[规范 §12 工具链表](../PROJECT_CONVENTIONS.md#12-工具链与依赖)，运行 `InstallerContractTests` 验证版本一致性。
3. 运行 `pwsh ./scripts/New-ThirdPartyNotices.ps1`，再生全部生产工程的 [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)。
4. 完成验证后检查锁文件差异。`verify.ps1` 与 `Build-Distribution.ps1` 均通过 `PackageLockSnapshot.ps1` 在 `finally` 中自动恢复 RID 段改写；直接手动执行带 `-r` 的 `dotnet restore` 仍会改写 RID 段，此时只还原确认由本次验证产生的副作用，保留真实升级和原有工作区改动。

`.NET SDK` 以 [global.json](../global.json) 为唯一来源：升级时同步各工作流的 `dotnet-version` 与 §12 表，`InstallerContractTests` 会在任一处漂移时失败。libmpv 版本以 `native/libmpv/*.json` 清单为准，§12 表同样受该契约守护。

CI 使用 `actions/cache/restore` 与 `actions/cache/save`，缓存键取中央包版本文件，保存步骤使用 `if: always()`；`actions/setup-dotnet` 的重复缓存关闭。测试与覆盖率报告保留 7 天，发布中转产物保留 1 天；实际作业、权限和触发条件以 [.github/workflows/](../.github/workflows/) 为准。

## 提交与评审

提交使用 Conventional Commits，描述和正文可以是中文：

```text
fix(settings): 修复切换语言后法律信息不显示
```

保持提交聚焦。Dependabot 合并使用 `chore(deps): ...`，便于发布说明分组。功能分支通过 PR 评审，说明实际问题、最终行为、关联 issue 与验证结果；可见 UI 变更附截图。CI 通过与评审批准是团队约定，远端分支保护以仓库设置为准。

提交问题前先搜索 [Issues](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues)，提供版本、平台和复现步骤；用户排障步骤由[反馈指南](https://docs.bluearchive.cafe/cafe-launcher/feedback)维护。

## 发布

只有明确发布时运行 `release.ps1 <semver>`。脚本要求 `CHANGELOG_RELEASE.md` 已包含目标版本的标题，核对通过后更新版本文件、提交、打标签并推送。预发布修复递增预发布号，例如 `1.1.0-beta.7` → `1.1.0-beta.8`。

脚本在改写版本文件前检查本地和远端同名标签，用一次原子推送更新分支和标签。默认遇到冲突即停止。`-Force` 允许工作区有改动和替换同名标签，远端标签必须仍指向预检时的对象，分支始终要求快进。`-DryRun` 只预览，`-SkipPush` 只在本地提交并打标签，两者均跳过远端检查。

[CHANGELOG_RELEASE.md](../CHANGELOG_RELEASE.md) 只维护本次版本。正文面向安装使用者，使用已出现在界面上的术语描述可见变化；审计、测试、CI 和架构细节放入提交或末尾唯一的 `<details>` 技术附录。保留 `> [!WARNING]`（可按需搭配 `> [!NOTE]` 或 `> [!CAUTION]`）。应用内查看器忽略原始 HTML 块，因此附录外仍须有普通说明句。

发布横幅以成品 PNG 交付，放在 `docs/assets/release-banners/<tag>.png`；历史横幅保留原名。画布为 16:9，宽 1920–2400 像素；在发布说明中引用对应标签下的原始图片地址。提交前检查文字、清晰度和裁切，并运行 `ReleaseChangelogContractTests` 与 `ReleaseBannerContractTests`。

## 文档职责

[文档导航](README.md)负责查找入口。每条规则在所属文档维护，其他文档引用该来源。

| 文档 | 维护内容 |
| --- | --- |
| [中文 README](../README.md) / [English README](../README.en.md) | 项目介绍、平台、下载与使用/开发入口 |
| [AGENTS.md](../AGENTS.md) | 代理任务路由与工作循环 |
| 本指南 | 环境、命令、验证、依赖、CI、提交与发布流程 |
| [PROJECT_CONVENTIONS.md](../PROJECT_CONVENTIONS.md) | 实现边界与编码、本地化、DI、持久化及测试规范 |
| [CONTEXT.md](../CONTEXT.md) | 领域概念和必须保持的行为契约 |
| [UBIQUITOUS_LANGUAGE.md](../UBIQUITOUS_LANGUAGE.md) | 界面术语、四语言译名和翻译规则 |
| [设计规范](design/design-system-spec.md) | 现行设计规格、实施现状及决策记录 |
| [设计资料索引](design/README.md) | 现行规范、待执行计划与归档记录的入口和状态 |
| [ADR 索引](design/adr/README.md) | 决策与替代关系；正文保留当时背景 |
| [CODEBASE_AUDIT.md](../CODEBASE_AUDIT.md) | 当前审计发现、已接受风险及其维护规则 |
| [研究记录索引](research/README.md) | 调查、选型与比对记录的主题和结论时点 |
| [隐私政策](../PRIVACY.md) | 信息处理、网络访问、本地保留和用户选择 |
| [用户协议](../TERMS.md) | 使用条件、许可与分发、账号风险、免责与责任限制 |

修改架构或开发流程时，同步权威文档与 `AGENTS.md` 的路由。相对链接须通过 `DocumentationLinkContractTests`；它不检查标题锚点，重命名标题还要检查入链。历史 ADR 与研究记录保留事实时间，路径变化时修复引用。第三方声明由脚本生成，发布说明随发布维护，审计台账随实际审计维护。

### 配套用户文档站

用户文档源码位于 [bluearchive-cafe/docs](https://github.com/bluearchive-cafe/docs)，本地配套工作区为相邻的 `cafe-docs` 仓库。用户可见行为变更时，在配套工作区可用或发布前同步该仓库的 `docs/cafe-launcher/` 与 `docs/en/cafe-launcher/`；本仓库独立迭代可先完成实现与验证，并在交付说明中记录待同步文档项。

以当前 XAML 和 ViewModel 核对入口、分组与条件显示，以设置模型核对默认值，以发布工作流核对发行包。中英文保持同一信息范围，保留对应章节锚点与旧入链；截图与当前版本不一致时明确标注。开发实现细节留在本仓库。

在文档站仓库运行：

```powershell
npm ci
npm run docs:build
```

构建后检查中英文内部链接和锚点、语言切换与相关页面。修改内容或同步工作区不等于发布；推送后才由该仓库部署工作流上线。
