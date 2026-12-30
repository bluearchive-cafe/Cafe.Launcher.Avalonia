# 开发规范

本文件规定代码修改必须遵守的工程边界与实现规则。改动前先按类型阅读相关章节，并核对受影响代码与契约测试。环境、命令与发布见[开发指南](docs/DEVELOPMENT.md)，产品行为见[领域契约](CONTEXT.md)，界面译名见[术语表](UBIQUITOUS_LANGUAGE.md)，全仓索引见[文档导航](docs/README.md)。

每条实现规则仅在本文件维护。产品行为归 [CONTEXT.md](CONTEXT.md)，视觉数值归[设计规范](docs/design/design-system-spec.md)，开发流程归[开发指南](docs/DEVELOPMENT.md)；其他文档引用本文件时使用对应章节号。

| 修改类型 | 重点章节 |
| --- | --- |
| 程序集、命名空间、DI 与生命周期 | §2、§7 |
| 命名、文件组织与注释 | §3 |
| XAML、Token、控件样式与覆盖层 | §4 |
| 日志与四语言本地化 | §5、§6 |
| 测试、持久化、网络与异步 | §8–§10 |
| 文件编码、文档、工具链与覆盖率 | §11、§12 |

## 1. 基本原则

1. **行为受测试保护**：新功能与行为变更须附聚焦回归测试；修缺陷时先以测试固定边界，再改实现。
2. **分级验证**：开发期先跑受影响的聚焦检查，提交评审前运行 `pwsh ./verify.ps1` 并如实汇报通过项与未验证项。
3. **持久化向后兼容**：`settings.json` 必须兼容旧格式；修改公共 API 时同步全部调用点。
4. **零警告编译**：仓库启用 `TreatWarningsAsErrors`、`EnforceCodeStyleInBuild` 与 `MSBuildWarningsAsErrors`（含 `AVLN3001`），警告即失败。
5. **零远程遥测**：诊断日志仅留本地，绝不向任何远端发送日志或遥测。
6. **ADR 准入克制**：ADR 仅记录不可逆的顶层架构决策（框架、持久化格式、分发/安全模型等），不为常规功能或局部重构新增微型 ADR（见 [ADR 索引](docs/design/adr/README.md)）。
7. **默认具体类与克制拆层**：新服务默认直接写具体类，仅在存在 ≥2 个生产实现，或跨越 OS / 网络 / 进程边界需要测试替身时抽取接口。避免机械套用 `ViewModel → Journey → Executor → 多个 Formatter` 多层模板；改到旧模块时可顺手合并 ≤30 行的碎文件，但不为瘦身发起全仓重写。
8. **边缘特性稳定冻结**：`libmpv` 视频背景、自研 Material 3 动态取色与独立 Fluent 崩溃窗口处于稳定冻结态，非真实缺陷修复不再追加抽象、脚手架或复杂视觉测试。

## 2. 程序集与命名边界

`Cafe.Launcher.Core` 为纯后端程序集：严禁引用 Avalonia、MarkView、Material Icons 或 UI 资源；面向用户的错误与状态以稳定 code 或领域结果传给 UI 本地化。Core 不解析进程数据根，也不反射入口程序集获取版本——数据根由组合根解析一次后经 `AddLauncherCore` 必填参数注入（[ADR-025](docs/design/adr/ADR-025-数据根由组合根解析并注入.md)），版本来自注入的 `LauncherBuildIdentity`。

`Cafe.Launcher.UI` 承载全部 Avalonia 视图、ViewModel、主题、本地化资源与资产；宿主工程仅保留进程入口、组合根与生命周期桥接。分层与命名依据见 [ADR-042](docs/design/adr/ADR-042-Avalonia启动器按Core与UI程序集分层.md) 与 [ADR-043](docs/design/adr/ADR-043-程序集与命名空间同名.md)。

### 2.1 工程职责

