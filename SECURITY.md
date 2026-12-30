# 安全策略（Security Policy）

## 支持的版本范围

本项目当前处于 `main` 分支（v2）活跃开发阶段。安全修复仅针对以下版本提供：

| 版本分支 | 安全支持状态 |
| --- | --- |
| `main`（v2 最新版） | 支持 |
| `legacy/v1` | 已归档，不再提供安全更新 |

## 如何报告安全漏洞

如果你在 Cafe Launcher 中发现了安全漏洞（例如自更新信任链绕过、任意文件写入/路径穿越、命令注入、凭据或日志敏感信息泄露等），**请勿在公开 GitHub Issue 或 Discussions 中披露细节**。

请通过电子邮件私密提交至项目安全联系邮箱（建议在邮件标题中注明 `[Security]` 或 `[安全漏洞]`）：

- 报告邮箱：[feedback@bluearchive.cafe](mailto:feedback@bluearchive.cafe)

提交报告时建议提供以下信息，以便维护者快速复现与评估影响：

1. 受影响的 Cafe Launcher 版本、分发形态与操作系统环境。
2. 漏洞类型、触发前提条件与最小复现步骤（PoC）。
3. 潜在影响范围与你建议的修复方向（如有）。

维护者确认收到报告后，将在修复完成并发布新版本后协调公开安全公告，并在征得同意后致谢报告者。

## 安全设计与信任边界说明

Cafe Launcher 在以下关键路径实施了明确的安全边界，相关异常均属于高优先级安全问题：

- **自更新信任链校验**（[LauncherReleaseTrustValidator.cs](src/Cafe.Launcher.Core/Services/LauncherReleaseTrustValidator.cs)）：强制校验声明版本、GitHub Release 下载 URL 前缀与 Tag、安装包单段文件名（防路径穿越）及校验清单一致性；不合规的镜像地址会被直接丢弃并回退至已校验的 GitHub 官方发布地址。
- **安装包完整性校验**（[PackageIntegrity.cs](src/Cafe.Launcher.Updater.Core/PackageIntegrity.cs)）：独立更新助手在应用更新前验证目标包与校验摘要，不信任未校验的本地或远程落点文件。
- **NuGet 依赖锁定与审计**（[Directory.Build.props](Directory.Build.props)）：CI 对无 RID 依赖图使用锁定还原，审计直接和传递依赖，并将 NuGet 报告的漏洞警告视为错误。指定 RID 发布时的处理见[依赖管理规则](docs/dev/development.md#4-依赖管理与-nuget-锁文件规则)。
- **原生视频运行时隔离**（[native/libmpv/NOTICE.md](native/libmpv/NOTICE.md)）：`libmpv` 以独立可替换动态库形式随包提供，发布流水线通过固定 SHA-256 校验构建工具与运行时清单，运行期不自动下载可执行二进制。
- **诊断日志隐私**：日志导出与崩溃快照用于故障排查，设计上避免记录账号凭据与令牌；如发现任何敏感字段被写入日志或导出包，也请按安全漏洞流程上报。
- **发行包签名说明**：Windows 发行包当前暂未附带 Authenticode 代码签名；分发完整性通过 GitHub Releases 官方 `SHA256SUMS` 与自更新信任链校验保障。
