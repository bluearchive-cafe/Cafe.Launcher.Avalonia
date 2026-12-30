# 设计资料索引

本目录维护现行设计规范、人工走查清单、核心架构决策（ADR）与保留的实机验证归档。

- 现行视觉、Token、组件与表面规格：[设计系统规范](design-system-spec.md)（实施进度见[§11 实施现状](design-system-spec.md#11-实施现状)）。
- 界面行为语义（模态交互权、ESC、动效三档、任务卡片）：[领域契约「设计系统」](../../CONTEXT.md#设计系统)。
- XAML 与样式工程写法：[开发规范 §4](../../PROJECT_CONVENTIONS.md#4-xaml-与视觉规范)。
- 顶层决策与演进依据：[ADR 索引](adr/README.md)。

## 现行规范

| 文档 | 内容 |
| --- | --- |
| [设计系统规范](design-system-spec.md) | 设计原则、12 家族 Token、动态配色、组件与表面规格、无障碍与 Don't-do 清单 |
| [设计走查清单](design-walkthrough-checklist.md) | 跨功能组件状态矩阵、无障碍豁免区与逐表面验收清单（改表面时同步） |

## 实机归档证据

| 文档 | 内容 | 保留原因 |
| --- | --- | --- |
| [Linux P0-A 实机验证记录](archive/linux-p0a-verification-2026-09-22.md) | 2026-09-22 Arch Linux + UMU/Proton + XignCode 五步实机验证 | [ADR-036](adr/ADR-036-Linux游戏进程按启动器所有权标记识别.md) 与 Linux 兼容性声明的原始证据 |

归档记录保留原始日期、目标与验证边界，不随现行代码改写；实施新功能以当前代码、[领域契约](../../CONTEXT.md)、[开发规范](../../PROJECT_CONVENTIONS.md)与有效 ADR 为准。