| 工程 | 职责 |
| --- | --- |
| `src/Cafe.Launcher` | 桌面宿主：入口、进程生命周期、组合根、单实例转发、关闭收尾、隔离崩溃报告进程、图标源 |
| `src/Cafe.Launcher.UI` | Avalonia 表现层（`Views/`、`ViewModels/`、`Features/`、`Controls/`、`Converters/`、`Models/`、`Helpers/`、`Services/`、`Resources/`、`Assets/`） |
| `src/Cafe.Launcher.Core` | 无表现依赖后端：协议、HTTP 传输、安装状态、游戏启动与校验、下载/修复、卸载、运行时、设置、活动记录、日志导出与自更新选择 |
| `src/Cafe.Launcher.Updater` | 独立启动器自更新助手宿主 |
| `src/Cafe.Launcher.Updater.Core` | 更新参数、路径契约、SHA-256 校验与文件替换核心 |

### 2.2 依赖方向、命名与公开面

- **单向依赖图**：`Cafe.Launcher` → `Cafe.Launcher.UI` → `Cafe.Launcher.Core` → `Cafe.Launcher.Updater.Core`；宿主同时直接引用 `Core` 与 `Updater.Core`（由 `AssemblySplitContractTests` 守护）。
- **同名契约**：工程目录、`.csproj`、`AssemblyName`、`RootNamespace`、根命名空间与发行资产前缀使用同一标识；测试工程以 `Tests` 结尾。GitHub 仓库名 `Cafe.Launcher.Avalonia` 作为历史标识保留。
- **命名空间唯一归属**：同一命名空间不得跨程序集分散；`InternalsVisibleTo` 仅开放给以 `Tests` 结尾的测试程序集。
- **显式 using**：各源文件显式声明 Core 命名空间，不启用项目级 `<Using>`；Core 源码只使用 `Cafe.Launcher.Core.*`。
- **公开面受控**：`AssemblySplitContractTests` 守护 Core 与 UI 的顶层 `public` 类型声明集；新增实现默认 `internal`，确需公开时在声明集登记。
- **Core 后端归属**：Cookie 库读取、公告已读状态、本地活动记录（`IActivityStore`，`activity.json`）、便携偏好校验（`PortablePreferences`）、系统动效偏好、图形探测、Proton 发现（`IProtonBuildDiscovery`）、诊断日志导出（`LogExportService`，崩溃报告位置策略通过 `ICrashReportLocator` 注入）、游戏启动（`IGameLaunchService`）、卸载（`IGameUninstallService`）、下载/修复（`IGameDownloadService`）、桌面快捷方式（`IGameShortcutService`）、文件下载传输与进程跟踪（`IGameProcessTracker`）均由 Core 实现并注册，UI 仅消费而不自行构造。表现层通过可选的 `GameShortcutDisplayNames` 委托向 Core 提供本地化快捷方式名称，Core 不访问本地化资源。

### 2.3 功能垂直划分

- `src/Cafe.Launcher.UI/Features/` 划分为 6 个垂直模块：`Shell`、`GameOperations`、`Settings`、`SetupWizard`、`Diagnostics`、`ResourcePanel`。功能 ViewModel 就近放置；根 `ViewModels/` 仅放窗口级、跨功能及模态契约。
- 平级功能不直接引用彼此的具体类型，协作通过共享 `Services/` 窄接口完成；`Shell` 作为聚合者除外。根 `ViewModels/` 中的窗口级共享契约（如忙碌态、磁盘空间门禁、确认对话框）允许各功能直接消费，但不得把某功能的私有具体类型升格为共享依赖。
- 主窗口状态统一来自启动器快照；安装空间摘要与阻止原因共享 `InstallationDiskSpace` 单次查询。`SettingsOptionsViewModel` 仅维护选项集合及其本地化标签；外观预览由设置页将字段变更映射为 `AppearancePreview` 交由 Shell 应用，`SettingsAppearanceViewModel` 负责色板预览与提交。

## 3. 代码风格

### 3.1 命名约定

