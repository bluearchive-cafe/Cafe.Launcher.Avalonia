# 项目审计状态

`CODEBASE_AUDIT.md` 是审计发现、接受风险和待办优先级的唯一事实源。只维护当前仍有决策价值的内容；已解决事项从正文移除，由 Git 历史保存，不另建台账、快照或候选清单。

## 当前结论

| 项 | 当前值 |
| --- | --- |
| 审计日期 | 2026-12-13（第二轮 7 个分模块只读子代理全面审查 + 主代理复核 + 全部 27 项已验证发现一次性修复与全量验证；未遗留新的 Critical／High／Medium／Low 项） |
| 审计基线 | `f04dbd85`（工作区包含本轮 27 项修复与回归测试，待提交） |
| 本次源码版本 | 审查基线为 `f04dbd85`。本轮发现的 2 High、13 Medium、12 Low 共 27 项已全部修复并通过 `verify.ps1` 与独立 Updater Release 构建。 |
| 范围 | 7 个模块子代理覆盖：架构边界与宿主 DI／IPC／崩溃报告／自更新器、Core 网络/下载/安全、Core 运行时/设置/迁移/自更新、UI Shell/游戏操作/视频、UI 设置/向导/资源面板/诊断/控件、XAML/设计系统/本地化、测试/CI/打包/供应链；随后逐条源码复核、一次性修复并补齐回归测试与契约守卫，最后执行完整 `verify.ps1` 与 `Cafe.Launcher.Updater` Release 构建。真实安装、真实网络下载、Linux 符号链接实机迁移与 Linux／macOS 桌面运行仍未覆盖。 |
| 项目画像 | .NET 10 / Avalonia 12 桌面游戏启动器，含独立 Windows 自更新 helper；Windows 为支持平台，macOS/Linux 构建为实验性 |
| 健康度（2026-12-13） | 未遗留新的 Critical／High／Medium／Low 缺陷。既有分层、关闭契约、下载续传与 CRC 校验、进程闸门、模态与注入防护、供应链钉住总体保持；2026-12-13 第二轮完整验证通过（Unit 3069、Headless 548、Release 资源契约 8，手写行覆盖率 88.98%、分支下限 82.48%，相对棘轮 0.8880／0.8235 余量 +0.18pp／+0.13pp）。 |
| 当前待处理 | 1 项（1 项 Medium：`AUD-PKG-002`；2026-12-13 架构精简已关闭 `AUD-ARCH-017` 与 `AUD-UI-002`） |
| 已接受风险 | 13 项（1 项 Medium、12 项 Low） |
| 当前优先级 | 剩余唯一开放项为 Medium `AUD-PKG-002`（发布物签名/公证产品决策）。视频逐帧内存保留继续按 `AUD-PERF-009` 的接受边界执行；修复规划耗时按 `AUD-PERF-012` 的实测边界接受。 |

## 开放发现

### AUD-PKG-002 — 发布物未签名、macOS 未公证

- 严重度：Medium；置信度：高（缺失证据）；状态：`open`；处置：Product Decision。
- 证据：`installer/windows/Cafe.Launcher.iss` 无 `SignTool` 配置；`.github/workflows/{build,release}.yml` 无 Authenticode、`codesign` 或 `notarytool` 步骤。2026-11-23 已在本仓库 README／TERMS 与配套文档站安装、FAQ 页面声明未签名状态、SmartScreen／智能应用控制的预期提示及用户自担风险的绕过说明；签名决策本身仍未落地。
- 影响与边界：Windows 每次安装触发 SmartScreen，macOS 未公证应用会被 Gatekeeper 阻断，用户需绕过系统提示；不影响已安装用户的运行。签名需要证书与发布密钥，属于产品与成本决策。
- 建议：若承诺正式分发，接入 Authenticode 与 Developer ID／公证并在 CI 验证签名；若暂不签名，登记为已接受风险，并保持用户文档对系统提示的说明与发行策略同步。
- 建议验证：完成条件为决策落地：要么 CI 验证签名／公证产物，要么接受风险条款与用户提示同步完成。

## 已接受风险

