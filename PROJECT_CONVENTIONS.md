# 开发规范

本文件定义代码修改必须遵循的实现规则。先按改动类型阅读相关章节，再核对受影响代码与契约测试。环境、命令与交付流程见[开发指南](docs/DEVELOPMENT.md)，产品行为见[领域契约](CONTEXT.md)，界面译名见[术语表](UBIQUITOUS_LANGUAGE.md)，文档入口见[文档导航](docs/README.md)。

每条规则只在本文件维护。行为契约归 [CONTEXT.md](CONTEXT.md)，视觉规格归[设计规范](docs/design/design-system-spec.md)，命令流程归[开发指南](docs/DEVELOPMENT.md)；其他文档引用本文件时使用下方章节号。

| 修改内容 | 重点章节 |
| --- | --- |
| 工程、命名空间、依赖与服务释放 | §2、§7 |
| 代码风格、注释与文件组织 | §3 |
| XAML、控件、主题与输入行为 | §4 |
| 日志、用户文案与翻译 | §5、§6 |
| 测试、设置、路径、网络与异步 | §8–§10 |
| 文件格式、文档、SDK 与依赖版本 | §11、§12 |

## 1. 基本原则

1. **行为有测试保护** — 新功能和行为变更附聚焦测试；先固定缺陷或风险边界，再改实现。
2. **分级验证** — 日常迭代先跑受影响的聚焦检查，交付或请求评审前运行 `pwsh ./verify.ps1` 并报告通过项与未验证项；完整流程见开发指南。
3. **向后兼容** — `settings.json` 的新旧格式都要能读；公共 API 签名变更同步调用点。
4. **零警告** — `TreatWarningsAsErrors`、`EnforceCodeStyleInBuild` 与 `MSBuildWarningsAsErrors`（含 `AVLN3001`）已启用，warning 即 error。
5. **无远程遥测** — 诊断日志只留本地，不向第三方发送日志或遥测。
6. **ADR 新增准入** — ADR 仅用于不可逆的顶层架构决策（如换框架、改持久化格式、改分发模型），不再为常规功能或小型重构新增微型 ADR（见 [ADR 索引](docs/design/adr/README.md)）。
7. **默认具体类与克制拆层** — 新增服务默认直接写具体类，仅在存在 ≥2 个生产实现，或跨 OS / 网络 / 进程边界需要隔离测试时才抽取接口。新功能不再强制套用 `ViewModel → Journey → Executor → 多个 Formatter` 多层模板；改到旧模块时可顺手合并 ≤30 行的碎文件，但不为了瘦身发起全仓大重构。
8. **边缘特性稳定冻结** — `libmpv` 视频背景、自研 Material 3 动态取色与独立 Fluent 崩溃窗口处于稳定冻结态；非真实缺陷修复不再追加新抽象、脚手架或复杂视觉测试。

## 2. 程序集与命名边界

`Cafe.Launcher.Core` 是无表现依赖的后端边界：不得引用 Avalonia、MarkView、Material Icons 或 UI 资源；用户可见文案以稳定 code 或领域结果传给 UI，由 UI 本地化。Core 不解析进程数据根，也不反射入口程序集取版本。数据根由组合根解析一次后经 `AddLauncherCore` 的必填参数注入（[ADR-025](docs/design/adr/ADR-025-数据根由组合根解析并注入.md)）；版本来自注入的 `LauncherBuildIdentity`。

`Cafe.Launcher.UI` 承载全部 Avalonia 控件、ViewModel、主题、资源与运行时资产（`Views/`、`ViewModels/`、`Features/`、`Controls/`、`Converters/`、`Models/`、`Helpers/`、表现层 `Services/`、`Resources/`、`Assets/`）。宿主只保留进程生命周期与入口文件。分层见 [ADR-042](docs/design/adr/ADR-042-Avalonia启动器按Core与UI程序集分层.md)，命名见 [ADR-043](docs/design/adr/ADR-043-程序集与命名空间同名.md)。

### 2.1 工程职责

| 工程 | 职责 |
| --- | --- |
| `src/Cafe.Launcher` | WinExe 宿主：入口、进程生命周期、组合根、单实例转发、关闭延迟、崩溃报告进程、图标流水线输入 |
| `src/Cafe.Launcher.UI` | Avalonia 表现层 |
| `src/Cafe.Launcher.Core` | 无表现依赖的后端：协议、HTTP、游戏启动与校验、卸载、下载检查点、游戏运行时、安装状态、设置、诊断、更新选择 |
| `src/Cafe.Launcher.Updater` | 独立启动器自更新 helper 宿主 |
| `src/Cafe.Launcher.Updater.Core` | 更新参数与路径契约、校验和应用实现 |