| 实体 | 风格 | 示例 |
| --- | --- | --- |
| 类 / 结构体 / 枚举 | PascalCase | `LauncherApiClient` |
| 异步方法 | PascalCase + `Async` | `LoadAsync()` |
| 私有字段 | camelCase | `private readonly LocalDiagnostics diagnostics;` |
| 公共属性 / 枚举值 | PascalCase | `IsVisible`, `Verbose` |
| 局部常量 | PascalCase | `MaxRetry` |
| 行为测试方法 | `Method_State_ExpectedResult` | `SeverityFilter_WhenNoMatch_ReturnsEmpty` |

契约与守卫测试可使用两段式 `Subject_Expectation`。

### 3.2 文件组织

- 默认一文件一主类型，强耦合辅助类型可同文件；改到旧模块时顺手合并 ≤30 行的碎片文件。
- `Services/` 一服务一文件，文件名与类名一致；`Models/` 按领域分组；`Constants/` 按类别分文件；单元测试命名为 `{TargetClassName}Tests.cs`。

### 3.3 注释

公共类型与跨边界成员应附 `/// <summary>` 说明契约；线程安全、释放顺序与时序不变量必须显式注明。注释解释 **why** 而非复述 **what**；分析器抑制项须附单行理由。

## 4. XAML 与视觉规范

