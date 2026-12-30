# 文档导航

本仓库维护 Cafe Launcher 的项目入口、工程规范、领域契约、设计规格与架构决策。面向最终用户的操作文档位于[中英文文档站](https://docs.bluearchive.cafe/cafe-launcher/)，源码在配套仓库 [bluearchive-cafe/docs](https://github.com/bluearchive-cafe/docs)（本地工作区 `cafe-docs`）。

每条规则只在唯一归属文档中维护，其余入口仅做索引。归属划分与跨仓库同步约定见[开发指南「文档职责」](DEVELOPMENT.md#文档职责)。

## 按角色开始

| 角色 | 推荐阅读路径 |
| --- | --- |
| 使用者 | [中文 README](../README.md) 或 [English README](../README.en.md) → [中文用户文档](https://docs.bluearchive.cafe/cafe-launcher/) / [English Docs](https://docs.bluearchive.cafe/en/cafe-launcher/) |
| 新贡献者 | [开发指南「环境与启动」](DEVELOPMENT.md#环境与启动) → [开发规范 §1](../PROJECT_CONVENTIONS.md#1-基本原则) → [领域契约](../CONTEXT.md) |
| 编码代理 | [AGENTS.md](../AGENTS.md) 任务路由 → 本页「按任务查找」 |
| 界面与设计 | [设计规范](design/design-system-spec.md) → [视觉走查清单](design/design-walkthrough-checklist.md) → [设计资料索引](design/README.md) |
| 维护者与审计 | [开发指南](DEVELOPMENT.md) → [审计台账](../CODEBASE_AUDIT.md) |

## 按任务查找

| 需要了解 | 权威文档 |
| --- | --- |
| 产品定位、支持平台、下载与快速开始 | [中文 README](../README.md)、[English README](../README.en.md) |
| 安装、设置、游戏操作与常见排障 | [中文用户文档](https://docs.bluearchive.cafe/cafe-launcher/)、[English Docs](https://docs.bluearchive.cafe/en/cafe-launcher/) |
| Windows SmartScreen / 智能应用控制提示 | [Windows 安全提示](https://docs.bluearchive.cafe/cafe-launcher/installation#windows-安全提示) |
| 环境准备、构建、测试、覆盖率、依赖与发布 | [开发指南](DEVELOPMENT.md) |
| 程序集边界、编码、XAML、本地化、DI、持久化与测试规范 | [开发规范](../PROJECT_CONVENTIONS.md) |
| 安装、校验、启动、终止、卸载、设置与自更新行为契约 | [领域契约](../CONTEXT.md) |
| 界面术语、四语言译名与文案口径 | [术语表](../UBIQUITOUS_LANGUAGE.md) |
| 设计 Token、组件样式、动效与走查标准 | [设计规范](design/design-system-spec.md)、[视觉走查清单](design/design-walkthrough-checklist.md)、[设计资料索引](design/README.md) |
| 核心架构决策及其背景与约束 | [ADR 索引](design/adr/README.md) |
| 当前审计发现与已接受风险 | [审计台账](../CODEBASE_AUDIT.md) |
| 本地数据、网络访问与用户控制 | [隐私政策](../PRIVACY.md) |
| 使用条件、第三方关系与免责声明 | [用户协议](../TERMS.md) |
| 当前版本面向用户的更新说明 | [本次发布说明](../CHANGELOG_RELEASE.md) |
| 开源许可与第三方组件声明 | [LICENSE](../LICENSE)、[第三方声明](../THIRD-PARTY-NOTICES.md) |

## 设计、决策与历史资料

- [设计资料索引](design/README.md) 汇总 `docs/design/` 下的现行规范、走查清单、ADR 入口与归档验证记录。
- [研究记录索引](research/README.md) 收录保留的专项实测报告与验证边界。
- 历史验证记录与研究报告保留原始日期、目标与证据，仅用于追溯背景；实施现行功能时以当前代码、[领域契约](../CONTEXT.md)、[开发规范](../PROJECT_CONVENTIONS.md)与有效 [ADR](design/adr/README.md) 为准。

## 关联仓库

| 仓库 | 职责 |
| --- | --- |
| [Cafe.Launcher.Avalonia](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia) | 桌面端启动器源码（本仓库） |
| [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend) | 发行元数据代理、更新说明与公告资源转换 |
| [Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) | 发行包下载镜像、同步与下载统计 |
| [Cafe.Launcher.Avalonia_Release](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia_Release) | 遗留分发仓库，保留旧链接兼容资产 |
| [bluearchive-cafe/docs](https://github.com/bluearchive-cafe/docs) | 中英文用户文档站源码（本地配套工作区 `cafe-docs`） |

服务端与下载镜像的行为契约以各自仓库 README 为准；调整接口端点、资产命名或校验流程时，须同步核对客户端、发布工作流与对应服务端仓库。