### 2.2 依赖、命名与公开面

- **依赖单向**：host → UI → Core → Updater.Core；host 也直接引用 Core 与 Updater.Core。
- **同名契约**：工程目录、`.csproj`、`AssemblyName`、`RootNamespace`、源码命名空间与发行资产前缀使用同一 token（宿主 `Cafe.Launcher`、表现层 `Cafe.Launcher.UI` 等）；测试程序集名以 `Tests` 结尾。GitHub 仓库名 `Cafe.Launcher.Avalonia` 是历史标识，明确保留。
- **命名空间指明属主**：同一命名空间不得出现在两个程序集；`InternalsVisibleTo` 仅向以 `Tests` 结尾的测试程序集开放。
- **显式 using**：每个工程在源文件中显式列出 Core 命名空间，不使用项目级 `<Using>`；Core 源码只使用 `Cafe.Launcher.Core.*`。
- **公开面受控**：Core 与 UI 的顶层 public 类型都有显式声明集测试；新增实现优先收回 `internal`，确实需要公开时在声明表中登记理由。
- **Core 后端登记**：Cookie 库读取、公告已读存储、本地活动记录（`IActivityStore`，`activity.json` 持久化）、便携偏好校验（`PortablePreferences`）、系统动效偏好、图形探测、Proton 发现、诊断日志导出（`ILogExportService`；崩溃报告位置策略通过 `ICrashReportLocator` 注入）、游戏启动、卸载、下载/修复引擎（`IGameDownloadService`）、桌面快捷方式（`IGameShortcutService`）、文件下载、下载连接来源和进程跟踪由 Core 通过接口登记或提供；UI 消费接口，不构造或登记这些实现（ADR-064）。启动与快捷方式共用 Core 的目标解析，启动和文件维护共用 Core 的操作尝试准入，卸载和下载共用 Core 内部的检查点存储与限时进程检查。表现层仅通过可选的 `GameShortcutDisplayNames` 委托向 Core 提供本地化显示名与旧版多语言快捷方式名，Core 不读取本地化资源。

### 2.3 功能组织

- **功能垂直组织**：`Features/` 分为 Shell、GameOperations、Settings、SetupWizard、Diagnostics、ResourcePanel；功能 ViewModel 就近放置，根 `ViewModels/` 只放窗口级、跨功能及模态契约。非 Shell 功能通过共享 `Services/` 的窄接口协作，不引用彼此的具体类型；Shell 作为聚合者是既定例外。
- **窗口级契约例外**（2026-11-11 裁决，原 AUD-ARCH-018）：上一条禁令只约束 `Features/` 之间的平级具体类型。根 `ViewModels/` 的窗口级契约（Shell 的忙碌状态、磁盘空间门禁等，Dialogs 的确认对话框等）本就是跨功能共享表面，功能可以直接消费——GameOperations、Settings、Diagnostics 均如此接线。新增窗口级契约必须放入根 `ViewModels/`，不得把某功能的私有具体类型升格为共享依赖；功能之间的协作仍走 `Services/` 窄接口。
- 主窗口从启动器快照读取游戏状态，安装空间摘要和阻止原因共用 `InstallationDiskSpace` 的一次查询结果。`SettingsOptionsViewModel` 只维护设置选项及其本地化显示名。
- 外观预览由设置页将字段变化映射为 `AppearancePreview`，Shell 执行主题应用、背景显示更新和壁纸重载。`SettingsAppearanceViewModel` 负责色板预览、等待取色和提交色板与选中索引。

## 3. 代码风格

### 3.1 命名

| 实体 | 规范 | 示例 |
|---|---|---|
| 类 / 结构体 / 枚举 | PascalCase | `LauncherApiClient` |
| 异步方法 | PascalCase + `Async` | `LoadAsync()` |
| 私有字段 | camelCase | `private readonly LocalDiagnostics diagnostics;` |
| 公共属性 / 枚举值 | PascalCase | `IsVisible`, `Verbose` |
| 本地常量 | PascalCase | `MaxRetry` |
| 测试方法 | `Method_State_ExpectedResult` | `SeverityFilter_WhenNoMatch_ReturnsEmpty` |