Token 数值、组件尺寸与无障碍阈值归[设计规范](docs/design/design-system-spec.md)，交互与模态语义归[领域契约「设计系统」](CONTEXT.md#设计系统)。本节只规范 XAML 与样式写法。

### 4.1 Token 与视觉值

- 所有视觉值必须使用 `App.axaml` 定义的 `Launcher.*` 设计 Token（`StaticResource` / `DynamicResource`）。严禁裸色号、`Transparent`、裸图标尺寸、裸圆角（`4`/`6`/`8`）；`Spacing` / `ColumnSpacing` / `RowSpacing` 须引用 `Launcher.Spacing.*`（含 `Spacing.None`）。描边与分隔线像素口径见[设计规范 §2.6](docs/design/design-system-spec.md#描边分隔线与像素对齐)。
- 透明度仅允许结构性 `0`/`1`（可见性、关键帧）或 `Launcher.StateLayer.*` 五档。
- 主题无关渐变与阴影仅允许定义在 `App.axaml` 或 `MainWindow.Styles.axaml`。

### 4.2 控件、样式与无障碍

- 每个交互控件必须绑定本地化 `AutomationProperties.Name`（由 `UiAccessibilityContractTests` 全量扫描 `Views/` 与 `Controls/` 守护）。
- 控件通过语义 `Classes` 挂接样式，不写内联 `Style`。样式组织如下：
  - 总入口 `Views/MainWindow.Styles.axaml` 在 `<Styles.Resources>` 通过 `ResourceInclude` 合并 `Views/Styles/ControlThemes.axaml`（其内部汇总 `ControlThemes/{ButtonThemes,ToggleThemes,RangeThemes,SelectionThemes}.axaml`）。
  - 按固定层叠顺序先包含 6 个共享基础层：`TypographyChrome` → `ChoicesAndMenus` → `Buttons` → `ShellSurfaces` → `Motion` → `SharedComponents`。
  - 再包含 12 个组件限定的功能样式层：`Diagnostics` → `RemoteContent` → `SetupWizard` → `Toast` → `DialogSurface` → `Segmented` → `ResourcePanel` → `GameTask` → `PlayTimeReport` → `Settings` → `Markdown` → `Uninstall`，末尾保留全局 `Control` 的 `FocusAdorner` 清空规则。
  - 同优先级按包含顺序后者胜出，新功能样式追加在功能层末尾；`MainWindow.axaml` 只保留外壳与内容网格。
  - 2–3 项互斥短选项统一复用 `Controls/SegmentedGroup`（自带 `segmented` 胶囊样式与自动分隔线），调用处声明 `GroupName`、双值绑定与无障碍名称。
- 全仓启用编译绑定与显式绑定，不使用反射式 ViewLocator。
- 隔离崩溃窗口独立使用自身资源中的 `Crash.*` 令牌（无 `App.axaml`，见 [ADR-062](docs/design/adr/ADR-062-启动器仅保留隔离崩溃报告.md#窗口资源)）。

### 4.3 覆盖层与模态实现

- 叠层 Z 序：内容 → 设置（`100`）→ 对话框（`200`）→ 向导（`500`）→ 向导退出确认（`501`）→ Toast（`1000`），常量取自 `LauncherConstants`（`ZIndex*`）。
- `ZIndex` 仅排序兄弟节点，必须写在覆盖层的**使用点**（`MainWindow` / `MainWindowDialogsOverlay` 的直接子项），写在样式内部根 Grid 无效。
- ESC 处理链路为 `MainWindow.OnKeyDown` → `MainWindowViewModel.TryHandleEscape` → 模态注册表。
- `BackgroundViewModel` 构造期同步解码内置壁纸以保证首帧无白屏；改为异步前须明确首帧来源。

## 5. 日志

### 5.1 级别口径

| 场景 | 级别 |
| --- | --- |
| 启动/退出/会话边界、关键流程成功 | `Info` |
| 关键流程失败（需关注）、未处理异常 | `Error` |
| 可恢复非严重异常 | `Warn` |
| 中间状态、耗时、清单差异 | `Debug` |
| 极细粒度诊断（默认关闭） | `Verbose` |
| 致命错误（进程即将退出） | `Fatal` |

### 5.2 记录规范

- `LocalDiagnostics` 为唯一日志入口；仅 `Program.cs` 与 `UnifiedLogger` 本身可直接调用 `UnifiedLogger.LogAsync`。通过构造函数注入并保存为 `private readonly`。
- `title` 使用简短 PascalCase 模块标签（对应 `[LogTitle]`，不在 `message` 重复拼接）；`message` 承载路径、耗时、计数与状态码。严禁记录密钥、盐、Authorization 头、Cookie 或 URL 查询串/fragment（外链仅记 scheme 与 authority）。
- 非热路径可用 `LocalDiagnostics.LogSync`；UI 点击热路径禁止 sync-over-async 阻塞 UI 线程，改用显式弃等的 `_ = diagnostics.DebugAsync(...)` 并注明意图。
- 异步记录固定传 `CancellationToken.None`，不传播调用方取消令牌；按事件记录，避免逐块进度刷屏或重复日志。

## 6. 本地化

1. 在 4 份资源文件（`src/Cafe.Launcher.UI/Resources/LauncherStrings{,.zh-Hans,.zh-Hant,.ja}.resx`）按字母序同步增删 key；四种语言均不得留空（专有名词可保留英文），译名以[术语表](UBIQUITOUS_LANGUAGE.md)为准。
2. XAML 绑定 `{Binding Shell.I18n[newKey]}`；C# 通过生成的 `Constants/LocalizationKeys` 枚举调用 `LocalizationService.T()` / `F()`（枚举值不用于持久化）。
3. 改动 key 后运行 `pwsh ./dev.ps1 i18n`（或本地构建加 `-p:UpdateLocalizationCatalog=true`）刷新生成文件并校验四语键集、空值、重复键、占位符与全部 `.axaml` 引用。普通构建与 CI 默认 `-Check` 只读拦截；启动时校验全部内嵌资源集，防止卫星程序集损坏被静默回退（[ADR-042](docs/design/adr/ADR-042-Avalonia启动器按Core与UI程序集分层.md#本地化资源)）。
4. 测试直接用 `new LocalizationService()` 或 `new LocalizationTestSource(...)`，避免写死中文文本断言。

## 7. DI 与生命周期

### 7.1 注册与释放顺序

- DI 管理的 Service 与 ViewModel 统一 `AddSingleton`，无 scoped 生命周期；一律构造函数注入（测试用构造函数标 `internal`），禁用属性注入与 Service Locator。
- `UnifiedLogger` 在 `Program.cs` 预创建并经 `existingLogger:` 注入容器复用；`Program.RunSession` 在会话结束日志后显式释放该共享日志器。
- Microsoft DI 按**解析逆序**而非注册逆序释放 `IDisposable`；新增可释放服务须核对解析顺序。

### 7.2 组合根与停机收尾

- 组合根解析 `LauncherDataRoot` 与 `BuildInfo.Identity` 一次，依次调用 `AddLauncherCore` 与 `AddLauncherPresentationServices`（含生命周期门面 `LauncherPresentationSession`）。构建容器后必须最先解析 `LauncherPresentationSession`（由 `ServiceConfigurationTests.HostCompositionRoot_ResolvesPresentationSessionFirst` 守护），保证逆序释放时先析构 UI 再析构 Core。
- 组合完成后宿主仅经 `LauncherPresentationSession` 驱动 UI 生命周期；仅 pre-DI 崩溃报告路径可直接构造崩溃组件以应对容器初始化失败。
- 正常退出在释放窗口、容器与日志器前，必须异步等待 `LauncherPresentationSession.PrepareForShutdownAsync` 完成所有在途下载、修复、续传、Toast 重试与窗口看护收尾，不得以状态位代替终结屏障或同步阻塞 UI 线程。

### 7.3 单实例

- Windows 使用命名互斥体，Unix 使用数据根内锁套接字（原因与权衡见 [ADR-034](docs/design/adr/ADR-034-Unix单实例所有权用数据根内锁套接字判定.md) 与[审计台账](CODEBASE_AUDIT.md)）。
- Unix 套接字路径不可用（含 UTF-8 长度超过 `AF_UNIX` 上限）时记警告并放行启动，不因此崩溃。
- Debug 构建由 `Program.GetSingleInstanceSuffix` 统一追加 `_Dev`（可选 `CAFE_LAUNCHER_DEV_INSTANCE` 细分）；Release 后缀为空，保持与生产安装器 `AppMutex` 一致。

## 8. 测试

### 8.1 套件划分

- **单元测试**：`tests/Cafe.Launcher.Tests/`（xUnit v3 + Microsoft.Testing.Platform 2 + Microsoft Code Coverage）。
- **Headless UI 测试**：`tests/Cafe.Launcher.HeadlessTests/`（xUnit v3 + Avalonia.Headless.XUnit，聚焦窗口生命周期、交互流、焦点、托盘、崩溃窗与 UI 线程契约）。

### 8.2 编写规则

- 一被测类一测试类（`{Target}Tests.cs`），使用 `Fact` / `Theory`，覆盖成功路径、典型失败路径与边界输入。
- 不引入第三方 Mocking 框架；手写 stub / fake / `HttpMessageHandler` 子类，跨测试共享的替身置于 `tests/TestDoubles/` 并按需 Compile-Link。
- 平台受限用例用 `Assert.SkipUnless` / `Assert.SkipWhen` 显式跳过，禁止早期 `return`。模拟异平台时断言目标平台格式而非宿主路径原文。
- 异步等待统一使用 `TestWait.UntilAsync`（Headless 用 `HeadlessTestHost.WaitUntilAsync`）；可直 `await` 的直接 `await`，ViewModel `Pending*` 任务配合 `WaitAsync` 限时；外观预览测试先等待 `SettingsViewModel.PendingAppearancePreview`。负向断言确需延时时从生产 `internal` 常量推导。

### 8.3 共享测试设施

- 临时目录统一用 `TestDirectory`（先释放容器与服务，后清理目录）；仓库资源定位用 `TestRepository`。
- 主窗口测试通过 `MainWindowTestContext` 与 `LauncherTestGraph` 走真实 `AddLauncherServices` 装配，仅替换不确定接缝（网络、设置、进程、外部打开、UI 调度等），时间/调度/外链经 `PresentationEnvironment` 注入，禁止在测试图内重写生产 ViewModel 构造。
- Headless 每个用例必须使用独立数据根（`HeadlessTestHost.CreateServiceProvider(dataRoot:)`），防止串味。
- 放入 `tests/Support/` 的辅助代码须满足「两套件共用且无单工程耦合」。

## 9. Settings 与持久化兼容性

### 9.1 数据根与路径常量

- 持久化路径一律派生自注入的 `LauncherDataRoot`；进程级数据根解析仅限组合根与声明的 pre-DI 崩溃点（由 `TestUserDataIsolationTests.ProcessRootResolution_IsConfinedToDeclaredPreDiSites` 守护）。
- 新增知名文件名声明于 `Constants/LauncherPaths.cs`；随游戏或产品变化的配置集中于 `Models/YostarGameProfile`、`Models/LauncherProductProfile` 与 `Constants/LauncherProfiles.cs`（[ADR-025](docs/design/adr/ADR-025-数据根由组合根解析并注入.md)、[ADR-049](docs/design/adr/ADR-049-Linux保留单一数据根并统一小写目录名.md)）。

### 9.2 JSON 源生成与 settings.json 兼容

- 全仓 JSON 序列化采用各程序集自有源生成上下文，调用方显式传递 `JsonTypeInfo<T>` 以兼容 Native AOT。
- `settings.json` 新增字段必须在 `LauncherSettings` 提供默认值，`LauncherSettingsService.NormalizeSettings()` 对未知或越界值兜底；同步更新 `DeepClone()` 与 `ComparedProperties`（由 `LauncherSettingsTests` 反射守护）。

### 9.3 写入所有权

- 已保存设置读取走 `ILauncherSettingsService`，所有生产写入经 Core 登记的唯一写入方 `ISavedSettingsWriter`（`UpdateAsync` / `ReplaceAsync`），由 `SettingsWriteOwnershipTests` 守护写入点唯一性（[ADR-063](docs/design/adr/ADR-063-Core持有已保存设置快照与可选观察者.md)）。
- `SettingsEditor` 切换、放弃草稿或替换 `GameRuntime` 时必须先解绑旧实例事件再监听新实例。

## 10. 网络与异步

- 出站 HTTP 统一由 `HttpClientFactory` 提供代理感知租约：JSON 与远程流走 `RemoteHttpTransport`，游戏大文件走批次级 `IDownloadTransport`（[ADR-054](docs/design/adr/ADR-054-操作尝试统一准入与类型化呈现.md#下载会话与传输)）。两条通道共用 `RemoteHttpRequestService`（逐跳地址校验与重定向）和 `ResponseBodyReader`（逐次无字节读取超时与取消），禁止私建 `HttpClient` 或长寿命 handler。
- `RemoteHttpTransport` 将响应与租约一并移交；JSON 在重试内完成解析，流式仅重试至收到成功响应头并由调用方释放流；JSON/图片/文本通过 `RemoteBodyReader` 双重校验声明长度与实际字节数。
- 本地 DNS 预校验抛出的 `SocketException` 在地址校验边界转换为 `HttpRequestException`（`NameResolutionError`）以复用重试与提示路径，取消异常原样传播。
- 客户端网络偏好在租约获取时从已保存设置拉取（[ADR-063](docs/design/adr/ADR-063-Core持有已保存设置快照与可选观察者.md#偏好读取)）；直连容忍 Clash/mihomo Fake-IP 网段并在失败时附诊断指引，代理出口不容忍。
- 异步链路全程 `await`，禁用 `.Result` / `.Wait()` / `Thread.Sleep`；显式传递 `CancellationToken`（不传播时显式写 `CancellationToken.None`）。

## 11. 文件与文档

- 全仓文本文件（C#、XAML、工程文件、YAML、JSON、Markdown、PowerShell 及 `native/libmpv/COPYING*`）统一 **UTF-8（无 BOM）+ LF**，与 `.editorconfig`、`.gitattributes` 保持一致。
- 文档维护遵循[开发指南「文档职责」](docs/DEVELOPMENT.md#文档职责)与[配套用户文档站](docs/DEVELOPMENT.md#配套用户文档站)；历史 ADR 与研究记录保留日期，审计发现只维护于 [CODEBASE_AUDIT.md](CODEBASE_AUDIT.md)。

## 12. 工具链与依赖

### 12.1 版本表

| 工具/库 | 版本 | 用途 |
| --- | --- | --- |
| .NET SDK | 10.0.404 | Runtime / SDK（`global.json` 固定，`latestFeature` 滚动） |
| Avalonia / Avalonia.Desktop | 12.2.2 | UI 框架 |
| Avalonia.Controls.ColorPicker | 12.2.2 | 自定义主题色取色器 |
| MarkView.Avalonia | 12.5.1 | 基于 Markdig 的更新说明 Markdown 渲染 |
| Avalonia.Themes.Fluent | 12.2.2 | Fluent 主题基础 |
| Avalonia.Headless.XUnit | 12.2.2 | Headless UI 测试集成 |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | Debug 期 UI 诊断工具（Release 不分发） |
| CommunityToolkit.Mvvm | 8.4.2 | MVVM 源生成器 |
| Material.Icons.Avalonia | 3.0.2 | Material 图标库 |
| libmpv（Windows x64 LGPL 构建） | 2026-12-08-afd386480c | 视频背景 Render API（清单与双重 SHA-256 见 `native/libmpv/manifest.json`） |
| libmpv（Linux x64 便携版 LGPL 构建） | mpv 0.41.0，ic-plugin-videocodecs v0.1.1 | 视频背景 Render API（清单与 SHA-256 见 `native/libmpv/unix-manifest.json`；系统包使用发行版库） |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | DI 容器 |
| Shirasagi0012.MaterialColorUtilities | 0.2.0 | Material 3 HCT 色彩工具 |
| Serilog | 4.4.2 | 结构化日志核心 |
| Serilog.Sinks.Async | 2.2.0 | 异步日志 Sink |
| Serilog.Sinks.File | 8.0.0 | 本地滚动文件 Sink |
| xunit.v3.mtp-v2 | 4.0.4 | 单元测试框架 / MTP 2 运行器（Headless 以 `VersionOverride` 固定 3.2.2） |
| Microsoft.Testing.Extensions.TrxReport | 2.5.3 | TRX 测试报告 |
| Microsoft.Testing.Extensions.HangDump | 2.5.3 | 五分钟无活动挂起保护（不生成 dump） |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | 两套测试的统一 MTP MSBuild 集成 |
| Microsoft.Testing.Extensions.CodeCoverage | 18.12.0 | Cobertura 运行时覆盖率 |
| Inno Setup | 7.0+ | Windows 安装器（脚本最低要求 7.0，CI 固定 7.1.1） |

上表由 `InstallerContractTests` 与 `Directory.Packages.props`、`global.json`、`native/libmpv/*.json` 强绑定；升级流程见[开发指南「依赖与 CI」](docs/DEVELOPMENT.md#依赖与-ci)。

### 12.2 测试运行时

两套测试工程均基于 `global.json` 启用的原生 Microsoft.Testing.Platform 2（`OutputType=Exe` + `UseMicrosoftTestingPlatformRunner=true`），不依赖 VSTest 适配器。Unit 使用中央 `xunit.v3.mtp-v2` 版本；Headless 因 `Avalonia.Headless.XUnit` 扩展兼容需求通过 `VersionOverride` 固定 `3.2.2`，并显式引用中央版 `Microsoft.Testing.Platform.MSBuild` 避免回落旧版集成包。并行配置分别为 `[assembly: Parallelization(Mode = ParallelMode.Collections)]`（Unit，改全局静态态的测试入非并行集合）与 `[assembly: CollectionBehavior(DisableTestParallelization = true)]`（Headless）。

### 12.3 覆盖率

覆盖率通过 Microsoft Code Coverage 运行时采集并输出 Cobertura（仅运行 `Cafe.Launcher.Tests`，不对串行 `HeadlessTests` 插桩，详见[审计台账](CODEBASE_AUDIT.md)）。

- 棘轮门禁仅守护核心业务程序集（`Cafe.Launcher.Core` + `Cafe.Launcher.Updater.Core`）；全单元套件手写 C# 覆盖率同步输出供参考。
- 行覆盖率按文件与行统计，分支覆盖率基于类级源码行的 `condition-coverage` 计算下限。Core 行与分支覆盖率均须 ≥ 50% 底线；棘轮基线仅在 Windows 强制执行（非 Windows 宿主因平台专属分支不可达，只校验 50% 底线并输出跳过说明）。