| ID | 当前取舍 | 重开条件 |
| --- | --- | --- |
| `AUD-PERF-009` | 接受为上游渲染栈问题，并用产品行为限制暴露：窗口失焦即暂停视频背景（2026-11-10 实现，与隐藏／最小化并列），未采用 `gpu-dumb-mode`。实测（1080p60 片段，1300×754，GTX 1050 Ti／32.0.15.8157，ANGLE 2.1.1 D3D11）：连续播放私有内存约 0.8 MB/s 线性增长、7 分钟无平台期，增长与 libmpv 执行的 GL pass 数同量级；每帧 `glFinish`、`opengl-pbo=yes`、`hwdec=no` 均不改变斜率，无 libmpv 的变化像素对照基本持平；生产控件 16 轮门槛比较为 +34.35 MB（超 32 MB），释放只归还一部分。失焦暂停只缩短累积时长，不改变斜率；视频控件存活期间保留窗口级 `BitmapCache`（仅在关窗分离控件时恢复），避免每次切回静态背景重建全窗口缓存抬高合成器帧缓冲高水位；32 MB 门槛继续用于短窗口的释放／重建回归与拥有资源归零，但不再解释为长时内存有界；证据见[视频实验记录](docs/research/video-background-prototype.md#2026-11-10-逐帧保留定位)。 | 上游修复（mpv 的 GL pass 执行、ANGLE D3D11 后端或显卡驱动）后复测；收到长时会话内存占用或崩溃报告；需要重新宣称长时内存有界时；或更换渲染集成方案（如软件渲染 API 或原生 D3D11 交换链）。 |
| `AUD-DEP-002` | 单元测试使用 `xunit.v3.mtp-v2` 4.0.3，Headless 经 `VersionOverride` 保留 3.2.2：`Avalonia.Headless.XUnit` 12.1.6 使用 xUnit 3.2.2 的扩展 API，而 xUnit 4 的扩展接口有破坏性变更；其 nuspec 只声明最低 `[3.2.2, )`。2026-11-01 实测升级 4.0.2 并迁移程序集并行化声明后可以编译，但测试发现器调用 `TestIntrospectionHelper.GetTestCaseDetails` 时抛出 `MissingMethodException`，16 项 Markdown 定向测试全部失败；已恢复 3.2.2。2026-11-10 升级到 12.1.6／4.0.3 后复核签名：4.0.3 的 `GetTestCaseDetails` 仍比 3.2.2 多一个参数，adapter 的调用点不兼容，结论不变。两套都经显式 `mtp-v2` 包统一在 MTP 2.5.2。取舍见 `PROJECT_CONVENTIONS.md` §12 与 `docs/research/mtp-migration.md`。 | `Avalonia.Headless.XUnit` 发布支持 xUnit 4 扩展 API 的版本并通过 Headless 套件验证后，升级 Headless 并把并行化声明迁到 `[assembly: Parallelization(...)]`。 |
| `AUD-ARCH-007` | 系统代理指纹变化会释放旧 handler，使在途下载批次最多失败一轮；下一轮新租约可恢复。引用计数方案并发复杂度更高。 | 出现不可恢复下载失败，或重试无法切换到新 handler。 |
| `AUD-PERF-001` | 实际更新对约 1.09 GiB 客户端做 CRC64 自愈校验：冷读约 5.9 秒、热读约 0.9 秒；只在真实更新发生，保留内容自愈价值更高。 | 受管理客户端接近 10 GiB，按现有系数冷读将接近 54 秒。 |
| `AUD-PERF-012` | 修复规划的串行全清单 CRC 接受为当前规模下的合理成本，不并行化。2026-11-12 在真实安装上实测（i5-10400F、31.8 GB RAM、Windows 10、游戏位于 SanDisk SSD PLUS 1000GB SATA SSD；清单为客户端自带官方清单 157 个文件／1,142,879,023 字节，即 1.09 GiB）：首次扫描 4.32 秒（252 MiB/s，近冷态），紧接的热扫描 3.25 秒（336 MiB/s）；真实 `ManifestDiffCalculator.CheckHashAsync` 匹配路径（含 `PlannedHashes` 见证采集与 `FileActivityReporter`）3.55 秒，diff=0、planned=157。规划阶段已有百分比反馈：100 ms 门控下 36 次回调、22 个不同百分比、最高 100%，“无进度”前提不成立（`AUD-PERF-007`）。并行只对磁盘受限的 SATA SSD 有边际收益，却要保留确定性失败列表与取消语义的额外复杂度；安装阶段仍按 CPU 数并行。 | 受管清单接近 10 GiB（按实测冷读速度约 42 秒），或在机械盘／慢速存储上实测规划超过约 30 秒，或规划阶段失去百分比回调。 |
| `AUD-PERF-004` | 五张 460×220 横幅每轮重解码约 10 ms 后台 CPU，显著低于同路径网络成本；位图缓存会增加所有权与失效复杂度。 | 横幅数量或尺寸使单轮解码接近 100 ms，或刷新路径其他成本降至同量级。 |
| `AUD-SEC-001` | URL 校验与实际拨号间仍有 DNS 重绑定窗口；风险受 GET-only、80/443 端口和响应不回传约束。 | 增加非 GET、敏感内网动作，或把响应内容返回给不可信调用方。 |
| `AUD-SEC-002` | 上游协议要求资源面板 UID 位于 HTTPS 查询串；应用日志会剥离查询串，但代理和服务端访问日志仍可见。 | 上游支持请求体传输，或 UID 的敏感级别提高。 |
| `AUD-SEC-004` | System 代理模式向 WinINet 配置的代理发送当前用户默认凭据；这是同用户信任边界内的兼容性取舍。 | 支持来自更低信任来源的代理配置，或默认凭据不再是产品要求。 |
| `AUD-SEC-006` | 直接路径容忍 CGNAT/Fake-IP 地址段以兼容 Clash/mihomo 与部分 CDN；请求仍限 GET、80/443，并剥离跨主机重定向凭据。 | 能可靠识别代理接管而不影响双栈/Fake-IP 用户，或请求能力扩大。 |
| `AUD-SEC-008` | 高级设置「允许本机或内网地址」（默认关闭）可显式放宽「DNS 解析结果必须是公网」这一条，供 FastGithub 等把域名指向本机服务的 hosts 型加速器使用；scheme、userinfo、端口、`localhost` 名字与字面地址仍拒绝，请求仍限 GET 与 80/443（ADR-060）。开启期间可访问本机/内网的 80/443 服务，属用户显式接受的放宽。 | 出现无需用户开启的自动放宽；请求能力扩大；或能可靠识别加速器接管而无需放宽校验。 |
| `AUD-PKG-001` | Linux 三格式按「随 GitHub Release 分发的上游 vendor 包」定位：RPM 安装在 `/opt`、无 `Source`、关闭 `%__os_install_post`；满足可安装、依赖可解析、元数据可校验，不宣称满足 Fedora/openSUSE/Debian 官方仓库收录规范。 | 计划提交任一官方仓库（含 OBS/COPR/AUR 正式收录）时，按该仓库规范重审。 |
| `AUD-LNX-001` | Unix 单实例锁套接字仍放在 `$XDG_DATA_HOME/cafe-launcher`，没有迁到规范更对应的 `$XDG_RUNTIME_DIR`（ADR-034、ADR-049）。运行期文件因此留在持久数据根；内核原子锁与跨进程转发语义不变。 | `$XDG_RUNTIME_DIR` 成为运行时信号的硬性要求，或单实例/转发协议本身需要重做。 |
| `AUD-UI-001` | 不提供 Windows 高对比度（`ThemeVariant.HighContrast`）变体：仓库没有 `HighContrast` 的 `ThemeDictionaries`，主题解析只在 Light/Dark 间切换。常规可读性由 AA token 契约（`DesignTokenContrastTests`）与 §7 豁免区走查承担；高对比度专项对比度不作承诺。见 `docs/design/design-system-spec.md` §5。 | 无障碍要求把系统高对比度列为硬性目标，或收到该模式下的可读性缺陷报告。 |

## 已验证的工程状态

### 生命周期与关闭

- 游戏操作旅程拥有关闭入口与在途计数；关闭拒绝新工作，等待手动安装、修复、续传及 Toast 重试的完整收尾后，宿主才继续释放依赖。计数不依赖运行态，已经用户停止但仍在收尾的任务也受保护。真实 DI／下载会话测试使用取消后的延迟完成门验证等待和检查点去留，既有卸载关闭门禁保持不变。
- 壁纸的生产构造链已传递窗口尺寸服务；构造／释放订阅守卫与真实 DI、真实窗口尺寸服务的首次解码及放大重解码回归共同保护接线。内置壁纸的首帧与避免重复解码仍由原有用例保护。
- 启动续体现在由 `LauncherPresentationSession` 跟踪：关闭请求可等待启动收尾（3 秒预算），启动未完成时关闭令牌源不提前释放；跨进程监听器的停止与释放不再阻塞调用线程。会话看护首轮扫描在后台执行并复用 5 秒限时 race，超时按「未知」保留会话，进程闸门与看护共用同一限时实现。

### 分层与公开面

- Core 的 `Models/` 外顶层公开 class 从 47 个收缩至 27 个，保留项逐条说明跨程序集调用理由；Cookie、公告状态、系统动效、显卡探测、Proton 发现、文件下载、下载传输及进程跟踪均经接口登记，生产调用方不能直接引用 internal 实现。纯 Core 的单例解析、重复登记及公开面契约通过；未开放生产 `InternalsVisibleTo`。HTTP 响应处理、重试、路径查找与 JSON 转换等私有辅助也已收回。
- 2026-10-31 复核：宿主 → UI → Core → Updater.Core 的工程依赖与 ADR-042 一致；Core 生产引用只有 DI 与 Serilog 家族，不引用 Avalonia。宿主经 `LauncherPresentationSession` 进入 UI；独立 updater 只引用 Updater.Core。两套既有测试、程序集声明集和公开面守卫均通过。
- Core 提供 HTTP／协议、远程清单读取、底层文件下载、下载检查点、安装状态、游戏下载/修复引擎、游戏启动与校验、卸载、桌面快捷方式、游戏运行器和自更新（ADR-064）。UI 的 `IGameOperationExecutor` 将启动、下载/修复与卸载交给 Core；UI 仅负责编排、结果本地化呈现与窗口动作，不再承载无 Avalonia 依赖的核心下载或快捷方式实现。
- 已保存设置快照所有权已于 2026-12-13 收回 Core（ADR-063，关闭 `AUD-ARCH-017`）：`LauncherSettingsService` 持有权威内存快照并支持冷启动惰性水合，网络偏好闭包直读 Core 快照；`SavedSettingsWriter` 通过可选的 `ISavedSettingsObserver` 在事务锁内同步表现层编辑器，Core-only 宿主零表现层注册即可完整运行。
- 2026-12-13 样式与代码精简：`MainWindow.Styles.axaml` 剩余 Settings / Markdown / Banner 特性样式抽入 `Views/Styles/`（关闭 `AUD-UI-002`）；合并 `ShellSelfUpdateCoordinator` 至 `ShellSelfUpdateFlow`、合并单服务 `AddLauncherPresentation()` 包装、清理 8 个零多态/内化接口、收拢 18 个碎片 DTO/枚举文件并消除手写 DI 工厂样板。
- 架构以垂直 `Features/` 和共享 `Services/Helpers/Models` 为主；未发现新的非 Shell feature 具体类型越界。该结论针对 `Features/` 之间的互引；功能消费根 `ViewModels/` 窗口级契约（Shell、Dialogs）已于 2026-11-11 裁决为声明例外，见 `PROJECT_CONVENTIONS.md` §2.3（原 `AUD-ARCH-018`）。
- 2026-10-20 专项未将 Shell 的聚合职责、`IGameOperationExecutor` 的转发接缝、`DownloadSession` 的体积判为应拆分的问题，本次维持这一判断：前者是规范声明的聚合边界，后两者受 ADR-021／ADR-022 的测试接缝与会话封装决策保护。文件安全、更新校验和确认后状态复查位于不同信任／时间边界，不因重复出现就视为过度防御。
- 2026-11-12 去重收口（两批）：进程扫描的限时 race 由 `BoundedProcessScan` 单点提供；路径相等比较统一使用 `GamePathValidator.PathComparison`；`DirectoryTreeDeleter.IsUnder` 成为自更新暂存路径的唯一包含判断；快捷方式旧入口枚举收敛到 `EnumerateLegacyShortcutPaths`；测试诊断替身统一为共享 `RecordingDiagnostics`；`ImageCacheService` 两段临时文件写入合并为 `WriteCacheFileAsync`；GitHub API 请求选项收敛到 `CreateGitHubRequestOptions`；User-Agent 收敛到 `LauncherUserAgent`（保留 GitHub 与图片缓存既有后缀差异）；临时文件删除统一走 `FileCleanup.TryDelete`；`--version` 复用 `LauncherBuildIdentity`；测试下载源替身移入 `tests/TestDoubles`。同步规范命名：`PollingLoopCompletion`、`StartupTask`、`TryDeleteLegacyShortcutPaths`。其余候选（原子写盘、语言集合、最长前缀、路径包含变体、测试延迟闸门、CI Inno 安装块）语义或参数仍有差异，等出现真实第二使用场景再抽象，不预先合并。

### 设置、数据与更新

- 设置保存测试用可控 Toast 延迟稳定复现「已发出成功提示，但等待后续刷新完成时显示集合已空」；断言改为观察实际发出的单条成功通知，并分别覆盖立即过期和保持显示。没有增加休眠或放宽通知数量／严重度断言；这修复的是时序相关的观察缺陷，不声称重现了历史运行的全部调度。
- 2026-10-20 数据根收口：ADR-048 的 Linux 四类 XDG 根在发布前由 ADR-049 撤销，所有平台保留单一数据根；Linux 使用小写 `cafe-launcher`，旧 `Cafe Launcher` 首次启动逐项并入；`LauncherDataRoot` 恢复单一 `Root`，`LauncherDataRootTests` 与 `LauncherDataRootMigrationTests` 已同步。Unix 套接字留在数据根，登记为 `AUD-LNX-001`。
- Windows updater 已独立成项目，下载包与 helper 应用前均验证 SHA-256；便携换位在新版本启动成功前保留备份、失败可恢复旧版。自更新包名先经文件名净化，并断言下载落点位于更新目录内；元数据里的敌意名字被拒绝而不是越界写入。
- `settings.json` 读取不再因结构非法而逃逸：非对象根、不可归属到单个字段的错误按默认处理，单字段类型错误只重置该字段；坏文件在覆盖前复制到 `settings.json.bak` 并记录诊断。根为 `null`／数组、集合为 `null`、单字段类型错误均有回归用例。
- 下载失败的重试域按语义划分：连接、传输中断、CRC／Content-Range 非法进入网络重试并保留或清理续传文件；本地磁盘与权限失败直接上抛，不删除可续传的 `.tmp`。服务端忽略 Range 返回 200 时进度归零重算，确定性失败（Fake-IP／DNS／被阻断地址）不再消耗网络重试。
- 资源面板保存以 HTTP 2xx 为成功判据：服务端保存处理器同样以 `response.ok` 判定，该端点没有业务状态封装，因此不解析响应体（`ResourcePanelApiClient.SaveConfigAsync` 注释与 `CONTEXT.md` 已记录）。面板关闭始终可用，关闭时取消在途请求、等待收尾并丢弃迟到回答。
- GitHub Actions 第三方 action 使用完整 SHA，默认权限 `contents: read`；NuGet 使用中央版本、锁文件、locked restore 与 `NuGetAuditMode=all`。2026-10-31 的 solution 直接与传递依赖漏洞查询未发现已知漏洞；本次未重新查询弃用状态。
- 下载、校验和进度回调有并发上限与回归守卫。

## 工程判断

### 性能与可复用性

1. **现有性能保护应保留。** `LauncherCoreService` 并行发起六项远程读取并设整体 30 秒预算；`HttpClientFactory` 复用 handler。下载执行上限 10，安装验证上限按 CPU 数钳制到 1–8；下载进度以 100 ms 门控，文件校验以百分比去重。`Crc64Service` 使用池化缓冲和 slicing-by-8；下载后已验证哈希与修复规划的文件见证在后续安装阶段复用。不能通过删除自愈校验、无限增加并发或重复封装传输层来宣称性能提升。
2. **启动的可操作时间值得单独测量。** `LauncherCoreService.LoadAsync` 的 `Task.WhenAll` 同时等待游戏配置和运营／社交资源，Shell 在快照应用前保持忙碌。因而单个非关键资源迟缓也会拖住首次可操作时间，直至该项结束或远程预算取消；这是源码确定的等待依赖，不是本次测得的真实启动耗时。可评估先交付本地状态与关键游戏配置，再后台补充展示数据；需要更新快照、刷新及取消契约，避免旧结果覆盖新状态。先用受控延迟端点测量，再决定是否改变当前整批快照语义。
3. **有界并发不等于有界任务数量。** `DownloadExecutor` 为整个文件列表创建异步任务，再由信号量限流；下载与验证的等待任务／结果数组随文件数增长。本次未证明当前清单规模存在内存瓶颈，不登记缺陷。若后续管理大型清单，再比较固定 worker 或有界队列的分配量、取消成本和吞吐，保留确定性失败列表与进度语义。
4. **档案化支持换游戏构建，不代表多游戏并行。** `YostarGameProfile` 与 `LauncherProductProfile` 已集中身份信息，底层下载和路径处理可复用。但当前 DI 全单例、设置中的单一 `GamePath`、数据根中的单一续传文件、活动下载与游戏会话看护共同表达「单游戏、单会话」。多游戏产品还需要按游戏标识划分设置、检查点、操作互斥与生命周期；只增加档案会产生状态串用。没有该产品需求时继续保留现状。
5. **Shell 的集中不是独立缺陷。** `ShellLifecycle` 负责跨功能接线、刷新、公告与自更新编排；已有 `ShellRefreshCoordinator`、`ShellSelfUpdateFlow` 和模态登记接缝。应按任务所有权与可独立验证的流程演进，而不是按文件行数拆出更多转发类型。既有大量源码／XAML 声明集守卫能保护约定；关键 DI 转交还需行为接线测试，不能由覆盖率替代。

### 架构演进可行性

建议继续使用 .NET／Avalonia、MVVM 与垂直功能组织，先演进为**后台工作流可独立运行的模块化单体**。当前架构已经具备迁移起点：注入的数据根与产品档案、Core 的传输与持久化能力、操作 executor 测试接缝、独立 updater，以及现有回归套件。主要成本在设置和操作结果的语义迁移，而非移动目录。

| 路线 | 能解决什么 | 成本与适用条件 | 判断 |
| --- | --- | --- | --- |
| 保持当前分层，强化接线与生命周期回归 | 当前可靠性与壁纸行为 | 成本最低；单游戏桌面产品持续维护 | 两项具体修复已落地，继续保持回归 |
| 将后台操作工作流逐步下沉 Core，UI 保留旅程与呈现 | CLI、辅助宿主、不同 UI 可复用完整操作；独立验证后台生命周期 | 中等；需要结构化结果、设置来源和生命周期契约 | 推荐演进方向 |
| 再拆 Application／Domain／Infrastructure 程序集 | 编译期隔离用例与外部实现，约束多个适配器 | 中高；有真实第二宿主、协议或存储适配器，且当前 Core 依赖成为负担时更有价值 | 条件成熟后再拆 |
| 独立后台进程、微服务、插件化或更换 UI 框架 | 进程隔离、跨进程共享任务或不受信任扩展等新能力 | 高；新增 IPC、协议版本、崩溃恢复、部署与诊断成本 | 当前没有证据支持投入 |

推荐拆成以下可分别验证、可回退的阶段；这是讨论方案，尚未实施或形成替代 ADR：

1. **先建立行为基线。** 关闭等待和壁纸接线的具体缺口已修复；后续记录启动到可操作、冷／热更新、修复吞吐、峰值内存及操作中关闭的基线。基线需声明硬件、清单、缓存和网络状态。本次覆盖率测试时长不作为产品性能基准。
2. **明确设置真值归属。** 若决定支持 Core 独立运行，由 Core 拥有可初始化、可读取的已保存快照，网络继续按使用时机拉取；UI 持有草稿和预览，写入仍经唯一协调器并可等待地同步编辑器。不能把「落盘完成后编辑器已更新」改成弃等事件，也不能恢复逐调用方推送网络偏好。需修订 ADR-024／028 与 `AUD-ARCH-017`；先做 Core-only、完整宿主、初始化前后与保存后的接线验证。此前暂缓决定保持有效。
3. **先迁移结果契约，再迁移后台实现。** 把游戏操作结果改为稳定错误 code、路径、计数、残留等结构化数据；本地化、Toast、确认框和窗口动作由 UI 映射。迁移现有 `IGameOperationExecutor` 接缝及必要结果类型，再整体迁移 `DownloadSession`／执行器／差异计算／检查点／启动校验／卸载工作流与清单读取到 Core 的游戏操作模块。UI 的 `GameOperationJourney` 保留用户确认、重试提示与启动后窗口行为。实现保持 internal，按调用需要公开契约；保留 ADR-021 的后端接缝和 ADR-022 的会话封装，不升格私有 Plan／Execute 分段。
4. **用最小第二宿主验证复用。** 仅引用 Core，在隔离数据根、假网络和假进程适配器下完成安装、修复、取消、退出续传与卸载，不登记 Avalonia、UI 本地化或编辑器。以这项试验确认接口足够深、依赖闭包完整，再决定是否值得增加 Application／Infrastructure 工程。每批迁移通过受影响用例与 `verify.ps1`，不同时改写下载算法、持久化格式和 XAML 资源位置。

迁移期间必须保持旧 `settings.json` 读取、官方安装状态、续传文件、数据根、用户停止与进程退出的差异、卸载的整树范围与进程复查，以及 updater 私有协议兼容。程序集／公开面／命名空间守卫需随迁移更新，而非通过扩大豁免绕过。阶段二和三改变既定所有权及分层决策，应先记录 ADR，再同步 `PROJECT_CONVENTIONS.md` 与 `CONTEXT.md`。

这一路线的收益是复用、变更局部性与可验证生命周期；不会自动提高下载速度或降低渲染成本。应用逻辑与表现／基础设施分离的方向参考 [Microsoft 架构原则](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/architectural-principles)；生命周期和单例线程安全约束参考 [Microsoft DI 指南](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/guidelines)。这些原则可用于桌面产品，不能直接照搬 Web 的请求作用域模型。

## 验证边界

### 当前验证（2026-12-13，第二轮）

- **完整验证（2026-12-13，Windows x64，SDK 10.0.404）**：全部 27 项审查发现修复后运行 `pwsh ./verify.ps1`，退出码 0；本地化契约扫描通过；Debug／Release 构建均零警告、零错误；Unit 3069 项（3048 通过／21 项平台或权限跳过／0 失败），Headless 548 项全部通过（仅更新因英文术语对齐触发换行的 `setup-wizard.png` 基线并目视确认），Release 资源契约（`ResxResourceContractTests`）8 项全部通过。手写 C# 行覆盖率 88.98%（23852/26805）、分支覆盖率下限 82.48%（8345/10118），高于棘轮 0.8880／0.8235（余量 +0.18pp／+0.13pp）。独立 `Cafe.Launcher.Updater` Release 构建零警告、零错误；验证引入的 `packages.lock.json` RID 段副作用已还原。
- **本轮修复范围（2026-12-13，2 High / 13 Medium / 12 Low 共 27 项）**：`release.yml` AppImage 工具链步骤显式声明 `shell: bash` 并补契约断言；`WindowChromeViewModel` 在「最小化到托盘」且下载中时免确认直隐托盘、`CloseAfterStoppingDownload` 与强制退出公告（`ShellPresentationWiring`）改走 `ShutdownRequested`；`ManifestValidationService` 收窄 `RemoteManifest` `try/catch` 至远端拉取、放开 `GamePathValidator` 路径安全异常并补齐 `JsonException` fail-open；`DownloadSessionFactory.TryCreateForResumeAsync` 坏检查点路径容错并统一 `GamePathValidator.PathComparison`；`FileDownloadService` 流式写盘按 `expectedSize` 设字节上限；`LocalInstallationStateStore` 替换/删除前清除 `ReadOnly`；`DirectoryTreeDeleter.IsUnder` 修复卷根双分隔符；`GameSessionMonitor` 释放后守卫 `BeginTermination`/`EndTermination`/`MarkExitedIfRunning`；`GameOperationsViewModel` 会话状态跨线程投递版本号去重；`SettingsAppearanceViewModel.Load` 取消在途壁纸取色；`ResourcePanelViewModel` 切换 UID 来源落盘后检取消直调 `LoadResourcePanelCoreAsync` 及保存手动 UID 失败补齐 `MarkItemsFailed()`；`LogExportService.AddCrashReports` 枚举异常降级跳过；`RemoteMarkdownView.ImageScope` 缓存 `lifetimeToken`；`App.axaml` `Launcher.Color.Warning` 迁入明暗 `ThemeDictionaries`（Dark `#FFFBBF24`）并补对比度测试、`UninstallDialog` 改 `DynamicResource`、`SetupWizardOverlay` 空路径改 `Danger.OnSoft` 且状态行改 `Grid` 折行、`MainWindowLogViewerOverlay` 工具栏改 `Grid + WrapPanel` 防裁剪、`Diagnostics.axaml` 筛选按钮预留 2 DIP 焦点边框、`CrashReportWindow` 与 `MainWindow` 令牌清理、英文 `.resx` 两处术语对齐；`UiStyleContractTests.Tokens` 补全 `Controls/*.axaml`、`UiAccessibilityContractTests` 补全 `SplitButton`/`HyperlinkButton`/`ToggleButton`/`RepeatButton`、`release.ps1` 修复 `-Force` 标签 `-f` 与正斜杠路径、`Test-LocalizationContract.ps1` 修复跨平台路径分隔符正则。

### 前次验证（2026-12-13，首轮）

- **完整验证（2026-12-13，Windows x64，SDK 10.0.404）**：全部 19 项审查发现修复后运行 `pwsh ./verify.ps1`，退出码 0；本地化契约扫描通过；Debug／Release 构建均零警告、零错误；Unit 3062 项（3041 通过／21 项平台或权限跳过／0 失败），Headless 548 项全部通过，Release 资源契约（`ResxResourceContractTests`）8 项全部通过。手写 C# 行覆盖率 89.02%（23799/26733）、分支覆盖率下限 82.55%（8323/10082），棘轮已收紧至 0.8880／0.8235（余量 +0.22pp／+0.20pp）。独立 `Cafe.Launcher.Updater` Release 构建零警告、零错误；验证引入的 `packages.lock.json` RID 段副作用已还原。
- **本轮修复范围（2026-12-13）**：修复 2 High、12 Medium、5 Low 共 19 项并附回归测试与契约守卫——`DownloadSession` 冷快照提交携带已解析 `GameConfigResponse`（及检查点清理改用 `FileCleanup.TryDelete`）、`RemoteImageStore` 缓存键白名单与目录包含二次断言、`ManifestValidationService`／`GameRuntime` 取消透传、`LauncherDataRootMigration.CopyDirectory` 保留符号链接、`ProxySettingsService` 畸形代理 URL 降级、`GameSessionMonitor` 释放防重启轮询、`ShellRefreshCoordinator` 追踪全部在途 after-load 任务及 `ShellLifecycle` 一次性启动更新检查、`GameOperationJourney` 卸载预检忙态锁与确认前并发门禁、`SetupWizardViewModel` 落盘异常路由到 `IErrorHandlingService`、`ResourcePanelService` 显式 JSON `null` 分组容错、设置向导 Step 4/5 选项折行与协议复选框 `setting-checkbox` 样式、公告/向导/卸载文本 WCAG AA 对比度令牌对齐、三处水平 `StackPanel` 改 `Grid` 折行、简中/日文三处动态效果术语对齐、`UiStyleContractTests.Tokens` 补全 `Views/Styles/*.axaml` 扫描、`AssemblySplitContractTests` 修正 Core 负向工程名断言、`release.yml` `video-runtime-macos` 补齐 `env:`、`ShellSelfUpdateFlowTests` 更名并改用 `TestWait.UntilAsync`、`coverage.ps1` 棘轮收紧。

### 前次验证（2026-11-12）

- **完整验证（2026-11-12，Windows x64，SDK 10.0.403）**：第三批 Low 修复后运行 `pwsh ./verify.ps1`，退出码 0；本地化契约扫描通过；Debug／Release 构建均零警告、零错误；Unit 2866 项（2850 通过／16 项平台或原生运行库跳过／0 失败），Headless 600 项全部通过，Release 资源契约（`ResxResourceContractTests`）8 项全部通过。手写 C# 行覆盖率 87.59%（21801/24889）、分支覆盖率 92.66%（4180/4511），相对 0.8720／0.9240 棘轮基线的余量分别为 +0.39pp／+0.26pp；未降低阈值。验证引入的 `packages.lock.json` RID 段副作用已还原，仓库当前锁文件干净。
- **第一批修复范围**：关闭 16 项已登记发现并各带回归用例，未修改阈值或增加休眠——`AUD-UPD-001`（自更新包名净化）、`AUD-SET-001`（settings.json 结构容错与坏文件备份）、`AUD-ARCH-019`（启动续体跟踪与关闭令牌生命周期）、`AUD-PERF-010`（跨进程监听器非阻塞停止）、`AUD-PERF-011`（会话看护异步限时扫描）、`AUD-DL-001`（本地 IO 失败移出网络重试域）、`AUD-DL-002`（`200-after-Range` 进度归零）、`AUD-NET-001`（确定性失败不再重试）、`AUD-LOG-001`（日志轮转后重开）、`AUD-LOG-002`（日志 title 契约覆盖插值字符串）、`AUD-UI-004`（资源面板可取消）、`AUD-GAME-002`（快捷方式稳定名）、`AUD-LNX-002`（Unix 卷选择）、`AUD-CI-001`（CI 构建 installer）、`AUD-CI-002`（覆盖率棘轮对齐）、`AUD-RES-001`（以「2xx 即成功，dashboard 依赖 `response.ok`」的协议契约关闭）。
- **第二批修复范围（2026-11-12）**：关闭 3 项 Medium 并各带回归用例——`AUD-SET-003`（保存态以落盘成功为界，跟随效果失败只留诊断不误报保存失败）、`AUD-GAME-001`（新捕获等旧捕获释放录制文件再覆盖，超时或打不开时继续排空并记 Warn；取消旧捕获先交还所有权）、`AUD-UI-003`（相等分支取消在跑换面并按模型结算内容与壳层，换面在 `SwapToPanel` 前再次确认所有权）。
- **第三批修复范围（2026-11-12）**：关闭 6 项 Low 并各带回归用例，另 1 项测量后接受——`AUD-NET-002`（缓冲 JSON 加默认 2 分钟总读取预算、图片与资源面板设 30 秒、下载流保留无总上限；慢速滴流在总时限处转为可重试的 `HttpRequestException`）、`AUD-SEC-007`（IPv6 字面量限定为全局单播并排除 6to4／Teredo／文档段）、`AUD-SET-004`（跨设备复制先写 `.migrating` 半成品再原子改名，中断残片下次迁移清理重试，正常同卷移动不变）、`AUD-UI-005`（协议正文加载失败时同意门禁保持锁定并显示可诊断回退文本，正文恢复后正常解锁）、`AUD-ARCH-020`（数据根解析与崩溃快照存储构造纳入同一兜底，失败退化到临时根）、`AUD-CI-003`（SDK 版本以 `global.json` 为唯一来源并校验各工作流与 §12 表，libmpv 表行与 `native/libmpv/*.json` 清单交叉断言，故意改错任一复制点时契约测试失败）、`AUD-PERF-012`（真实清单实测后接受串行规划，见「已接受风险」）。
- **证据性质**：剩余 4 项发现来自 2026-11-11 的 13 个范围只读子代理审查与主代理逐条源码复核；性能类条目中，修复规划已在真实安装上实测并按 `AUD-PERF-012` 接受，其余性能结论未实测、按代码路径推断并已在各条目的「影响」中标注。签名／公证、真实网络下载、Linux／macOS 桌面运行与真实安装器升级均未覆盖；NuGet 漏洞／弃用状态与依赖锁校验未在 2026-11-12 重新查询。

### 前次验证（2026-11-10）

- **从头全量审计完整验证（2026-11-10，Windows x64，SDK 10.0.403）**：`pwsh ./verify.ps1` 退出码 0；本地化契约通过；Debug／Release 构建均零警告、零错误；Unit 2747 项（2731 通过／16 项平台或原生运行库跳过），Headless 585 项全部通过，Release 资源契约（`ResxResourceContractTests`）8 项全部通过。手写 C# 行覆盖率 87.45%（20984/23996）、分支覆盖率 92.51%（4040/4367），相对既有 ratchet 基线余量 +1.85pp／+0.71pp；未降低阈值或更换门槛。原始日志位于本地忽略目录 `.artifacts/audit-verify-2026-11-10.log`。
- **依赖与独立 helper（2026-11-10）**：对 solution 内项目的 `dotnet list package --vulnerable --include-transitive` 与 `--deprecated` 查询均无报告；中央版本清单为 Avalonia 12.1.6、单元 xUnit 4.0.3、Headless xUnit 3.2.2（见 `AUD-DEP-002`）。`verify.ps1` 按设计不构建 updater 可执行文件；单独 `dotnet build src/Cafe.Launcher.Updater -c Release` 零警告、零错误，发布链路由 `Build-Distribution.ps1` 发布并由 `Test-WindowsPublishOutput.ps1` 断言产物存在。
- **审计范围（2026-11-10）**：重读下载服务（重试域序、206 续传的 Content-Range 严格校验、CRC 失败删除与进度重置）、下载执行器（10 并发、≤8 校验、verified／witness 哈希复用、只读属性清除）、清单删除与续传检查点、运行中进程闸门（5 秒限时、超时拒绝／扫描异常放行）、游戏会话看护、图片缓存与发布说明图片加载、自更新服务与 trusted-downgrade 绑定、跨进程信号套接字、设置视图模型、完整 `release.yml` 及安装器／PKGBUILD。除既有 2 项待处理与 11 项已接受风险外未登记新发现；同时把 Headless 工程中过期的依赖版本说明更新到当前版本。
- **未覆盖（2026-11-10）**：视频生命周期只做了本机分钟级对照（见 `AUD-PERF-009` 与[视频实验记录](docs/research/video-background-prototype.md#2026-11-10-逐帧保留定位)），没有 ETW／D3D11 分配追踪、第二块显卡或小时级证明；未做真实网络大清单性能基准、真实安装器升级、Linux／macOS 桌面运行或架构迁移原型。Avalonia 构建期的 “Accelerate Community requires telemetry” 提示是无 Accelerate 许可证时的上游构建行为，CI 与运行期不受影响，不登记为缺陷。

### 前次验证（2026-11-02）

- **设计修复后完整验证（2026-11-02，Windows x64，SDK 10.0.403）**：`pwsh ./verify.ps1` 退出码 0；本地化契约通过，Debug／Release 构建均零警告、零错误；Unit 2574 项（2558 通过／16 项平台或原生运行库跳过），Headless 450 项全部通过，Release 资源契约 23 项全部通过。手写 C# 行覆盖率 86.77%（19557/22540）、分支覆盖率 92.02%（3518/3823），高于既有门槛；未降低阈值或更换依赖。
- **设计修复正式回归（2026-11-02）**：新增 18 个用例（2 个动态配色矩阵、14 个 Headless 行为用例、2 个黄金截图用例）。文字矩阵覆盖 8 变体 × 7 种子 × 双主题 × 双中性策略的静止／悬停／按下配对；实际模板验证下拉项内嵌焦点、设置导航文字、已打开弹窗的主题切换；资源来源控件覆盖四语言、双主题和 100%／150%／200% 文字，往返取焦不移动段、组边界或选择值。正式用例在修复前复现 2 个单元与 14 个行为失败，修复后全部通过；另有 176 项样式契约通过。新增 `choice-popup-fidelity-focus`／`choice-popup-fidelity-hover` 两张基线并目视检查，其余原有基线保留。设计规范和走查清单已同步；本地复现与完整验证日志位于 `.artifacts/design-audit-2026-11-02/`。
- **设计系统修复前完整验证（2026-11-02，Windows x64，SDK 10.0.403）**：原始实现上 `pwsh ./verify.ps1` 退出码 0；本地化契约通过，Debug／Release 构建均零警告、零错误；Unit 2572 项（2556 通过／16 项跳过），Headless 434 项全部通过，Release 资源契约 23 项全部通过。手写 C# 行覆盖率 86.74%（19538/22524）、分支覆盖率 92.04%（3516/3820）。这份修复前通过结果未检测出当时的设计缺口：当时的测试未覆盖相应动态选中态组合，现已补齐正式回归。
- **设计专项修复前复现与渲染（2026-11-02）**：临时 Headless 探针生成 224 组方案的 2016 个配对测量，并以原生控件的实际悬停／键盘取焦复核。矩阵、下拉悬停、下拉焦点、主窗口设置导航状态、资源面板几何共五类探针均在对应合规断言失败；未更改产品样式或黄金基线。原始测量、探针源码、日志和本次新捕获的 PNG 保留在本地忽略目录 `.artifacts/design-audit-2026-11-02/`，不另立审计台账。静态 token、共享控件和本地化的结论依赖既有契约及源码；对比度依据实际画刷色值计算，不以抗锯齿像素估算。查阅 Material 官方颜色角色说明、W3C 文字／非文字／焦点规范与 [Avalonia 属性优先级](https://docs.avaloniaui.net/docs/properties/value-precedence)。
- **设计专项范围限制（2026-11-02）**：本次使用 Windows Headless＋Skia 渲染受控状态，未操作真实网络或用户配置；截图不是原生桌面窗口／屏幕阅读器验收。未重做真实多屏 DPI、系统文字大小、任意壁纸对比度、动效观感、系统高对比度或 macOS／Linux 桌面走查；独立 Fluent 崩溃窗口仅随现有契约与 Headless 套件复验，未另作 Fluent 专项评审。高对比度仍为已接受风险 `AUD-UI-001`；项目自定 40 DIP／8 DIP 几何与既有例外不因通用 Material 示例而判为缺陷。

### 前次验证（2026-11-01）

- **完整验证（2026-11-01，Windows x64，SDK 10.0.401）**：`pwsh ./verify.ps1` 退出码 0。本地化契约通过；Debug／Release 构建均为零警告、零错误；Unit 2505 项（2489 通过／16 项平台或原生运行库跳过），Headless 340 项全部通过，Release 资源契约 23 项全部通过。手写 C# 行覆盖率 86.44%（19235/22252）、分支覆盖率 91.83%（3438/3744），高于原有脚本基线。本次未修改 updater，无需重新验证独立 helper；未升级依赖或降低门槛。
- **追加回归（2026-11-01）**：Toast 立即过期分支在旧断言下确定失败，改为发出事件断言后，两种计时分支均通过；视频静态切换回归在旧分离逻辑下失败，复用逻辑下通过。公开面与纯 Core 登记契约 14 项通过。视频原生／GPU 实验结果见 `AUD-PERF-009`，不包含在 Headless 全绿的结论内。两次原生窗口截图均超时，未获得像素层面的回退验收。
- **定向修复回归（2026-11-01，Windows）**：修复前手动安装／修复／续传的三条关闭等待测试，以及壁纸构造订阅测试在目标断言失败。修复后关闭等待三项通过，`GameOperationJourneyTests` 37 项、`BackgroundViewModelTests` 32 项、`LauncherPresentationSessionTests` 11 项、`BackgroundViewModelHeadlessTests` 9 项通过，覆盖取消后延迟收尾、暂停、用户先停止再退出、Toast 重试、后续刷新及真实 DI／窗口解码。完整验证首轮被既有 `.artifacts/commit-split` 临时快照的断链误报中止；链接检查补上与 `.gitignore` 一致的 `.artifacts/` 排除后，专项 1 项通过。未删除或移动该临时快照。

### 更早验证记录

| 日期 | 范围 | 结论与证据 |
| --- | --- | --- |
| 2026-10-31 | 完整验证（Windows x64，SDK 10.0.401） | `pwsh ./verify.ps1` 退出码 0。本地化契约、Debug／Release 构建通过且零警告、零错误；Unit 2526 项（2512 通过／14 项平台跳过），Headless 337 项全部通过，Release 资源契约 23 项全部通过；手写 C# 行覆盖率 86.82%（19534/22500）、分支覆盖率 92.86%（3501/3770）。 |
| 2026-10-31 | 独立检查 | `dotnet build src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj -c Release` 零警告、零错误；`dotnet list Cafe.Launcher.slnx package --vulnerable --include-transitive --no-restore` 查询七个项目，当前配置源未报告已知漏洞；临时探针移出后，`test.ps1 -Suite Unit -FilterClass '*DocumentationLinkContractTests'` 1 项通过。构建与测试引入的锁文件副作用已还原至当时状态。 |
| 2026-10-31 | 定向探针 | 完整基线验证后临时增加两项 xUnit 探针，经 `test.ps1 -Suite Unit -FilterMethod '*AuditProbe*'` 运行，两项均在各自目标断言失败；诊断代码副本与输出只留在本地被忽略的 `artifacts/`。本次正式回归与生产修复已替代这些临时探针。 |
| 2026-10-20 | 修复回归 | 设置写入覆盖三种入口交错、等待取消、落盘后取消、持久化失败后重试，以及 UI／后台调用交错下的 UI 线程通知。扫描覆盖 Windows 快照与 Linux proc 根整体失败传播、逐进程失效容忍、经真实扫描适配层的监控保留未知／恢复退出、闸门继续放行及存活宿主优先。新增用例在修复前复现丢 UID、错误退出和扫描异常被吞，修复后单元套件 2435 项通过（2421 通过／14 跳过），Headless 设置线程专项 5 项通过。Core-only 偏好保留原问题，未改动对应组合根。 |
| 2026-10-20 | 完整复验（Windows） | 完整 `pwsh ./verify.ps1` 通过。本地化契约通过；Debug/Release 构建均为 0 警告、0 错误；单元测试 2435 项（2421 通过／14 项平台跳过），Headless 239 项全部通过，Release 资源契约 23 项全部通过。手写代码行覆盖率 86.63%（18766/21663）、分支覆盖率 92.62%（3328/3593），高于基线 0.8560／0.9180。Linux 扫描错误由临时 proc 目录夹具在 Windows 上覆盖，未重跑 Linux 实机流程；其余平台边界如下。 |

### 平台与打包边界

- **Windows 安装器**：真实 ISCC 编译已在装有 Inno Setup 7 的本机通过，产物 `Cafe.Launcher_setup.exe` 生成。安装器的**运行时**升级行为（`[InstallDelete]`、`skipifnotsilent`）仍无干净环境复现，结论来自 Inno 语义与 issue #23 的现场证据。
- **Linux 打包**：`.deb` 实构建并解包校验，Arch 完成 `makepkg` 全量构建与 `namcap` 无 Error；RPM 只做规格静态校验，真实依赖安装依赖发布 CI 的 Fedora 容器步骤。所有 Linux 包未在真实桌面做 GUI 启动与软件中心展示验证，openSUSE 未覆盖。
- **平台路径**：触屏标题栏拖动没有实机验证（Headless 的 `BeginMoveDrag` 是空实现）；日志轮转没有跑满真实 5 MB，结论来自 Serilog 源码语义与构造用例；Linux/Proton 真实运行和 Windows 自更新启动握手没有实机实验，便携换位恢复路径由真实目录集成测试覆盖。

### 未覆盖范围

本次未做真实网络／大清单性能基准、ETW／GPU 分配分析、长时间压力测试、真实安装升级和多平台桌面运行；未执行架构迁移原型。视频生命周期在本机真实 GPU 上做分钟级对照并采集托管堆，但不是长时或多设备证明。窗口缩放由 Windows Headless 驱动，未做真实多显示器 DPI 切换。接受风险中的历史性能数字未重新测量。2026-10-20 至 2026-11-02 的记录仅解释既有证据，不视为本次复验；最近一次完整验证为 2026-11-12（`43f4a05a` 加本轮三项修复的未提交改动），2026-11-11 只做只读审查、未复跑构建与测试。

## 维护规则

1. 新发现必须包含稳定 ID、证据、影响、严重度、置信度、处置和可验证的完成条件。
2. 同一根因沿用原 ID；不同根因使用新 ID。
3. 修复或接受后直接更新本文件：已解决项从正文移除，接受项移入「已接受风险」。Git 历史承担历史记录。
4. 只登记已验证且值得行动或明确接受的问题；候选想法、执行流水和纯风格建议不进入本文件。
5. 每次审计同时刷新顶部日期、基线、计数、优先级和验证边界，确保整份文件描述同一个当前状态。
