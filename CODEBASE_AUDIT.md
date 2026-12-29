# 项目审计状态

`CODEBASE_AUDIT.md` 是审计发现、接受风险和待办优先级的唯一事实源。只维护当前仍有决策价值的内容；已解决事项与历史轮次流水保留在 Git 历史中，不另建台账或候选清单。

> **治理状态**：暂停周期性全仓审计与延后重构循环，回归产品功能与真实缺陷修复。仅在引入新的安全/可靠性风险、或现有风险满足重开/关闭条件时按需更新本文件。

## 当前结论

| 项 | 当前值 |
| --- | --- |
| 更新日期 | 2026-12-29 |
| 项目画像 | .NET 10 / Avalonia 12 桌面游戏启动器，含独立自更新 helper；Windows 为支持平台，Linux 为实验性 |
| 当前状态 | 无未决工程缺陷；架构分层、关闭收尾、下载校验、自更新信任锚与供应链钉住均保持 |
| 开放发现 | 1 项（Medium：`AUD-PKG-002`，Windows 安装包签名产品决策） |
| 已接受风险 | 14 项（1 项 Medium、13 项 Low） |

## 开放发现

### AUD-PKG-002 — Windows 发布物未签名

- 严重度：Medium；状态：`open`；处置：Product Decision。
- 证据：`installer/windows/Cafe.Launcher.iss` 无 `SignTool` 配置；`.github/workflows/{build,release}.yml` 无 Authenticode 签名步骤。仓库 README、`TERMS.md` 与配套文档站已说明未签名状态及 SmartScreen / 智能应用控制提示。
- 影响与边界：Windows 首次安装会触发 SmartScreen，不影响已安装用户运行；签名涉及证书与发布密钥成本，属于产品决策。
- 完成条件：若决定正式签名，接入 Authenticode 并在 CI 验证；若长期不签名，登记为已接受风险并保持用户提示同步。

## 已接受风险

| ID | 当前取舍 | 重开条件 |
| --- | --- | --- |
| `AUD-PERF-009` | 接受视频背景连续播放时的上游渲染栈逐帧私有内存增长，用产品行为限制暴露：窗口失焦、隐藏或最小化即暂停播放。实测证据见[视频实验记录](docs/research/video-background-prototype.md#2026-11-10-逐帧保留定位)。 | 上游（mpv / ANGLE / 驱动）修复后复测、收到长时会话内存或崩溃报告、或更换渲染集成方案。 |
| `AUD-DEP-002` | 单元测试使用中央 `xunit.v3.mtp-v2`（4.0.4），Headless 因 `Avalonia.Headless.XUnit` 12.2.2 扩展 API 签名不兼容 xUnit 4，经 `VersionOverride` 保留 3.2.2；两套均通过显式 `Microsoft.Testing.Platform.MSBuild` 统一在 MTP 2.5.3（见 `PROJECT_CONVENTIONS.md` §12）。 | `Avalonia.Headless.XUnit` 支持 xUnit 4 扩展 API 并通过 Headless 套件验证后升级。 |
| `AUD-ARCH-007` | 系统代理指纹变化释放旧 handler 时，在途下载批次最多失败一轮，下一轮新租约自动恢复。 | 出现不可恢复下载失败，或重试无法切换到新 handler。 |
| `AUD-PERF-001` | 实际更新时对客户端做 CRC64 自愈校验（约 1 GiB 冷读数秒），保留内容自愈价值更高。 | 受管理客户端接近 10 GiB。 |
| `AUD-PERF-012` | 修复规划保持串行全清单 CRC64（约 1 GiB 冷扫描约 4 秒），安装阶段仍按 CPU 数并行。 | 受管清单接近 10 GiB，或慢速存储上规划超过约 30 秒。 |
| `AUD-PERF-004` | 横幅每轮重解码开销远低于网络成本，不引入额外位图缓存复杂度。 | 横幅数量或尺寸使单轮解码接近 100 ms。 |
| `AUD-SEC-001` | URL 校验与实际拨号间存在 DNS 重绑定窗口；风险受 GET-only、80/443 端口与响应不回传约束。 | 增加非 GET、敏感内网动作，或把响应内容返回给不可信调用方。 |
| `AUD-SEC-002` | 上游协议要求资源面板 UID 位于 HTTPS 查询串；应用日志剥离查询串，但代理与服务端日志仍可见。 | 上游支持请求体传输，或 UID 敏感级别提高。 |
| `AUD-SEC-004` | System 代理模式向 WinINet 配置的代理发送当前用户默认凭据（同用户信任边界内兼容取舍）。 | 支持低信任来源代理配置，或不再要求默认凭据。 |
| `AUD-SEC-006` | 直连路径容忍 CGNAT/Fake-IP 段以兼容 Clash/mihomo 与部分 CDN；请求仍限 GET、80/443 并剥离跨主机凭据。 | 能可靠识别代理接管而不影响 Fake-IP 用户，或请求能力扩大。 |
| `AUD-SEC-008` | 高级设置「允许本机或内网地址」（默认关闭）可显式放宽 DNS 解析公网校验以兼容 hosts 型加速器；scheme、userinfo、端口、`localhost` 与字面地址仍拒绝（ADR-060）。 | 出现无需用户开启的自动放宽，或请求能力扩大。 |
| `AUD-PKG-001` | Linux 安装包按「随 GitHub Release 分发的上游 vendor 包」定位（RPM 安装在 `/opt`），不宣称满足发行版官方仓库收录规范。 | 计划提交官方仓库（OBS/COPR/AUR 正式收录）时重审。 |
| `AUD-LNX-001` | Unix 单实例锁套接字留在 `$XDG_DATA_HOME/cafe-launcher` 而非 `$XDG_RUNTIME_DIR`（ADR-034、ADR-049）。 | `$XDG_RUNTIME_DIR` 成为硬性要求，或单实例协议重做。 |
| `AUD-UI-001` | 不提供 Windows 高对比度（`ThemeVariant.HighContrast`）变体，仅支持 Light/Dark（见 `docs/design/design-system-spec.md` §5）。 | 系统高对比度列为硬性无障碍目标，或收到相关缺陷报告。 |

## 未自动化覆盖的验证边界

- **安装器与打包**：Windows Inno Setup 覆盖升级运行时行为、Linux 各安装包在真实桌面的 GUI 启动（含 openSUSE）未自动化实测。
- **运行环境**：真实网络/大清单性能基准、长时压力测试、触屏标题栏拖动、真实多显示器 DPI 切换及 Linux 真实桌面实机运行。视频背景短时复测不构成长时或多设备内存有界证明。

## 维护规则

1. 不再例行开展周期性全仓审计；仅在引入新风险或既有项状态变化时更新本文件。
2. 新发现须写明稳定 ID、证据、影响、严重度与完成条件；已解决项直接移出正文（由 Git 历史保存）。
