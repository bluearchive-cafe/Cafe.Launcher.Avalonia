# 项目审计状态

`CODEBASE_AUDIT.md` 是审计发现、接受风险和待办优先级的唯一事实源。只维护当前仍有决策价值的内容；已解决事项与历史轮次流水从正文移除，由 Git 历史保存，不另建台账、快照或候选清单。

## 当前结论

| 项 | 当前值 |
| --- | --- |
| 审计日期 | 2026-12-29（全面 Code Review 复核 + P0/P1 工程项、延后重构与发布链路修复 + 全量验证） |
| 审计基线 | `27791a0` + 本轮延后重构工作区 |
| 审查范围 | 架构边界与宿主 DI／IPC／崩溃报告／自更新器；Core 网络/下载/运行时/活动存储/安全；UI Shell/游戏操作/视频/报告面板/设置/向导/资源面板/诊断/控件；XAML/设计系统/本地化；PowerShell 脚本/MSBuild/CI/打包；测试套件与配套文档 |
| 项目画像 | .NET 10 / Avalonia 12 桌面游戏启动器，含独立自更新 helper；Windows 为支持平台，macOS/Linux 构建为实验性 |
| 健康度 | 未遗留新的 Critical／High／Medium／Low 工程缺陷（`AUD-UI-002`、`AUD-TEST-015`、`AUD-TEST-016` 及 5 项延后重构均已完成并由测试与契约守卫）。既有分层、关闭契约、两段式刷新租约、进程句柄释放、下载续传与 CRC64 校验、活动存储与便携偏好 Core 归位、脚本公共引导与供应链钉住均保持；2026-12-29 完整验证通过（Unit 3383 项中 3362 通过／21 跳过、Headless 564、Release 资源契约 8；手写行覆盖率 90.06%、分支下限 83.69%，高于棘轮 0.8880／0.8235） |
| 当前待处理 | 1 项（Medium：`AUD-PKG-002`） |
| 已接受风险 | 14 项（1 项 Medium、13 项 Low） |
| 当前优先级 | 剩余唯一开放项为 `AUD-PKG-002`（发布物签名/公证产品决策）。视频逐帧内存保留按 `AUD-PERF-009` 接受边界执行；修复规划耗时按 `AUD-PERF-012` 实测边界接受 |

## 开放发现

### AUD-PKG-002 — 发布物未签名、macOS 未公证

- 严重度：Medium；置信度：高（缺失证据）；状态：`open`；处置：Product Decision。
- 证据：`installer/windows/Cafe.Launcher.iss` 无 `SignTool` 配置；`.github/workflows/{build,release}.yml` 无 Authenticode、`codesign` 或 `notarytool` 步骤。已在仓库 README／TERMS 与配套文档站安装、FAQ 页面声明未签名状态、SmartScreen／智能应用控制的预期提示及用户自担风险的绕过说明；签名决策本身仍未落地。
- 影响与边界：Windows 每次安装触发 SmartScreen，macOS 未公证应用会被 Gatekeeper 阻断，用户需绕过系统提示；不影响已安装用户的运行。签名需要证书与发布密钥，属于产品与成本决策。
- 建议：若承诺正式分发，接入 Authenticode 与 Developer ID／公证并在 CI 验证签名；若暂不签名，登记为已接受风险，并保持用户文档对系统提示的说明与发行策略同步。
- 完成条件：要么 CI 验证签名／公证产物，要么接受风险条款与用户提示同步完成。

## 已接受风险

