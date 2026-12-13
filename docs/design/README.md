# 设计资料索引

本目录保存现行设计规范、尚未执行的计划与保留实机证据的归档记录。现行视觉与交互规则以[设计系统规范](design-system-spec.md)为准，实现进度见其[§11 实施现状](design-system-spec.md#11-实施现状)，行为契约见 [CONTEXT.md「设计系统」](../../CONTEXT.md#设计系统)；决策取舍以 [ADR 索引](adr/README.md) 为准。

## 现行规范

| 文档 | 内容 |
| --- | --- |
| [设计系统规范](design-system-spec.md) | 视觉、token、组件、表面与动效的现行规则 |
| [设计走查清单](design-walkthrough-checklist.md) | 跨功能组件、豁免区与逐表面验收清单；新增或调整表面时同步 |

## 待执行计划

| 文档 | 范围 | 状态 |
| --- | --- | --- |
| [桌面系统通知与激活集成计划](desktop-notifications-integration-plan.md) | 后台系统通知与激活 | 待实施 |
| [官方双样本参考后的后续计划](yostar-reference-follow-up-plan-2026-09-30.md) | 多游戏协议契约与复用路线 | 待执行 |

## 实机归档证据

| 文档 | 内容 | 保留原因 |
| --- | --- | --- |
| [Linux P0-A 实机验证记录](archive/linux-p0a-verification-2026-09-22.md) | 2026-09-22 Arch + UMU/Proton + XignCode 实机五步验证 | ADR-036 与 Linux 兼容性声明的实机取证 |

归档文档保留当时的目标、证据与验证边界，不再随实现更新；现行行为以代码、[领域契约](../../CONTEXT.md) 和仍有效的 ADR 为准。
