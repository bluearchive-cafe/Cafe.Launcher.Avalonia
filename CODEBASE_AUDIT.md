# 项目审计台账

`CODEBASE_AUDIT.md` 是当前审计发现、已接受风险与验证边界的唯一事实源。仅保留当前仍有决策价值的条目；已关闭事项与历史轮次记录留存于 Git 历史。

> **治理状态**：已停止周期性全仓审计与延后重构循环，专注产品功能与真实缺陷修复；仅在引入新安全/可靠性风险或既有项满足重开/关闭条件时更新本台账。

## 当前摘要

| 项目 | 状态 |
| --- | --- |
| 更新日期 | 2026-12-29 |
| 项目画像 | .NET 10 / Avalonia 12 桌面启动器（含独立自更新助手）；Windows x64 正式支持，Linux x64 实验性 |
| 整体状态 | 无未决工程缺陷；程序集分层、停机排空、下载校验、自更新信任锚与供应链锁定均受测试守护 |
| 开放发现 | 1 项（Medium：`AUD-PKG-002`，Windows 发布物代码签名产品决策） |
| 已接受风险 | 14 项（1 项 Medium、13 项 Low） |

## 开放发现

### AUD-PKG-002 — Windows 发布物未附带 Authenticode 代码签名

- **严重度**：Medium · **状态**：`open` · **处置**：Product Decision
- **现状证据**：`installer/windows/Cafe.Launcher.iss` 未配置 `SignTool`，`.github/workflows/{build,release}.yml` 无 Authenticode 签名步骤。README、`TERMS.md` 与文档站均已提示 SmartScreen / 智能应用控制风险与 `SHA256SUMS` 校验方式。
- **影响边界**：首次安装可能触发 SmartScreen 或智能应用控制拦截；涉及证书采购与发布密钥托管成本。
- **关闭条件**：接入 Authenticode 并在 CI 验证；或明确长期不签名、转为已接受风险并保持用户提示同步。

## 已接受风险

| ID | 当前取舍 | 重开条件 |
| --- | --- | --- |
| `AUD-PERF-009` | 接受视频背景连续播放时上游渲染栈逐帧私有内存增长，由窗口失焦/隐藏/最小化自动暂停限制暴露（证据见[视频背景研究记录](docs/research/video-background-prototype.md#2026-11-10-逐帧保留定位)）。 | 上游（mpv / ANGLE / 驱动）修复后复测、出现长时内存/崩溃报告或更换渲染方案。 |
| `AUD-DEP-002` | Unit 使用中央 `xunit.v3.mtp-v2`（4.0.4），Headless 因 `Avalonia.Headless.XUnit` 12.2.2 扩展 API 兼容性通过 `VersionOverride` 保留 3.2.2；两套统一经显式 `Microsoft.Testing.Platform.MSBuild` 对齐 MTP 2.5.3。 | `Avalonia.Headless.XUnit` 支持 xUnit 4 且 Headless 全套通过。 |
| `AUD-ARCH-007` | 系统代理指纹变更释放旧 handler 时，在途下载批次最多失败一轮，下轮新租约自动恢复。 | 出现不可恢复下载失败或重试无法切到新 handler。 |
| `AUD-PERF-001` | 实际更新执行客户端 CRC64 自愈校验（约 1 GiB 冷读数秒），优先保证内容一致性。 | 受管客户端体积接近 10 GiB。 |
| `AUD-PERF-012` | 修复规划保持串行全清单 CRC64（约 1 GiB 冷扫约 4 秒），安装期保持按 CPU 数并行。 | 受管清单接近 10 GiB，或慢速磁盘规划超过约 30 秒。 |
| `AUD-PERF-004` | 横幅每轮重解码成本远低于网络成本，不引入额外位图缓存复杂度。 | 横幅数量或尺寸使单轮解码逼近 100 ms。 |
| `AUD-SEC-001` | URL 校验与实际拨号间存在 DNS 重绑定窗口；风险受 GET-only、80/443 端口与响应不回传约束。 | 新增非 GET 请求、敏感内网操作或向不可信调用方回传响应。 |
| `AUD-SEC-002` | 上游协议要求资源面板 UID 位于 HTTPS 查询串；本地日志已剥离查询串，但代理与服务端日志仍可见。 | 上游支持请求体传输或 UID 敏感级别提升。 |
| `AUD-SEC-004` | System 代理模式向 WinINet 配置的代理发送当前用户默认凭据（同用户信任边界内兼容取舍）。 | 需支持低信任代理来源或不再需要默认凭据。 |
| `AUD-SEC-006` | 直连路径容忍 CGNAT / Fake-IP 段以兼容 Clash/mihomo 与部分 CDN；仍限 GET、80/443 且剥离跨主机凭据。 | 具备不伤及 Fake-IP 用户的可靠代理接管识别，或请求能力扩大。 |
| `AUD-SEC-008` | 高级设置「允许本机或内网地址」（默认关闭）允许用户显式跳过 DNS 公网校验以兼容 hosts 加速器；其余地址约束保留（[ADR-060](docs/design/adr/ADR-060-高级设置可显式允许本机与内网地址.md)）。 | 出现静默自动放宽或请求能力扩大。 |
| `AUD-PKG-001` | Linux 安装包定位为随 GitHub Release 分发的上游 vendor 包（RPM 安装于 `/opt`），不宣称符合发行版官方仓库收录规范。 | 计划提交官方仓库（OBS / COPR / AUR）时重审。 |
| `AUD-LNX-001` | Unix 单实例锁套接字位于 `$XDG_DATA_HOME/cafe-launcher` 而非 `$XDG_RUNTIME_DIR`（[ADR-034](docs/design/adr/ADR-034-Unix单实例所有权用数据根内锁套接字判定.md)、[ADR-049](docs/design/adr/ADR-049-Linux保留单一数据根并统一小写目录名.md)）。 | `$XDG_RUNTIME_DIR` 成为硬性要求或重做单实例协议。 |
| `AUD-UI-001` | 不提供 Windows 高对比度（`ThemeVariant.HighContrast`）变体，仅维护 Light / Dark 与 AA 对比度契约（[设计规范 §5](docs/design/design-system-spec.md#5-主题与壁纸)）。 | 高对比度列为硬性无障碍目标或收到相关缺陷报告。 |

## 未自动化覆盖的验证边界

- **安装器与分发**：Windows Inno Setup 覆盖升级实机流程、Linux 各格式包在真实桌面（含 openSUSE）的 GUI 启动尚未自动化。
- **真实运行环境**：真实公网/大清单吞吐基准、长时稳定性压测、触屏标题栏拖动、多屏 DPI 实时切换及 Linux 真实桌面实机验证；视频背景短时复测不构成长时或多显卡内存有界证明。

## 维护规则

1. 仅在引入新风险或既有项满足重开/关闭条件时更新本文件；纯文案润色不构成新的审计结论。
2. 新发现须写明稳定 ID、证据、影响、严重度与关闭条件；已关闭项移出正文，由 Git 历史留档。
