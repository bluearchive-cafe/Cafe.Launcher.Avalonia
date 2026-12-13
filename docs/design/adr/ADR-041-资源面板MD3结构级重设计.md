# ADR-041：资源面板 MD3 结构级重设计（单卡三态、分段来源、行式条目）

- 状态：✅ 部分被替代（条目开关由 [ADR-056](ADR-056-提交式选项与维护目标语义统一.md) 改为提交式复选框并增加草稿保护；分段按钮样式已抽入共享 `Views/Styles/Segmented.axaml`；UID 三态、分段来源、状态 chip 与外层骨架保留）
- 日期：2026-09-28
- 相关：[ADR-015](ADR-015-对话框家族v2统一框架.md)、[ADR-056](ADR-056-提交式选项与维护目标语义统一.md)

## 背景

资源面板需从早期多张松散卡片升级为紧凑的 MD3 内容解剖，同时保持 `DialogSurface Form="Panel"` 外层骨架、模态闸口与既有命令接线不变。

## 决策

1. **外层骨架不变**：沿用 `DialogSurface` Panel（头带 / 滚动正文 / 发丝底带）与既有模态交互权。
2. **UID 单卡三态**：缺失、编辑、展示三种互斥状态合并在同一张卡内，共用同一输入框；展示态以等宽字体与字距呈现裸 UID。
3. **来源选择使用分段按钮**：从下拉框改为 `RadioButton.segment-option` 分段控件（后抽为共享 `Views/Styles/Segmented.axaml` 与 `SegmentOptionConverter`），选中段使用 `Primary.Soft` + `Primary` 与按 `IsVisible` 切换的勾选图标；整组两端圆角、段内接缝方角。
4. **资源条目单卡三行 + 状态 chip**：三类资源收进同一张卡以 1 DIP 分隔线隔开；状态 chip（Ready / Loading / Waiting / Failed）由 `ResourcePanelItem` 的表象布尔驱动，使用对应语义底色与 `OnSoft` 前景；Waiting 状态保持可操作以允许在维护期关闭存量配置。
5. **常驻 UID 提示条**：移除原一次性关闭按钮，保留为常驻说明行，并补充前导语义图标。

## 备选方案与取舍

- **在 Loading chip 上加旋转动画**：需额外接入降动效通道且「加载中」文案已表达状态，故保持静态。
- **Waiting 状态禁用条目开关**：会阻止用户关闭服务端存量开启项，故维持可操作。