| ID | 当前取舍 | 重开条件 |
| --- | --- | --- |
| `AUD-PERF-009` | 接受为上游渲染栈问题，并用产品行为限制暴露：窗口失焦即暂停视频背景（与隐藏／最小化并列），未采用 `gpu-dumb-mode`。实测（2026-11-10，1080p60 片段，1300×754，GTX 1050 Ti／32.0.15.8157，ANGLE 2.1.1 D3D11）：连续播放私有内存约 0.8 MB/s 线性增长、7 分钟无平台期，增长与 libmpv 执行的 GL pass 数同量级；视频控件存活期间保留窗口级 `BitmapCache`（关窗分离控件时恢复）；32 MB 门槛用于短窗口释放／重建回归与拥有资源归零，不再解释为长时内存有界；证据见[视频实验记录](docs/research/video-background-prototype.md#2026-11-10-逐帧保留定位)。 | 上游修复（mpv 的 GL pass 执行、ANGLE D3D11 后端或显卡驱动）后复测；收到长时会话内存占用或崩溃报告；需要重新宣称长时内存有界时；或更换渲染集成方案（如软件渲染 API 或原生 D3D11 交换链）。 |
| `AUD-DEP-002` | 单元测试使用中央 `xunit.v3.mtp-v2`（4.0.4），Headless 经 `VersionOverride` 保留 3.2.2：`Avalonia.Headless.XUnit`（12.2.2）使用 xUnit 3.2.2 扩展 API，而 xUnit 4 的 `TestIntrospectionHelper.GetTestCaseDetails` 签名有破坏性变更（2026-11-01 实测抛出 `MissingMethodException`，2026-12-25 对照 12.2.2 tag 源码复核签名仍不兼容）。两套均经显式 `Microsoft.Testing.Platform.MSBuild` 统一在 MTP 2.5.3。详见 `PROJECT_CONVENTIONS.md` §12 与[MTP 迁移记录](docs/research/mtp-migration.md)。 | `Avalonia.Headless.XUnit` 发布支持 xUnit 4 扩展 API 的版本并通过 Headless 套件验证后，升级 Headless 并把并行化声明迁到 `[assembly: Parallelization(...)]`。 |
| `AUD-ARCH-007` | 系统代理指纹变化会释放旧 handler，使在途下载批次最多失败一轮；下一轮新租约可恢复。引用计数方案并发复杂度更高。 | 出现不可恢复下载失败，或重试无法切换到新 handler。 |
| `AUD-PERF-001` | 实际更新对约 1.09 GiB 客户端做 CRC64 自愈校验：冷读约 5.9 秒、热读约 0.9 秒；只在真实更新发生，保留内容自愈价值更高。 | 受管理客户端接近 10 GiB，按现有系数冷读将接近 54 秒。 |
| `AUD-PERF-012` | 修复规划的串行全清单 CRC64 接受为当前规模下的合理成本，不并行化。2026-11-12 真实安装实测（i5-10400F、SATA SSD、157 文件 / 1.09 GiB）：冷扫描 4.32 秒、热扫描 3.25 秒、`ManifestDiffCalculator.CheckHashAsync` 3.55 秒，100 ms 门控下已有 36 次进度回调；安装阶段仍按 CPU 数并行。 | 受管清单接近 10 GiB（冷读约 42 秒），或在慢速存储上实测规划超过约 30 秒，或规划阶段失去百分比回调。 |
| `AUD-PERF-004` | 五张 460×220 横幅每轮重解码约 10 ms 后台 CPU，显著低于同路径网络成本；位图缓存会增加所有权与失效复杂度。 | 横幅数量或尺寸使单轮解码接近 100 ms，或刷新路径其他成本降至同量级。 |
| `AUD-SEC-001` | URL 校验与实际拨号间仍有 DNS 重绑定窗口；风险受 GET-only、80/443 端口和响应不回传约束。 | 增加非 GET、敏感内网动作，或把响应内容返回给不可信调用方。 |
| `AUD-SEC-002` | 上游协议要求资源面板 UID 位于 HTTPS 查询串；应用日志会剥离查询串，但代理和服务端访问日志仍可见。 | 上游支持请求体传输，或 UID 的敏感级别提高。 |
| `AUD-SEC-004` | System 代理模式向 WinINet 配置的代理发送当前用户默认凭据；这是同用户信任边界内的兼容性取舍。 | 支持来自更低信任来源的代理配置，或默认凭据不再是产品要求。 |
| `AUD-SEC-006` | 直接路径容忍 CGNAT/Fake-IP 地址段以兼容 Clash/mihomo 与部分 CDN；请求仍限 GET、80/443，并剥离跨主机重定向凭据。 | 能可靠识别代理接管而不影响双栈/Fake-IP 用户，或请求能力扩大。 |
| `AUD-SEC-008` | 高级设置「允许本机或内网地址」（默认关闭）可显式放宽「DNS 解析结果必须是公网」这一条，供 hosts 型加速器使用；scheme、userinfo、端口、`localhost` 名字与字面地址仍拒绝，请求仍限 GET 与 80/443（ADR-060）。开启期间可访问本机/内网的 80/443 服务，属用户显式接受的放宽。 | 出现无需用户开启的自动放宽；请求能力扩大；或能可靠识别加速器接管而无需放宽校验。 |
| `AUD-PKG-001` | Linux 三格式按「随 GitHub Release 分发的上游 vendor 包」定位：RPM 安装在 `/opt`、无 `Source`、关闭 `%__os_install_post`；满足可安装、依赖可解析、元数据可校验，不宣称满足 Fedora/openSUSE/Debian 官方仓库收录规范。 | 计划提交任一官方仓库（含 OBS/COPR/AUR 正式收录）时，按该仓库规范重审。 |
| `AUD-LNX-001` | Unix 单实例锁套接字仍放在 `$XDG_DATA_HOME/cafe-launcher`，没有迁到 `$XDG_RUNTIME_DIR`（ADR-034、ADR-049）。运行期文件因此留在持久数据根；内核原子锁与跨进程转发语义不变。 | `$XDG_RUNTIME_DIR` 成为运行时信号的硬性要求，或单实例/转发协议本身需要重做。 |
| `AUD-UI-001` | 不提供 Windows 高对比度（`ThemeVariant.HighContrast`）变体：主题解析只在 Light/Dark 间切换。常规可读性由 AA token 契约（`DesignTokenContrastTests`）与设计走查承担；高对比度专项对比度不作承诺。见 `docs/design/design-system-spec.md` §5。 | 无障碍要求把系统高对比度列为硬性目标，或收到该模式下的可读性缺陷报告。 |

## 已验证的工程状态

### 架构分层与公开面

- **单向依赖与纯净 Core**：宿主 → UI → Core → Updater.Core（ADR-042）；Core 仅引用 DI 与 Serilog，不引用 Avalonia。Core 与 UI 顶层 public 类型均受显式声明集测试守护，未开放生产 `InternalsVisibleTo`；本轮将 23 个无外部消费者依赖的 Core 实现/辅助类型收回 `internal`（`IDownloadTransport` 与 `IDownloadTransportSource` 因公开测试替身实现暂保留 public）。
- **后端能力归位 Core**：Core 提供 HTTP／协议、远程清单读取、下载引擎与检查点、安装状态、游戏启动与校验、卸载、桌面快捷方式、游戏运行器、活动持久化（`IActivityStore`）与便携偏好校验（`PortablePreferences`）及自更新（ADR-064）；UI 的 `IGameOperationExecutor` 将核心执行委托给 Core，UI 仅负责旅程编排、本地化呈现与窗口动作（保留 ADR-021 后端接缝与 ADR-022 会话封装）。
- **已保存设置快照归属 Core**：`LauncherSettingsService` 持有权威内存快照并支持冷启动串行水合，网络偏好按使用时机直读 Core 快照；`SavedSettingsWriter` 通过可选 `ISavedSettingsObserver` 在事务锁内同步表现层编辑器（ADR-063）。
- **垂直功能与样式边界**：`Features/` 垂直组织，非 Shell 功能间不互引具体类型，根 `ViewModels/` 的窗口级契约作为声明例外（`PROJECT_CONVENTIONS.md` §2.3）。覆盖层特性样式已拆分到 `Views/Styles/*.axaml`（含 `Uninstall.axaml`），10 组手写分段按钮统一收敛为 `Controls/SegmentedGroup`。

### 生命周期、数据与安全

- **关闭与并发**：`LauncherPresentationSession` 跟踪启动续体（关闭等待 3 秒预算）；游戏操作旅程以在途计数保护手动安装、修复、续传与 Toast 重试的完整收尾，卸载期间阻止关闭；跨进程监听器非阻塞停止，进程扫描复用 5 秒限时 `BoundedProcessScan`。
- **持久化与自更新**：所有平台保留单一数据根（ADR-049）；`settings.json` 具备结构容错与损坏备份（`settings.json.bak`）。下载重试按网络/本地 IO 语义分离，支持 `expectedSize` 写盘上限、`200-after-Range` 归零重算与确定性失败免重试。自更新按同 release `SHA256SUMS` 校验，下载文件名净化并校验目录包含，便携版保留回滚备份。
- **供应链**：GitHub Actions 第三方 action 钉住完整 SHA，默认权限 `contents: read`；NuGet 使用中央版本、锁文件、`RestoreLockedMode` 与 `NuGetAuditMode=all`。

### 性能与演进备忘

1. **保留既有性能保护**：`LauncherStatusSnapshotService` 将远程读取拆为关键阶段（`game/config`、`cdn/config` + 本地安装状态，首屏交互只等这一阶段）与补充阶段（`base/config`、`operations/resource`、`social/media/resource`、`installation/config` 后台并行补齐，两轮各自 30 秒预算，新一轮刷新与停机取消旧补充任务并排空）；下载并发上限 10（`DownloadExecutor` 以固定上限的 `Parallel.ForEachAsync` worker 执行，不再为整张清单创建热任务与信号量排队，单文件失败收集后统一抛出以保留尽力下完语义）、安装校验按 CPU 数钳制到 1–8；`Crc64Service` 使用池化缓冲与 slicing-by-8，并复用下载/规划阶段已验证哈希。
2. **单游戏边界**：`YostarGameProfile` / `LauncherProductProfile` 支持换游戏构建，但当前全单例 DI、单一 `GamePath` 与单一检查点表达「单游戏、单会话」，无多游戏并行需求时保持现状。

## 验证边界

### 最近完整验证（2026-12-29）

- **环境与基线**：Windows x64，.NET SDK 10.0.404，基于 `27791a0` 的 5 项延后重构工作区。
- **结果**：`pwsh ./verify.ps1` 退出码 0；本地化契约扫描通过；Debug（含 Updater）／Release（`win-x64` RID）构建均零警告、零错误；Unit 3383 项（3362 通过／21 项平台或权限跳过／0 失败），Headless 564 项全部通过，Release 资源契约（`ResxResourceContractTests`）8 项全部通过。
- **覆盖率**：手写 C# 行覆盖率 90.06%（26019/28890）、分支覆盖率下限 83.69%（9095/10868），高于棘轮 0.8880／0.8235（余量 +1.26pp／+1.34pp）。
- **独立更新助手**：`Cafe.Launcher.Updater` Debug 与 Windows x64 Release NativeAOT 构建均零警告、零错误，Release 产物 `--help` 冒烟通过。

### 平台、打包与未覆盖范围

- **Windows 安装器**：本机 Inno Setup 7 已验证编译产物 `Cafe.Launcher_setup.exe`；安装器的运行时覆盖升级行为（`[InstallDelete]`、`skipifnotsilent`）未在干净环境实测。
- **Linux 打包**：`.deb` 已实构建并解包校验，Arch 完成 `makepkg` 与 `namcap` 无 Error；RPM 依赖安装由发布 CI 的 Fedora 容器步骤覆盖；各 Linux 包未在真实桌面做 GUI 启动验证，openSUSE 未覆盖。
- **未覆盖场景**：真实网络／大清单性能基准、ETW／GPU 分配分析、长时压力测试、触屏标题栏拖动、真实多显示器 DPI 切换、真实安装器升级握手、Linux/macOS 桌面运行与实机符号链接迁移。视频背景仅在本机真实 GPU 做过分钟级对照，不构成长时或多设备内存有界证明。

## 维护规则

1. 新发现必须包含稳定 ID、证据、影响、严重度、置信度、处置和可验证的完成条件。
2. 同一根因沿用原 ID；不同根因使用新 ID。
3. 修复或接受后直接更新本文件：已解决项与过期历史轮次从正文移除，接受项移入「已接受风险」。Git 历史承担历史记录。
4. 只登记已验证且值得行动或明确接受的问题；候选想法、执行流水和纯风格建议不进入本文件。
5. 每次审计同时刷新顶部日期、基线、计数、优先级和验证边界，确保整份文件描述同一个当前状态。