源码/契约类守卫测试可用两段式 `Subject_Expectation`。

### 3.2 文件组织

- 默认一个文件一个主要类型；紧密协作的支持类型可同文件，但保持同一职责。改到旧模块时可顺手合并 ≤30 行的碎文件，避免机械拆碎，也不为了瘦身发起全仓大重构。
- 新增服务默认直接写具体类，仅在存在 ≥2 个生产实现或跨 OS / 网络 / 进程边界需要隔离测试时抽接口；新功能避免无必要的 `ViewModel → Journey → Executor → 多个 Formatter` 多层样板。
- `Services/` 下每个 Service 一个文件，文件名与类名一致。
- `Models/` 按领域分组，每个文件一个 DTO 或一组强相关 DTO。
- `Constants/` 每个文件一个常量类别；测试文件名为 `{TargetClassName}Tests.cs`。

### 3.3 注释

公共类型和跨功能边界的 public/internal 成员应有 `/// <summary>`，说明稳定合约。线程安全、disposal order、线序等不变量必须写明。注释面向下一个维护者，解释 **why**，不只解释 **what**；分析器抑制项用单行注释说明原因。

## 4. XAML 与视觉规范

视觉规格（token 数值、组件规范、表面解剖、无障碍阈值）归[设计规范](docs/design/design-system-spec.md)；行为语义（模态交互权、ESC、动效模式）归 [CONTEXT.md「设计系统」](CONTEXT.md#设计系统)。本节只规定 XAML 与样式必须怎么写。

### 4.1 Token 与视觉值

描边与分隔线的厚度及验收口径见[设计规范 §2.6](docs/design/design-system-spec.md#描边分隔线与像素对齐)。

- 所有可视值使用 `StaticResource`/`DynamicResource` 设计 token（`App.axaml` 的 `Launcher.*` 家族）。禁止裸色号、`Transparent`、裸图标尺寸、裸 `4`/`6`/`8` 圆角半径；`Spacing`/`ColumnSpacing`/`RowSpacing` 也引用 `Launcher.Spacing.*`（含 `Spacing.None`）。
- 透明度只允许结构性 `0`/`1`（可见性、动画关键帧）或 `Launcher.StateLayer.*`；分数透明度以 `Launcher.StateLayer.*` 五档为唯一来源。
- 主题无关的渐变和阴影只允许定义在 `App.axaml` 或 `MainWindow.Styles.axaml`。

### 4.2 控件、样式与无障碍

- 每个交互控件都必须有绑定到本地化字符串的 `AutomationProperties.Name`；契约测试全量扫描 `Views/` 与 `Controls/` 下的 XAML。
- 控件使用语义化 `Classes`，不写内联 Style。样式归档：`Views/MainWindow.Styles.axaml` 作为总入口，在 `<Styles.Resources>` 中经 `ResourceInclude` 合并共享控件模板与主题 `Views/Styles/ControlThemes.axaml`（该入口再按控件族合并 `Views/Styles/ControlThemes/{ButtonThemes,ToggleThemes,RangeThemes,SelectionThemes}.axaml`），按固定层叠顺序先 `StyleInclude` 六个共享基础样式层（`TypographyChrome` → `ChoicesAndMenus` → `Buttons` → `ShellSurfaces` → `Motion` → `SharedComponents`），再 `StyleInclude` 十二个只服务单一覆盖层或功能、且类名已带组件限定的样式文件（`Diagnostics` → `RemoteContent` → `SetupWizard` → `Toast` → `DialogSurface` → `Segmented` → `ResourcePanel` → `GameTask` → `PlayTimeReport` → `Settings` → `Markdown` → `Uninstall`），末尾保留全局 `Control` 的 `FocusAdorner` 清空规则。同优先级选择器按包含顺序后者胜出，新增功能样式追加在功能层末尾；`MainWindow.axaml` 只留窗口外壳与内容网格。2–3 项互斥短选项的分段按钮组统一复用 `Controls/SegmentedGroup`（自带 `segmented` 胶囊边框、经 `StyleKeyOverride` 复用 `Border.segmented` 样式并自动生成分隔线），各选项的 `GroupName`、双值绑定与无障碍名称仍在调用处声明。
- Avalonia 使用编译绑定与显式绑定，没有反射式 view locator。
- 崩溃窗口独立使用 `Crash.*` 令牌，就近定义在自身资源中；隔离报告进程没有 `App.axaml`，见 [ADR-020](docs/design/adr/ADR-020-崩溃窗口独立Fluent设计系统.md)。该窗口与 `libmpv` 视频背景、自研 Material 3 动态取色均处于稳定冻结态，非真实缺陷不再追加新抽象、脚手架或复杂视觉测试。

### 4.3 覆盖层与模态实现

- 模态栈交互权及对话框例外见 [CONTEXT.md「模态交互权」](CONTEXT.md#设计系统)。叠层次序为内容 → 设置（100）→ 对话框（200）→ 向导（500）→ 向导退出确认（501）→ Toast（1000）。
- `ZIndex` 只排序兄弟节点，必须声明在覆盖层元素的**使用点**（`MainWindow` / `MainWindowDialogsOverlay` 的直接子项）上；写进样式里的覆盖层内部根 Grid 是无效的。常量取 `LauncherConstants`（`ZIndexSettings` / `ZIndexDialog` / `ZIndexSetupWizard` / `ZIndexSetupWizardConfirmation` / `ZIndexToast`）。
- ESC 的关闭、脏态确认与焦点语义见 [CONTEXT.md「模态交互权」](CONTEXT.md#设计系统)；实现入口为 `MainWindow.OnKeyDown` → `MainWindowViewModel.TryHandleEscape` → 模态注册表。
- `BackgroundViewModel` 在构造器中同步解码内置壁纸，以保证首帧；改为异步前先明确首帧壁纸来源。

组件、动态色及动效规格见[设计规范](docs/design/design-system-spec.md)。

## 5. 日志

### 5.1 级别

| 场景 | 级别 |
|---|---|
| 启动/退出/会话边界、关键流程成功 | Info |
| 关键流程失败（需人工关注）、未处理异常 | Error |
| 可恢复的非严重问题 | Warn |
| 关键流程中间状态、耗时、diff 结果 | Debug |
| 极细粒度诊断（默认关闭） | Verbose |
| 致命错误（进程即将退出） | Fatal |

### 5.2 写法

- `LocalDiagnostics` 是唯一入口；只有 `Program.cs` 和 `UnifiedLogger` 自身可直接调 `UnifiedLogger.LogAsync`。
- 通过构造函数注入 `LocalDiagnostics`，存为 `private readonly` 字段。
- `title` 是日志行的 `[LogTitle]` 标签，用简短 PascalCase 模块名（如 `GameDownload`、`ApiClient`）；受 `DiagnosticsLogTitleContractTests` 守护。
- `message` 放上下文：路径、耗时、计数、状态码（不重复拼进 `title`，`[LogTitle]` 属性已输出标签；`LogEntryReader` 将标签与首行消息分开解析）。不记密钥、盐、Authorization 头、cookie 或 URL 查询串/fragment（外链日志只记 scheme 与 authority）。
- 非热路径可用 `LocalDiagnostics.LogSync`。UI 点击路径（如 `GameDownloadService.Stop()`、`DownloadSession.Pause()/Resume()`）不得 sync-over-async 阻塞 UI 线程，改用显式弃等的 `_ = diagnostics.DebugAsync(...)` 并注释意图。
- 异步上下文用 `await diagnostics.DebugAsync(..., CancellationToken.None)`；日志不传播调用方的取消令牌。

按事件记录，避免逐块下载进度、纯静态工具日志及同一事件的重复日志。

## 6. 本地化

1. 在四个资源文件（`src/Cafe.Launcher.UI/Resources/LauncherStrings{,.zh-Hans,.zh-Hant,.ja}.resx`）中按字母序添加 key-value。
2. XAML 绑定 `{Binding Shell.I18n[newKey]}`；`Generate-LocalizationCatalog.ps1 -Check` 扫描全部生产 `.axaml`，未知键直接使普通构建失败。
3. C# 使用生成的 `Constants/LocalizationKeys` 枚举，`T()`/`F()` 只接受类型化键；字符串仅用于 XAML 与测试资源源的适配。枚举数值不用于序列化或持久化。
4. 四种语言都必须有文本（专有名词可回退英文，但不得留空）；译名以 [UBIQUITOUS_LANGUAGE.md](UBIQUITOUS_LANGUAGE.md) 为准。C# 用 `LocalizationService.T()`/`F()` 获取文案。
5. 新增或重命名 key 后运行 `pwsh ./dev.ps1 i18n`（一键执行 `Generate-LocalizationCatalog.ps1` 与 `Test-LocalizationContract.ps1`），或在本地构建时传 `-p:UpdateLocalizationCatalog=true` 自动刷新生成产物。普通构建与 CI 默认以 `-Check` 只读校验，验证生成产物、四语键集、空值、重复键、格式占位符与 XAML 引用；启动时再验证全部内嵌资源集，避免卫星程序集损坏被英文回退掩盖（[ADR-055](docs/design/adr/ADR-055-本地化资源目录统一生成与提前校验.md)）。
6. 测试直接用 `new LocalizationService()` 读内嵌资源；需要自定义资源表时传 `new LocalizationTestSource(...)`；不要写死预期中文。生成器拒绝错误输入的行为由 `LocalizationCatalogGeneratorTests` 覆盖，`ResxResourceContractTests` 只守嵌入资源的运行时集成。

## 7. DI 与生命周期

### 7.1 登记与解析

- 所有 DI 管理的 Service 与 ViewModel 都是 `AddSingleton`；没有 scoped 边界。
- `UnifiedLogger` 在 `Program.cs` 预创建，经 `existingLogger:` 注入并复用同一实例。
- Microsoft DI 按**解析**的逆序释放服务，不是按登记逆序。新增 `IDisposable` 时检查解析顺序；`Program.RunSession` 在会话结束日志之后显式释放共享的预 DI 日志器。
- 依赖一律构造函数注入，不用属性注入或 Service Locator。测试用构造函数标记 `internal`。

### 7.2 组合根与关闭

- 组合根解析 `LauncherDataRoot` 与 `BuildInfo.Identity` 一次，调用 `AddLauncherCore` 后交给 `AddLauncherPresentationServices`（同时登记生命周期门面 `LauncherPresentationSession`）。构建容器后必须最先解析 `LauncherPresentationSession`，由它拉入 UI 与 Core 依赖，确保逆序释放时先析构表现层再析构 Core；该顺序由 `ServiceConfigurationTests.HostCompositionRoot_ResolvesPresentationSessionFirst` 契约测试守护。
- 组合完成后，宿主仅通过 `LauncherPresentationSession` 调用 UI 生命周期。pre-DI 崩溃路径为既定例外，可直接构造 crash-store、fatal-crash、bootstrap 和 crash-window，以便容器不可用时仍能报告启动失败。
- 正常退出在释放窗口、容器与共享日志器前，必须异步等待 `LauncherPresentationSession.PrepareForShutdownAsync`。游戏操作旅程在关闭时拒绝新任务，并等待下载、修复、续传及 Toast 重试的完整收尾；不能用 `IsDownloadRunning=false` 或取消请求已经发出代替终结屏障，也不能同步阻塞 UI 调度线程。停止意图与收尾语义见 [CONTEXT.md「停止意图」](CONTEXT.md#设置与操作)。

### 7.3 单实例

- Unix 套接字路径不可用（包括 UTF-8 路径超过 AF_UNIX 字节长度限制）时记录警告并允许启动，不因单实例功能不可用而崩溃；此时无法保证单实例或请求转发。
- Debug 构建的单实例互斥体与信号后缀由 `Program.GetSingleInstanceSuffix` 统一追加 `_Dev`（可用环境变量 `CAFE_LAUNCHER_DEV_INSTANCE` 追加自定义后缀），避免调试时唤醒生产实例；Release 构建后缀为空，保持生产 `MutexName` 字面量不变。
- 单实例所有权在 Windows 使用命名 mutex，Unix 使用数据根中的锁套接字；.NET 的 `Local\` 命名空间在 Unix 仅覆盖同一 POSIX 会话。套接字保留在数据根而非 `XDG_RUNTIME_DIR` 是已接受的取舍，见 [ADR-034](docs/design/adr/ADR-034-Unix单实例所有权用数据根内锁套接字判定.md) 与[审计台账](CODEBASE_AUDIT.md)。

## 8. 测试

### 8.1 套件

- 单元测试：`tests/Cafe.Launcher.Tests/`（xUnit v3 + Microsoft.Testing.Platform 2 + Microsoft Code Coverage）。
- Headless UI 测试：`tests/Cafe.Launcher.HeadlessTests/`（xUnit v3 + Avalonia.Headless.XUnit，聚焦窗口生命周期、交互流、焦点、托盘、崩溃窗与线程契约）。

### 8.2 规则

- 一个测试类对应一个被测试类，文件名为 `{Target}Tests.cs`；使用 `Fact`/`Theory`。
- 每个新功能必须有测试；修改日志、本地化、DI 等基础设施时先跑现有全套，再补新增行为。
- 不引入 Mocking 框架；用手写 stub/fake/`HttpMessageHandler` 子类，共享替身放 `tests/TestDoubles/`，按需 Compile-Link 到测试工程（Headless 仅链接实际使用的子集，受 `TestSharedSourceLinkContractTests` 守护）。
- 运行入口和 UI 验证见[开发指南「命令与验证」](docs/DEVELOPMENT.md#命令与验证)。
- 平台门控测试用 `Assert.SkipUnless`/`Assert.SkipWhen` 显式跳过，禁止早期 `return`。
- 通过接缝模拟其他平台时，序列化断言遵循目标格式而非宿主临时路径原文；路径转义测试保留固定的正斜杠与反斜杠用例，不因宿主平台跳过。
- 等待异步状态用 `TestWait.UntilAsync`（Headless 用 `HeadlessTestHost.WaitUntilAsync`，额外推进 UI 调度）；能直接 `await` 就直接等待。例外是 ViewModel 暴露的 `Pending*` 任务，按 `TestSourceWaitContractTests` 使用 `WaitAsync` 限时。有界轮询只走这些设施，测试运行使用仓库入口的挂起保护，不另加临时超时。负向断言确需固定延时时，从 internal 生产常量推导。
- 验证设置外观预览时，等待 `SettingsViewModel.PendingAppearancePreview`，再断言接收预览的 ViewModel 状态，例如 `BackgroundViewModel` 的视频路径和实际播放音量。
- 新服务覆盖成功路径、典型失败路径和关键边界（null、空集合等）。

### 8.3 共享设施

- 临时目录用 `TestDirectory`（拥有创建与清理，派生 `LauncherDataRoot`）；释放顺序是先容器/服务、后目录。资源定位用 `TestRepository`，它缓存路径、直接读取 `.resx`，不安装进程级资源快照。
- 主窗口 ViewModel 用 `MainWindowTestContext` 装配；对象图由 `LauncherTestGraph` 走真实 `AddLauncherServices` 注册构建，测试只替换不确定的接缝（传输、设置装配、进程监视、外部打开、UI 调度）。生产 ViewModel 注册不得在测试图内重新构造；时间、UI 调度与外部打开通过 `PresentationEnvironment` 替换。图先释放容器，再释放显式持有的外部装配，即使装配从未被解析也要释放；可经工厂别名同时被容器捕获的实现必须容忍重复释放。
- Headless 每个用例使用独立数据根（`HeadlessTestHost.CreateServiceProvider(dataRoot:)`），避免同程序集上下文互相看见设置、检查点与崩溃快照。
- 共享设施 `tests/Support/` 的门槛是「两套件都需要、且不含工程专属知识」；场景专属故障模拟留在使用它的测试旁。

## 9. Settings 与持久化兼容性

### 9.1 数据根与路径

- 持久化落点一律经注入的 `LauncherDataRoot`；进程根只由组合根与 ADR-019 保护的 pre-DI 路径解析，`TestUserDataIsolationTests.ProcessRootResolution_IsConfinedToDeclaredPreDiSites` 守护边界。新增落点放进 `LauncherDataRoot.Root` 下的知名路径；文件名声明在 `Constants/LauncherPaths.cs`。随游戏或产品变化的值归 `Models/YostarGameProfile`、`Models/LauncherProductProfile`，唯一出处是 `Constants/LauncherProfiles.cs`（[ADR-025](docs/design/adr/ADR-025-数据根由组合根解析并注入.md)、[ADR-049](docs/design/adr/ADR-049-Linux保留单一数据根并统一小写目录名.md)）。

### 9.2 settings.json 兼容

- 启动器的 JSON 序列化与反序列化使用各程序集拥有的源生成上下文。调用方将 `JsonTypeInfo<T>` 传给共享 HTTP 传输或原子文件存储，保留原有字段名、格式与兼容读取规则。
- `settings.json` 字段名向后兼容：新增字段在 `LauncherSettings` 提供默认值；重命名/删除前明确旧 JSON 的读取策略；`LauncherSettingsService.NormalizeSettings()` 把未知或非法值兜底为有效默认值。
- `LauncherSettings` 新增字段必须同步 `DeepClone()` 与 `ComparedProperties`。漏前者会浅拷贝，漏后者会让保存按钮不再跟踪该字段；`LauncherSettingsTests` 用反射守护两张清单。

### 9.3 写入所有权

- 写入所有权与草稿同步语义见 [CONTEXT.md「已保存设置」](CONTEXT.md#设置与操作)。读取经 `LauncherSettingsService`，写入方由 `AddLauncherCore` 登记；调用方使用 `UpdateAsync`/`ReplaceAsync` 描述变更。`SettingsWriteOwnershipTests` 守护调用方唯一性与持有者声明表。
- `SettingsEditor` 只监听当前草稿及其运行配置。载入或放弃草稿、单独替换 `GameRuntime` 时，先解绑旧实例，再监听新实例，确保保存按钮和运行器探测只响应当前配置。

## 10. 网络与异步

- 出站 HTTP 由 `HttpClientFactory` 提供代理感知租约。JSON 和远程资源流走 `RemoteHttpTransport`，游戏文件走批次级 `IDownloadTransport`，各自负责状态码、重试和缓冲策略（[ADR-022](docs/design/adr/ADR-022-下载会话接缝不升格.md)）。两条通道共用 `RemoteHttpRequestService` 的逐跳地址校验与重定向、`ResponseBodyReader` 的逐次读取超时与取消处理。不要另建 `HttpClient` 或长寿命 handler。
- `RemoteHttpTransport` 将响应和租约一起移交。JSON 在重试范围内完成正文读取与解析，流式请求仅重试到收到成功响应头，调用方负责释放返回的流。JSON、图片和更新文本通过 `RemoteBodyReader` 同时校验声明长度与实际缓冲字节数。
- 本地 DNS 预校验的 `SocketException` 在 URL 校验边界转换为 `HttpRequestException`（`NameResolutionError`），保留原始异常且不缓存失败。调用方复用既有重试、备用端点与失败提示；取消仍原样传播。
- 客户端偏好在租约取得时读取已保存设置，语义见 [CONTEXT.md「客户端偏好」](CONTEXT.md#设置与操作)。直连容忍 Clash/mihomo 的 Fake-IP 地址段，代理出口不容忍；直连请求失败时保留针对 Fake-IP 的诊断指引。
- 异步调用直接 `await`，避免 `.Result`、`.Wait()` 或 `Thread.Sleep` 阻塞。取消令牌显式传播；明确不传播时使用 `CancellationToken.None`。

## 11. 文件与文档

- 全仓文本文件（含 C#、XAML、工程/props/targets、YAML、JSON、Markdown、PowerShell 及 `native/libmpv/COPYING*`）统一使用 UTF-8（无 BOM）/LF。`.ps1` 全部由 PowerShell 7 (`pwsh`) 执行，不兼容 Windows PowerShell 5.1，因此不需要 BOM。`.editorconfig` 与 `.gitattributes` 必须一致，`.ps1` 的无 BOM 与 LF 由 `LineEndingPolicyContractTests` 守护。
- 文档按[开发指南「文档职责」](docs/DEVELOPMENT.md#文档职责)维护：现行规则更新所属来源，其他入口引用。用户可见行为变更遵循[配套用户文档站同步要求](docs/DEVELOPMENT.md#配套用户文档站)。历史计划与研究记录保留事实时间；审计发现只维护在 [CODEBASE_AUDIT.md](CODEBASE_AUDIT.md)。

## 12. 工具链与依赖

### 12.1 版本表

| 工具/库 | 版本 | 用途 |
|---|---|---|
| .NET SDK | 10.0.404 | Runtime / SDK（`global.json` 钉住，`latestFeature` 滚动） |
| Avalonia / Avalonia.Desktop | 12.2.2 | UI Framework |
| Avalonia.Controls.ColorPicker | 12.2.2 | 自定义主题色取色器 |
| MarkView.Avalonia | 12.5.1 | 基于 Markdig 的更新说明 Markdown 预览 |
| Avalonia.Themes.Fluent | 12.2.2 | Fluent 主题 |
| Avalonia.Headless.XUnit | 12.2.2 | Headless UI testing |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | 调试期 UI 诊断（Debug 专用，Release 不分发） |
| CommunityToolkit.Mvvm | 8.4.2 | MVVM source generators |
| Material.Icons.Avalonia | 3.0.2 | Icon library |
| libmpv（Windows x64 LGPL 构建） | 2026-12-08-afd386480c | 视频背景 Render API；版本与双重 SHA-256 见 `native/libmpv/manifest.json`，不属于 NuGet 依赖 |
| libmpv（Linux x64 便携版 LGPL 构建） | mpv 0.41.0，ic-plugin-videocodecs v0.1.1 | 视频背景 Render API；来源和 SHA-256 见 `native/libmpv/unix-manifest.json`，系统安装包使用发行版运行库 |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | DI 容器 |
| Shirasagi0012.MaterialColorUtilities | 0.2.0 | Material 色彩工具 |
| Serilog | 4.4.2 | Logging pipeline |
| Serilog.Sinks.Async | 2.2.0 | 异步日志 sink |
| Serilog.Sinks.File | 8.0.0 | 文件日志 sink |
| xunit.v3.mtp-v2 | 4.0.4 | Test framework / MTP 2 runner（Headless 覆盖为 3.2.2） |
| Microsoft.Testing.Extensions.TrxReport | 2.5.3 | TRX 测试报告 |
| Microsoft.Testing.Extensions.HangDump | 2.5.3 | 无活动超时保护（不生成 dump） |
| Microsoft.Testing.Platform.MSBuild | 2.5.3 | 两套测试的 MTP MSBuild 集成，避免旧 xUnit 引入已弃用版本 |
| Microsoft.Testing.Extensions.CodeCoverage | 18.12.0 | 运行时覆盖率（Cobertura） |
| Inno Setup | 7.0+ | Windows installer（脚本强制最低 7.0，CI 安装 7.1.1） |

版本以 `Directory.Packages.props` 为准，`.NET SDK` 以 `global.json`、libmpv 以 `native/libmpv/*.json` 清单为准；升级时同步本表（受 `InstallerContractTests` 守护），流程见[开发指南「依赖与 CI」](docs/DEVELOPMENT.md#依赖与-ci)。

### 12.2 测试运行时

测试基于 `global.json` 选择的原生 Microsoft.Testing.Platform 2。两个测试工程使用 `xunit.v3.mtp-v2`、`OutputType=Exe` 和 `UseMicrosoftTestingPlatformRunner=true`，不依赖 VSTest 适配器。Unit 使用中央 xUnit 版本，Headless 通过 `VersionOverride` 保留 3.2.2 扩展 API；升级前验证 Avalonia 扩展兼容性。并行化声明分别为 `[assembly: Parallelization(Mode = ParallelMode.Collections)]`（修改全局静态状态的测试归入 `DisableParallelization = true` 集合）与 `[assembly: CollectionBehavior(DisableTestParallelization = true)]`。

两套测试显式引用中央版本的 `Microsoft.Testing.Platform.MSBuild`，使构建集成与报告、挂起保护使用同一 MTP 版本，避免 Headless 的 xUnit 3.2.2 默认解析到已弃用的 2.0.2 构建集成包。

### 12.3 覆盖率

覆盖率使用 Microsoft Code Coverage 的运行时分析器与 Cobertura 输出，仅采集单元套件（`Cafe.Launcher.Tests`），不再对串行 `HeadlessTests` 加插桩。选择该收集器是因为 coverlet.MTP 静态插桩会跳过已被控制器加载的 UI 程序集；Headless 兼容性风险见[审计台账](CODEBASE_AUDIT.md)。

棘轮基线仅守核心业务程序集（`Cafe.Launcher.Core` + `Cafe.Launcher.Updater.Core`），不再对表现层（`Cafe.Launcher.UI`）强制全局高棘轮；全单元套件手写 C# 覆盖率仍同步输出作参考。行覆盖率按文件和行统计命中；分支覆盖率使用类级源码行的 `condition-coverage` 分子与分母计算下限。Core 行覆盖率与分支覆盖率下限均须达到 50% 底线；棘轮基线仅在 Windows 强制（平台专属分支在非 Windows 上结构性不可达，非 Windows 宿主只校验 50% 底线并输出跳过说明）。
