# Cafe Launcher 设计系统规范（Design System Specification）

> 状态：**现行设计规范**。§1–§10 为现行规则，§11 为实施现状；历史决策脉络与替代关系见 [ADR 索引](adr/README.md)。
>
> 分工：视觉数值、组件与表面规格归本文件；界面行为语义（模态交互权、ESC、动效模式）归 [CONTEXT.md「设计系统」](../../CONTEXT.md#设计系统)；XAML 与样式写法归[开发规范 §4](../../PROJECT_CONVENTIONS.md#4-xaml-与视觉规范)。

---

## 1. 设计原则

1. **壁纸优先**：主壳身份 = 动态壁纸画布 + 悬浮信息层（M3 表面语义）。壁纸区域文字以最小 scrim 保证可读（见 §7 豁免区）。
2. **M3 语义、Fluent 底座**：Material Design 3 / M3 Expressive 为视觉与语义模型，Avalonia `FluentTheme` 为实现底座；**不引入 Material.Avalonia**。
3. **全 token 化**：视图与样式 XAML 只允许引用 `Launcher.*` token，原始色值与裸尺寸仅允许出现在 `App.axaml`（由 `UiStyleContractTests` 锁定）。**唯一豁免（[ADR-020](adr/ADR-020-崩溃窗口独立Fluent设计系统.md)）**：隔离崩溃窗口 `Views/CrashReportWindow.axaml` 使用自带 `Crash.*` 令牌。
4. **离线自包含**：壁纸取色与 M3 动态配色完全在本地完成，无远程依赖或遥测。
5. **功能与阅读优先**：通过留白、字重、色调表面与分组建立层级，删减冗余说明，不使用中点作为普通 UI 分隔符。
6. **契约守护**：AA 对比度、token 存在性、1 DIP 描边与覆盖层 Z 序由契约测试锁定。

## 2. Token 体系

### 2.1 命名与引用

- 格式：`Launcher.<Family>.<Role>[.<State>]`，点分层、PascalCase，不设别名层。
- **静态 token 一律 `{StaticResource}`**；仅主题变体或运行时动态覆盖的角色（scheme 角色、Light/Dark 分档）使用 `{DynamicResource}`。
- 阴影集中定义于 `Launcher.Elevation.Shadow.*`，经 `BoxShadowsExtension` 解析。

### 2.2 家族清单

| 家族 | 内容 | 示例 |
|---|---|---|
| `Launcher.Color.*` | M3 scheme 角色（Primary / Secondary / Tertiary / Surface 容器族 / Outline / Error / Inverse 族）+ 固定业务色（Success / Warning / Info / Snackbar）+ 主题无关特殊色（Chrome / Scrim / 媒体占位） | `Color.Primary`、`Color.SurfaceContainerLow`、`Color.InverseSurface` |
| `Launcher.Text.*` | 应用文本专用角色（Primary / Secondary / Body / Link / OnChrome / OnDark / Placeholder） | `Text.Primary`、`Text.OnChrome` |
| `Launcher.Spacing.*` | 4dp 网格间距 0/4/8/12/16/20/24/32/40（含 `Spacing.None`、`Spacing.Xxs`=2、`Spacing.Xxl`=24）及共享 `Spacing.Thickness.*` | `Spacing.Md`、`Spacing.Thickness.Lg` |
| `Launcher.Radius.*` | 圆角字阶 0/4/8/12/16/28/999（`None/Xs/Sm/Md/Lg/Xl/Full`） | `Radius.Md`、`Radius.Xl`、`Radius.Full` |
| `Launcher.Typography.*` | M3 桌面 6 档字阶（12/13/14/16/18/22）+ 字重 + 字体族 + 字距 | `Typography.FontSize.Body.Md`、`Typography.FontWeight.Strong` |
| `Launcher.Icon.*` | 图标尺寸 16/18/20/24（`Sm/Md/Lg/Xxl`） | `Icon.Md` |
| `Launcher.Control.*` | 控件高度/宽度（Setting 36 / Dialog 40 / Field 40 / Chip 32 / Swatch 28 / Launch 56） | `Control.Height.Dialog` |
| `Launcher.Layout.*` | 视口级布局常量（banner 220、news 184、日志窗 720×592 等） | `Layout.Banner.Height` |
| `Launcher.Motion.*` | Fluent 表面时长/缓动 + M3 组件状态过渡时长/缓动（见 §2.7） | `Motion.Duration.Normal` |
| `Launcher.Elevation.*` | 模态/浮层阴影（`Shadow.Dialog`、`Shadow.Menu`、`Shadow.Snackbar`） | `Elevation.Shadow.Dialog` |
| `Launcher.StateLayer.*` | `Selected` 24%、`Disabled.Content` 38% 等五档；样式/视图 `Opacity` 仅允许结构性 `0`/`1` 或本族 | `StateLayer.Disabled.Content` |
| `Launcher.Border.*` | 边框厚度刻度（Default 1 / Focus 2） | `Border.Thickness.Default` |
| `Launcher.Component.*` | 组件专属覆盖（Toast 宽度、对话框标题高度等） | `Component.Toast.Width` |

### 2.3 色板与动态色

```text
壁纸 / 系统 / 自定义种子 ──取色算法（Celebi+Score[默认] / Octree / Wu / Wsmeans）──> 种子色
    ──配色变体（TonalSpot[默认] 等 8 变体，Spec2021 × Phone）──> M3 DynamicScheme
        ├─ 中性色 = 品牌蓝调（默认）：Surface / Outline 保持校准蓝灰色阶
        └─ 中性色 = 种子跟随：Surface / Outline 由 scheme neutral 梯度生成（tone 档位固定，对比度安全）
```

- **角色覆盖**：`ThemeApplier.ApplyScheme` 在每次主题或策略变更时原位更新画刷（同步 `Color` 与 `Opacity`），避免旧透明度或跨策略残留。`Launcher.Color.Info` 与 `Success`/`Warning` 等业务语义色保持固定，不随动态色漂移。
- **对比度兜底**：`OnPrimary` 按背景相对亮度计算；`OnSecondaryContainer` 与 `Settings.Select.Selected.Foreground` 及其悬停/按下态均按实际合成背景检验 ≥4.5:1，不足时回退 `OnSurface` 或纯黑/白。
- **表面容器层次**：`SurfaceContainerLow` 用于无边框分组卡，`SurfaceContainer` 用于身份卡、内联提示与 MD3 Menu，`SurfaceContainerHigh` 用于 Basic 对话框与对话框表面族，`SurfaceContainerHighest` 用于 MD3 Filled 输入框与下拉框。
- **稳定冻结态**：自研 Material 3 动态取色与配色管线已稳定，非真实缺陷不再扩展新抽象或算法。

### 2.4 字阶与字体

| M3 角色 | 字号 | 字重 | 主要用途 |
|---|---|---|---|
| Display | 22 | SemiBold | 向导步骤标题、卸载大号指标、游戏报告总计时 |
| Headline.Md | 18 | SemiBold | Basic 对话框标题、设置分类标题、关于产品名、UID 展示值 |
| Title.Md | 16 | SemiBold | Panel 对话框标题、标题栏品牌名、主启动分体按钮、进度标题 |
| Body.Md | 14 | Normal/SemiBold | 正文、设置行标题（Normal）、分组标题（SemiBold）、按钮与输入控件 |
| Body.Sm | 13 | Normal | 次要说明（`caption`）、轻操作标签、芯片文本 |
| Label.Md | 12 | Normal/SemiBold | 状态 chip、标题栏版本徽标、工具提示、步骤编号 |

字体栈：`Noto Sans` → `Segoe UI` → `Microsoft YaHei` → `sans-serif`；等宽 `Consolas`；文档正文固定 CJK 字族，不内嵌字体文件。

### 2.5 尺寸与形状

- 间距全面对齐 **4dp 网格**；标准按钮与字段 40 DIP 高度（显式紧凑操作 36 DIP），筛选芯片 32 DIP，主启动分体按钮 56 DIP。
- 圆角层级：通用按钮与图标按钮 `Radius.Full`（999），Basic 对话框 `Radius.Xl`（28），Panel 对话框 `Radius.Lg`（16），页面分组卡与主壳卡片 `Radius.Md`（12），输入框/提示条 `Radius.Sm`（8）或顶 4 底 0，Menu/Snackbar/Tooltip `Radius.Xs`（4）。
- **跨功能复用控件**：`Controls/SettingsCardGroup`（分组标题 + 无边框色调卡）、`Controls/InlineBanner`（四语义 8 DIP 内联提示条）、`Controls/IconLabel`（图标 + 文本按钮内容）、`Controls/WizardStepLayout`（向导双栏舞台）、`Controls/SegmentedGroup`（2–3 项互斥分段按钮）与 `Controls/SettingRow` 族（`SettingSelect` / `SettingSwitch` / `SettingCheckBox` / `SettingActionRow`）。

#### 描边、分隔线与像素对齐

- 生产界面的装饰描边与分隔线统一为 **1 DIP**，禁止 **0.5 DIP**（由 `UiStyleContractTests.ProductionMarkup_DoesNotUseHalfDipStrokesOrDividers` 锁定）。输入边框 1 DIP，键盘焦点环 2 DIP（常驻预留厚度，取焦不位移）。
- 完整描边复用 `Launcher.Border.Thickness.Default`，区块分隔线统一复用 `Dialog.Section.Divider`（`Border.m3-divider` 族）；独立崩溃窗口使用本地 `Crash.*` 令牌。
- 保留 Avalonia 默认 `UseLayoutRounding`，确保各缩放倍率下直边对齐整数物理像素。

### 2.6 动效

本节为动效数值规范；三档模式与行为语义见 [CONTEXT.md「设计系统」](../../CONTEXT.md#设计系统)与 [ADR-016](adr/ADR-016-Fluent动效层.md)。

- **Fluent 表面与空间动效**：时长收敛为 83ms（即时反馈）/ 167ms（快速转换）/ 250ms（标准转换）/ 333ms（较大连续空间变化，如向导 333ms 顺序两段换页 ±14px，可中断）。使用减速/加速/点到点曲线，不用弹跳或缩放。
- **M3 组件状态过渡**：交互组件在 `Grid.motion-shell.motion-enabled` 下采用标准 M3 曲线（`Standard` / `StandardDecelerate` / `StandardAccelerate`）与 100ms（状态层/描边/图标淡入）/ 200ms（开关滑移、箭头 180° 旋转、选中态、复选框填充），降动效时自动撤除并瞬时切换。
- **入场锚点一次性**：`MotionVisibility` 与 `MotionEntrance` 仅在控件真正显现后挂上一次并定时摘除（同时复位 `Opacity` 与位移），防止重开动效偏好时重播入场；降动效仅保留临时表面 ≤83ms 纯透明度变化与 indeterminate 进度条。
- **进度条厚度**：主界面 8px（产品加粗值）、Loading 4px、Snackbar 3px。

## 3. 组件规范

### 3.1 对话框家族（ADR-015 / ADR-040）

- 唯一载体为 `Controls.DialogSurface`：Basic 形态采用 `Radius.Xl`（28 DIP）+ `SurfaceContainerHigh`（通过动作按钮退出）；Panel 形态采用 `Radius.Lg`（16 DIP）+ `Dialog.Background`（保留 56 DIP 标题行、✕ 关闭钮与发丝底带）。
- 短确认框宽度上限 440 DIP，长说明确认框上限 540 DIP，正文随语言与字号换行。
- **Fluent 动作顺序**：do-it 动作在最左，安全动作（取消/关闭）在最右；非破坏性确认设默认按钮，破坏性确认不设默认按钮且初始焦点落于安全动作。

### 3.2 按钮、芯片与分段控件（ADR-050）

- 保留既有语义类兼容面：`primary-action`（Filled）、`flat-action`（Filled Tonal：`SecondaryContainer`/`OnSecondaryContainer`）、`text-link`（Text）、`danger-action`（Error-filled）。
- **通用按钮（`Launcher.Component.Button.Theme`）**：40 DIP 最小高、全圆胶囊 `Radius.Full`、按压微收圆角至 12 DIP（M3 Expressive）、2 DIP 焦点预留、禁用 `0.38` 不透明度；低强调文本操作复用 `QuietAction.Theme`（36 DIP 高），图标与关闭按钮复用 `IconButton.Theme`（正圆 36×36 DIP）。
- **筛选芯片（`FilterChip.Theme`）**：32 DIP 高，未选中透明底 + 1 DIP `Outline` 描边，选中 `SecondaryContainer`/`OnSecondaryContainer` + 前置 `Check` 图标。
- **分段按钮（`Controls/SegmentedGroup`）**：用于 2–3 项短标签互斥选项，外框 1 DIP `Outline` 胶囊、段内方角 1 DIP 竖线、选中 `SecondaryContainer`/`OnSecondaryContainer` + 勾选图标，独立焦点层不参与测量。
- **主启动分体按钮（`GameOperationsSplitButtonTheme`）**：M3 Expressive 双段 2 DIP 间隙分离结构（外侧全圆、内侧 4 DIP 小圆角），右侧 `ChevronDown` 随展开旋转 180°；Tab 仅停靠一次，Enter/Space 执行主操作，Alt+↓/F4 展开管理菜单。

### 3.3 表单、选择与菜单控件

- **布尔选项**：设置页布尔项统一采用 M3 `ToggleSwitch.setting-toggle`（`Controls/SettingSwitch`：48×28 DIP 胶囊轨道 + 选中勾号旋钮 + 按压光晕）；表单对话框（日志导出）与资源面板多选继续使用自绘 MD3 `CheckBox.setting-checkbox`（18×18 / 2 DIP 描边 / 36 DIP 状态层）。
- **输入与下拉**：`TextBox.field-input`、`ComboBox`、`ColorPicker` 统一 **MD3 Filled** 风格（`SurfaceContainerHighest` 底 + 顶 4 底 0 圆角 + 底部 1 DIP `Outline` / 聚焦 2 DIP `Primary` / 错误 2 DIP `Error` 指示线）；设置页 `SettingSelect` 保留前置勾选槽与来源色点。
- **弹出菜单**：`ComboBox` 弹窗、`MenuFlyout` 与 `ContextMenu` 统一 **MD3 Menu**（`SurfaceContainer` 底 + 4 DIP 圆角 + 无外描边 + `Elevation.Shadow.Menu` + 满宽 40 DIP 项 + `SecondaryContainer` 选中态，卸载项用 `danger-menu-item`）。
- **滑块与色板**：视频音量 `Slider` 采用自绘 MD3 模板（4 DIP 圆角轨 + 20 DIP 实心圆钮 + 36 DIP 光晕）；色板由 `RadioButton.color-swatch-button` 承载互斥选择（36 DIP 命中区）。

### 3.4 进度条、Snackbar、标签与工具提示

- **进度条**：自绘 2024 MD3 线性进度条（全圆胶囊端点、`SecondaryContainer` 轨道、确定态 4 DIP 间隙与终点小圆点）。
- **Snackbar（`Border.toast-card`）**：MD3 反色表面（`InverseSurface`/`InverseOnSurface` + 4 DIP 圆角 + 无描边 + `Elevation.Shadow.Snackbar` + `InversePrimary` 动作按钮），无自动消失进度条，仅执行中显示底部 3px indeterminate 条，关闭按钮 ≥36 DIP。
- **NewsTabs 与 Banner**：资讯标签采用 MD3 Primary Tab（`Primary` + 3 DIP 顶部圆角指示条 + 1 DIP 底线）；轮播指示点为全圆胶囊，主壳卡片统一 12 DIP 圆角。
- **工具提示**：`InverseSurface`/`InverseOnSurface`、4 DIP 圆角、12 DIP 常规字重、最大宽 320 DIP。

### 3.5 例外

- **日志查看器列表**：维持 Fluent 基础模板，仅做 token 兼容。
- **崩溃窗口（`Views/CrashReportWindow.axaml`）**：独立 Fluent 设计系统与 `Crash.*` 令牌，不引用 `Launcher.*`（[ADR-020](adr/ADR-020-崩溃窗口独立Fluent设计系统.md)），处于稳定冻结态。

## 4. 表面规范

### 4.1 主窗口、标题栏与任务表面（ADR-057）

- **标题栏**：白字 `Text.OnChrome` + 固定三段黑色渐变 scrim（`Color.TitleBar.Gradient`），产品名右侧显示 `v{version}` 徽标，保留拖动行为。
- **覆盖层 Z 序**：内容 → 设置（100）→ 对话框（200）→ 向导（500）→ 向导退出确认（501）→ Toast（1000），统一声明在兄弟节点使用点。
- **底部操作面板**：稳定布局，左右 40 DIP、底部 24 DIP（隐藏状态行时按钮距底 40 DIP）；右侧 `GameOperationsSplitButton`（管理菜单向上对齐右缘 8 DIP 展开），左侧在开启游玩记录时显示 `PlayTimeButton` 时钟入口（悬停 167ms 展开今日时长）。
- **安装准备对话框与任务悬浮卡片**：安装准备复用 `DialogSurface` Panel 形态，仅编辑路径草稿与快捷方式选项；执行与结果由主按钮上方 16 DIP、固定宽 320 DIP 的非模态 `GameTaskCard` 承接（无折叠/展开，不压缩壁纸与资讯区）。行为契约见 [CONTEXT.md「游戏任务对话框」](../../CONTEXT.md#游戏任务对话框)。

### 4.2 设置页（ADR-056 / ADR-060）

- **双栏外壳与无边框色调分组**：左侧全圆胶囊导航（`SecondaryContainer` 激活态），顶部标题与关闭 ✕ 垂直居中；6 个分类（常规 / 游戏 / 下载与网络 / 外观 / 高级 / 关于）正文统一使用 `SettingsCardGroup`（组标题 14 SemiBold + 无边框 12 DIP `SurfaceContainerLow` 卡片，行内 1 DIP 缩进分隔线），底栏固定跨分类保存/取消与保存中不定进度。
- **设置行规则**：`SettingRow` 最小高 52 DIP，横排空间不足时自动切竖排且不重建控件；纯跳转/打开单动作行使用 `SettingActionRow`（前置图标 + 右侧 `ChevronRight`），执行类/危险操作保留显式按钮；内联结果与警告统一复用 `Controls/InlineBanner`。
- **关键分组**：
  - **游戏**：游戏文件（路径、启动校验、窗口模式）→ 游玩记录开关与查看入口 → 当前安装维护（展示实际已保存目录，草稿未保存时禁用并提示）→（Linux）兼容运行环境。
  - **下载与网络**：下载（下载源、限速）→ 网络（代理、HTTP/2、网络诊断）。
  - **外观**：主题与动效 → 背景（当前背景缩略图、图片/视频/文件夹选择、「下一张壁纸」、视频音量与静音）→ 主题配色 → 默认收起的独立「高级配色」折叠卡（不进入草稿、收起归还焦点）。改动即时预览到主窗口，不设独立预览区。
  - **高级**：诊断（日志级别、查看/导出日志）→ 网络兼容（允许本机或内网地址）→ 数据与恢复（数据目录、配置导入导出、重置设置）。
  - **关于**：顶部 `SurfaceContainer` 身份卡（56 DIP 图标、版本与构建时间、常用操作按钮）→ 链接 / 贡献者 / 特别感谢（64 DIP 双行模板）/ 默认折叠构建信息 / 法律信息分组卡；12 月 8 日彩蛋期产品名支持 5 连击祝福并追加彩蛋壁纸署名。

### 4.3 首次设置向导（ADR-058 / ADR-059 / ADR-061）

- 920×480 DIP 模态 `DialogSurface` 五段结构：全幅头部（标题 + 步骤计数 + `wizard-skip` + 七段进度轨）→ 1 DIP 分隔线 → 860 双栏舞台（300 左引导 + 32 间距 + 528 右卡片）→ 1 DIP 分隔线 → 全幅动作带（上一步在左、下一步/完成在右，`MinWidth` 100）。
- 七步顺序：欢迎（只读五项概览）→ 语言 → 协议（`AgreementScrollViewer` 唯一滚动区，滚动到底解锁勾选）→ 游戏路径 → 下载源 → 代理 → 复核。向导显示前固定按默认种子方案落色，协议更新模式仅显示协议单步。

### 4.4 资源面板、日志、游戏报告与崩溃窗口

- **资源面板（ADR-041 / ADR-056）**：`DialogSurface` Panel 外壳；UID 单卡三态、分段来源（独立焦点层）与复选框条目，采用草稿提交与未保存保护。
- **日志查看器与导出（ADR-062）**：仅保留日志查看器与导出对话框（内置调试面板与设计画廊已移除）。
- **游戏报告覆盖层**：`DialogSurface` Panel 外壳并注册进模态栈；包含累计概览、24 小时 / 7 天 / 30 天分段切换、柱状图、折叠时长明细、近期任务记录与两步清空确认。
- **崩溃窗口（ADR-019 / ADR-020 / ADR-062）**：隔离报告进程独立承载，700 固定宽、中性冷灰蓝 Fluent 表面、默认折叠技术详情，动作带仅「打开日志目录 / 复制详情 / 退出启动器」。

## 5. 主题与壁纸

- 主题模式支持 System / Light / Dark；**不提供 Windows 高对比度（`ThemeVariant.HighContrast`）变体**，可读性由自身 AA token 契约承担，登记为已接受风险 `AUD-UI-001`（[审计台账](../../CODEBASE_AUDIT.md)）。
- 视频背景绘于真实覆盖层下方，首帧前与失败时回退内置静态壁纸（12 月 8 日彩蛋期切为彩蛋壁纸），降动效显示首帧静帧；处于稳定冻结态。

## 6. 动态配色设置项

外观「主题颜色」提供 3 项动态配色设置（全部即时预览并遵循草稿事务，[ADR-009](adr/ADR-009-设置三项UI与算法落地.md)、[ADR-010](adr/ADR-010-中性色切换交互.md)）：

| 设置项 | 选项 | 默认 | 说明 |
|---|---|---|---|
| 取色算法 | M3（Celebi+Score）/ Octree / Wu / Wsmeans | M3 | 仅作用于壁纸模式种子提取 |
| 配色变体 | TonalSpot / Vibrant / Expressive / Fidelity / Content / Monochrome / Neutral / Rainbow | TonalSpot | 决定种子到 M3 色阶风格 |
| 中性色 | 品牌蓝调（固定）/ 种子跟随 | 品牌蓝调 | 选「种子跟随」时显示条件提示 |

## 7. 无障碍

- **AA 对比度契约**：正文文本 ≥4.5:1、UI 组件 ≥3:1，由 `DesignTokenContrastTests`（静态 token 对，含 `Success.OnSoft` / `Danger.OnSoft`）与 `MaterialSchemeGeneratorTests`（8 变体 × 7 种子 × 双主题 × 双中性策略）自动锁定。
- **豁免区（须在走查清单逐项人工复核）**：自绘标题栏文字、标题栏 `chrome` 按钮、右侧社交列、底栏渐变/scrim 上的 `on-dark` 文字；豁免前提是叠加最小 scrim 保证任意壁纸可读。
- **键盘与焦点**：全表面支持 Tab 序与仅键盘可见焦点环（鼠标点击不显示，全局关闭框架默认 `FocusAdorner`）；覆盖层启用焦点陷阱（`OverlayFocusBehavior`）；实心主/危险按钮内部焦点分别用 `OnPrimary`/`OnError`，动态表面不足 3:1 时回退 `OnSurface`。

## 8. 组件走查与验收

- **自动化门禁**：`UiStyleContractTests`、`DesignTokenContrastTests`、`MaterialSchemeGeneratorTests`、`UiAccessibilityContractTests`、精简后的 `HeadlessTests` 交互回归、`Test-LocalizationContract.ps1` 与 `pwsh ./verify.ps1`。
- **人工走查**：维护于 [`design-walkthrough-checklist.md`](./design-walkthrough-checklist.md)，覆盖真实 DPI、多屏切换、任意壁纸 scrim 可读性与完整键鼠路径。

## 9. 有意搁置（Don't-do 清单）

- OS 独立文字大小偏好的全应用自动缩放矩阵。
- Windows 高对比度主题变体（接受风险 `AUD-UI-001`）。
- 日志查看器列表视觉重设计（仅 token 兼容）。
- 外部设计工具（如 Figma）的自动同步链路。
- 主壳首页与底栏形态重设计（无既定蓝图）。

## 10. 维护约定

本规范为活文档，视觉与组件规格变更随 PR 同步更新本文件与走查清单；常规调整直接更新本规范，不新增微型 ADR（见 [ADR 索引](adr/README.md)）。

## 11. 实施现状

| 范围 | 状态 | 依据 |
| --- | --- | --- |
| 底座与 token | M3 / M3 Expressive 语义 + FluentTheme；`Launcher.*` 十二家族 token；AA 契约；动态配色（稳定冻结态） | §2、§7 |
| 跨功能共享组件 | 全圆胶囊按钮、MD3 Filled 输入/下拉、MD3 Menu/Switch/CheckBox/Slider/ProgressBar/Snackbar；1 DIP 描边 | §2.5、§3、ADR-050 |
| 主壳与任务界面 | 稳定操作面板、双段分离 `GameOperationsSplitButton`、安装准备对话框、非模态 `GameTaskCard`、`PlayTimeButton` | §4.1、ADR-057 |
| 设置页与关于 | 双栏无边框 `SurfaceContainerLow` 色调分组卡、提交式选项与维护目标、网络兼容分组、关于身份卡与 12 月 8 日彩蛋 | §4.2、ADR-018/056/060 |
| 对话框与向导 | `DialogSurface`（Basic 28 / Panel 16）与 Fluent 动作顺序；七步统一双栏向导含协议同意与欢迎首步 | §3.1、§4.3、ADR-015/040/058/059/061 |
| 资源面板 / 游戏报告 / 日志 | MD3 资源面板与草稿保护；独立游戏报告覆盖层；日志查看器与导出 | §4.4、ADR-041/056/062 |
| 崩溃窗口 | 独立 `Crash.*` Fluent 系统，仅由隔离报告进程承载（稳定冻结态） | §3.5、§4.4、ADR-019/020/062 |
