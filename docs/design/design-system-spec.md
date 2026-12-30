# Cafe Launcher 设计系统规范

> 状态：**现行设计规范**（§1–§10 为规则，§11 为实施现状）。历史决策演进见 [ADR 索引](adr/README.md)。
>
> 分工：视觉数值、Token 与组件/表面规格归本文件；交互与模态行为语义归[领域契约「设计系统」](../../CONTEXT.md#设计系统)；XAML 写法与样式层叠顺序归[开发规范 §4](../../PROJECT_CONVENTIONS.md#4-xaml-与视觉规范)。

## 1. 设计原则

1. **壁纸优先**：主壳以动态/静态壁纸画布为基底，悬浮 M3 语义信息层；壁纸上的文字叠加最小 scrim 确保任意壁纸下可读（见 §7 豁免区）。
2. **M3 语义、Fluent 底座**：以 Material Design 3 / M3 Expressive 为视觉与语义体系，以 Avalonia `FluentTheme` 为底层承载，不引入 `Material.Avalonia`。
3. **全 Token 化**：视图与样式仅引用 `App.axaml` 定义的 `Launcher.*` Token，严禁裸色号与裸尺寸（由 `UiStyleContractTests` 守护）。唯一豁免：隔离崩溃窗口 `Views/CrashReportWindow.axaml` 自带独立 `Crash.*` 令牌（[ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md#窗口资源)）。
4. **本地离线自包含**：壁纸取色与 M3 动态色计算全在本地完成，无远程依赖或遥测。
5. **内容与阅读优先**：靠留白、字重、色调表面与分组建立层级，克制冗余文案，不使用中点（`·`）分隔普通 UI 文本。
6. **契约测试守护**：WCAG AA 对比度、Token 存在性、1 DIP 描边与覆盖层 Z 序均由自动化契约测试锁定。

## 2. Token 体系

### 2.1 命名与引用规则

- 命名格式：`Launcher.<Family>.<Role>[.<State>]`（点分层、PascalCase，无别名层）。
- 静态 Token 统一 `{StaticResource}`；主题变体或运行期动态覆盖角色（scheme 角色、亮/暗分档）使用 `{DynamicResource}`。
- 阴影集中定义于 `Launcher.Elevation.Shadow.*`，经 `BoxShadowsExtension` 解析。

### 2.2 十二家族清单

| 家族 | 覆盖内容 | 示例 |
| --- | --- | --- |
| `Launcher.Color.*` | M3 scheme 角色（Primary / Secondary / Tertiary / Surface 容器族 / Outline / Error / Inverse 族）、固定业务色（Success / Warning / Info / Snackbar）及主题无关色（Chrome / Scrim / 媒体占位） | `Color.Primary`、`Color.SurfaceContainerLow`、`Color.InverseSurface` |
| `Launcher.Text.*` | 文本角色（Primary / Secondary / Body / Link / OnChrome / OnDark / Placeholder） | `Text.Primary`、`Text.OnChrome` |
| `Launcher.Spacing.*` | 4dp 网格间距（0/4/8/12/16/20/24/32/40，含 `Spacing.None`、`Spacing.Xxs`=2、`Spacing.Xxl`=24）及共享 `Spacing.Thickness.*` | `Spacing.Md`、`Spacing.Thickness.Lg` |
| `Launcher.Radius.*` | 圆角刻度 0/4/8/12/16/28/999（`None/Xs/Sm/Md/Lg/Xl/Full`） | `Radius.Md`、`Radius.Xl`、`Radius.Full` |
| `Launcher.Typography.*` | M3 桌面 6 档字阶（12/13/14/16/18/22）+ 字重 + 字体族 + 字距 | `Typography.FontSize.Body.Md`、`Typography.FontWeight.Strong` |
| `Launcher.Icon.*` | 图标尺寸 16/18/20/24（`Sm/Md/Lg/Xxl`） | `Icon.Md` |
| `Launcher.Control.*` | 控件尺寸（Setting 36 / Dialog 40 / Field 40 / Chip 32 / Swatch 28 / Launch 56） | `Control.Height.Dialog` |
| `Launcher.Layout.*` | 视口级布局常量（Banner 220、News 184、日志窗 720×592 等） | `Layout.Banner.Height` |
| `Launcher.Motion.*` | Fluent 表面时长/缓动与 M3 组件状态过渡时长/缓动 | `Motion.Duration.Normal` |
| `Launcher.Elevation.*` | 浮层阴影（`Shadow.Dialog`、`Shadow.Menu`、`Shadow.Snackbar`） | `Elevation.Shadow.Dialog` |
| `Launcher.StateLayer.*` | 五档透明度（含 `Selected` 24%、`Disabled.Content` 38%）；样式/视图 `Opacity` 仅允许 `0`/`1` 或本族 | `StateLayer.Disabled.Content` |
| `Launcher.Border.*` | 边框厚度（Default 1 / Focus 2） | `Border.Thickness.Default` |
| `Launcher.Component.*` | 组件专属尺寸覆盖（Toast 宽、对话框标题高等） | `Component.Toast.Width` |

### 2.3 色板与动态配色

```text
壁纸 / 系统 / 自定义种子 ──取色算法（Celebi+Score[默认] / Octree / Wu / Wsmeans）──> 种子色
    ──配色变体（TonalSpot[默认] 等 8 变体，Spec2021 × Phone）──> M3 DynamicScheme
        ├─ 中性色 = 品牌蓝调（默认）：Surface / Outline 保持校准蓝灰色阶
        └─ 中性色 = 种子跟随：Surface / Outline 跟随 scheme neutral 固定明度档生成
```

- **原位更新**：`ThemeApplier.ApplyScheme` 每次变更同步更新画刷 `Color` 与 `Opacity`，消除旧透明度或跨策略残留；`Success` / `Warning` / `Info` 等业务语义色保持固定。
- **对比度兜底**：`OnPrimary` 按背景相对亮度计算；`OnSecondaryContainer` 与 `Settings.Select.Selected.Foreground`（含悬停/按压态）按合成背景核验 ≥4.5:1，不足时回退 `OnSurface` 或纯黑/纯白。
- **表面容器层次**：`SurfaceContainerLow`（无边框分组卡）→ `SurfaceContainer`（身份卡、内联提示、MD3 Menu）→ `SurfaceContainerHigh`（Basic 对话框及对话框表面）→ `SurfaceContainerHighest`（MD3 Filled 输入框与下拉框）。
- 自研 M3 动态取色与配色管线处于**稳定冻结态**，非真实缺陷不再扩展。

### 2.4 字阶与字体

| M3 角色 | 字号 (DIP) | 字重 | 主要用途 |
| --- | --- | --- | --- |
| Display | 22 | SemiBold | 向导步骤标题、卸载大号指标、游戏报告总时长 |
| Headline.Md | 18 | SemiBold | Basic 对话框标题、设置分类标题、关于产品名、UID 展示值 |
| Title.Md | 16 | SemiBold | Panel 对话框标题、标题栏品牌名、主启动分体按钮、任务标题 |
| Body.Md | 14 | Normal / SemiBold | 正文、设置行标题（Normal）、分组标题（SemiBold）、按钮与输入 |
| Body.Sm | 13 | Normal | 次要说明（`caption`）、轻操作标签、芯片文本 |
| Label.Md | 12 | Normal / SemiBold | 状态 chip、标题栏版本徽标、工具提示、步骤编号 |

字体栈：`Noto Sans` → `Segoe UI` → `Microsoft YaHei` → `sans-serif`；等宽 `Consolas`；不随包内嵌字体文件。

### 2.5 尺寸、形状与复用控件

- 间距全面对齐 **4dp 网格**；标准按钮/输入高 40 DIP（紧凑操作 36 DIP），筛选芯片 32 DIP，主启动分体按钮 56 DIP。
- 圆角层级：通用按钮/图标按钮 `Radius.Full`（999），Basic 对话框 `Radius.Xl`（28），Panel 对话框 `Radius.Lg`（16），分组卡与主壳卡片 `Radius.Md`（12），输入框/提示条 `Radius.Sm`（8）或顶 4 底 0，Menu / Snackbar / Tooltip `Radius.Xs`（4）。
- 跨功能复用控件：`SettingsCardGroup`、`InlineBanner`、`IconLabel`、`WizardStepLayout`、`SegmentedGroup` 以及 `SettingRow` 族（`SettingSelect` / `SettingSwitch` / `SettingCheckBox` / `SettingActionRow`）。

#### 描边、分隔线与像素对齐

- 生产界面装饰描边与分隔线统一 **1 DIP**，严禁 **0.5 DIP**（由 `UiStyleContractTests.ProductionMarkup_DoesNotUseHalfDipStrokesOrDividers` 锁定）。输入边框 1 DIP，键盘焦点环 2 DIP（常驻预留厚度，聚焦无位移）。
- 描边复用 `Launcher.Border.Thickness.Default`，分隔线复用 `Dialog.Section.Divider`（`Border.m3-divider`）；保留 Avalonia 默认 `UseLayoutRounding` 以对齐整数物理像素。

### 2.6 动效数值

行为语义见[领域契约「设计系统」](../../CONTEXT.md#设计系统)与 [ADR 索引「动效与任务反馈」](adr/README.md#动效与任务反馈)。

- **Fluent 表面与空间动效**：时长收敛为 83ms（即时）/ 167ms（快速）/ 250ms（标准）/ 333ms（较大连续空间变化，如向导 333ms 两段顺序换页 ±14px，可中断），使用减速/加速/点到点曲线，不用弹跳或缩放。
- **M3 组件状态过渡**：在 `Grid.motion-shell.motion-enabled` 下采用 M3 标准曲线（`Standard` / `StandardDecelerate` / `StandardAccelerate`），状态层/描边/图标 100ms，开关滑移、箭头 180° 旋转、选中态与复选框 200ms；降动效时自动撤除。
- **入场一次性**：`MotionVisibility` 与 `MotionEntrance` 仅在真正显现时触发一次并自动摘除复位；降动效仅保留临时表面 ≤83ms 纯透明度变化与 indeterminate 进度条。
- **进度条厚度**：主界面 8px、Loading 4px、Snackbar 3px。

## 3. 组件规范

### 3.1 对话框家族

- 统一使用 `Controls.DialogSurface`：Basic 形态采用 `Radius.Xl`（28 DIP）+ `SurfaceContainerHigh`（动作按钮退出）；Panel 形态采用 `Radius.Lg`（16 DIP）+ `Dialog.Background`（56 DIP 标题行、✕ 关闭钮与发丝底带）。
- 短确认框最大宽 440 DIP，长说明确认框 540 DIP。
- **Fluent 动作顺序**：主执行动作在最左、安全动作（取消/关闭）在最右；非破坏性确认设默认按钮，破坏性确认不设默认按钮且初始焦点落于安全动作。

### 3.2 按钮、芯片与分段控件

- 语义类：`primary-action`（Filled）、`flat-action`（Filled Tonal：`SecondaryContainer`/`OnSecondaryContainer`）、`text-link`（Text）、`danger-action`（Error-filled）。
- **通用按钮（`Launcher.Component.Button.Theme`）**：40 DIP 最小高、`Radius.Full` 全圆胶囊、按压圆角微收至 12 DIP（M3 Expressive）、2 DIP 焦点预留、禁用 `0.38` 透明度；轻文本操作用 `QuietAction.Theme`（36 DIP），图标/关闭钮用 `IconButton.Theme`（36×36 正圆）。
- **筛选芯片（`FilterChip.Theme`）**：32 DIP 高，未选透明底 + 1 DIP `Outline`，选中 `SecondaryContainer`/`OnSecondaryContainer` + 前置勾选图标。
- **分段按钮（`Controls/SegmentedGroup`）**：2–3 项短标签互斥，1 DIP `Outline` 胶囊外框 + 1 DIP 竖分隔线，独立焦点层不参与测量。
- **主启动分体按钮（`GameOperationsSplitButtonTheme`）**：M3 Expressive 双段 2 DIP 间隙分离（外侧全圆、内侧 4 DIP 小圆角），展开时 `ChevronDown` 旋转 180°；Tab 单次停靠，Enter/Space 执行主动作，Alt+↓/F4 展开管理菜单。

### 3.3 表单、选择与菜单

- **布尔控件**：设置页统一用 M3 `ToggleSwitch.setting-toggle`（`SettingSwitch`：48×28 DIP 轨道 + 勾选旋钮）；日志导出与资源面板多选用自绘 MD3 `CheckBox.setting-checkbox`（18×18 / 2 DIP 描边 / 36 DIP 状态层）。
- **输入与下拉**：`TextBox.field-input`、`ComboBox`、`ColorPicker` 统一 **MD3 Filled**（`SurfaceContainerHighest` 底 + 顶 4 底 0 圆角 + 底部 1 DIP `Outline` / 聚焦 2 DIP `Primary` / 错误 2 DIP `Error` 指示线）；`SettingSelect` 保留前置勾选槽与色点。
- **弹出菜单**：`ComboBox`、`MenuFlyout`、`ContextMenu` 统一 **MD3 Menu**（`SurfaceContainer` 底、4 DIP 圆角、无外描边、`Elevation.Shadow.Menu`、满宽 40 DIP 项、`SecondaryContainer` 选中态、卸载项 `danger-menu-item`）。
- **滑块与色板**：视频音量 `Slider` 采用自绘 MD3 模板（4 DIP 轨 + 20 DIP 圆钮 + 36 DIP 光晕）；色板由 `RadioButton.color-swatch-button` 承载（36 DIP 命中区）。

### 3.4 进度条、Snackbar、标签与工具提示

- **线性进度条**：2024 MD3 风格（全圆端点、`SecondaryContainer` 轨道、确定态 4 DIP 间隙与终点圆点）。
- **Snackbar（`Border.toast-card`）**：`InverseSurface`/`InverseOnSurface`、4 DIP 圆角、无描边、`Elevation.Shadow.Snackbar`、`InversePrimary` 动作按钮；无自动消失倒计时条，仅执行中显示底部 3px indeterminate 条；关闭钮 ≥36 DIP。
- **NewsTabs / Banner / Tooltip**：资讯页签采用 MD3 Primary Tab（`Primary` + 3 DIP 顶圆角指示条 + 1 DIP 底线）；轮播点全圆胶囊，主壳卡片 12 DIP 圆角；Tooltip 用 `InverseSurface`/`InverseOnSurface`、4 DIP 圆角、12 DIP 常规字重、最大宽 320 DIP。

### 3.5 组件例外

- **日志查看器列表**：保留 Fluent 基础模板，仅做 Token 兼容。
- **隔离崩溃窗口（`Views/CrashReportWindow.axaml`）**：独立 Fluent 系统与 `Crash.*` 令牌，处于稳定冻结态（[ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md#窗口资源)）。

## 4. 表面规范

### 4.1 主窗口、标题栏与任务表面

- **标题栏**：白字 `Text.OnChrome` + 三段黑色渐变 scrim（`Color.TitleBar.Gradient`），产品名旁显示 `v{version}` 徽标，支持窗口拖动。
- **叠层 Z 序**：内容 → 设置（100）→ 对话框（200）→ 向导（500）→ 向导退出确认（501）→ Toast（1000），声明于兄弟节点使用点。
- **底部操作面板**：左右 40 DIP、底 24 DIP（隐藏状态行时按钮距底 40 DIP）；右侧 `GameOperationsSplitButton`（菜单向上右对齐 8 DIP 展开），左侧在开启游玩记录时显示 `PlayTimeButton`（悬停 167ms 展开今日时长）。
- **安装准备与任务悬浮卡片**：安装准备复用 `DialogSurface` Panel；执行与结果由主按钮上方 16 DIP、宽 320 DIP 的非模态 `GameTaskCard` 承接，不压缩壁纸与资讯区。

### 4.2 设置页

- **外壳与分组**：左侧全圆胶囊导航（`SecondaryContainer` 激活态），顶部标题与关闭 ✕ 垂直居中；6 分类（常规 / 游戏 / 下载与网络 / 外观 / 高级 / 关于）统一采用 `SettingsCardGroup`（无边框 12 DIP `SurfaceContainerLow` 卡片 + 1 DIP 缩进分隔线），底栏固定跨分类保存/取消与保存中进度。
- **设置行**：`SettingRow` 最小高 52 DIP，窄幅自动竖排且不重建控件；纯导航单动作行用 `SettingActionRow`（前置图标 + 右侧 `ChevronRight`），执行/危险操作保留显式按钮；内联反馈统一 `InlineBanner`。
- **分类结构**：
  - **游戏**：游戏文件 → 游玩记录 → 当前安装维护（展示已保存目录，草稿未保存时禁用并说明）→（Linux）兼容运行环境。
  - **下载与网络**：下载（下载源、限速）→ 网络（代理、HTTP/2、网络诊断）。
  - **外观**：主题与动效 → 背景（缩略图、媒体选择、「下一张壁纸」、视频音量/静音）→ 主题配色 → 默认折叠的独立「高级配色」卡（不入草稿、收起归还焦点）。修改即时预览到主窗口。
  - **高级**：诊断 → 网络兼容（允许本机或内网地址）→ 数据与恢复（数据目录、配置迁移、重置）。
  - **关于**：顶部 `SurfaceContainer` 身份卡（56 DIP 图标、版本与构建时间、常用操作）→ 链接 / 贡献者 / 特别感谢（64 DIP 双行）/ 默认折叠构建信息 / 法律信息；12 月 8 日彩蛋期产品名支持 5 连击祝福并追加彩蛋壁纸署名。

### 4.3 首次设置向导

- 920×480 DIP 模态 `DialogSurface` 五段结构：全幅头部（标题 + 步骤计数 + `wizard-skip` + 七段进度轨）→ 1 DIP 分隔线 → 860 双栏舞台（300 左引导 + 32 间距 + 528 右卡片）→ 1 DIP 分隔线 → 全幅动作带（上一步在左、下一步/完成在右，`MinWidth` 100）。
- 七步顺序：欢迎（只读五项概览）→ 语言 → 协议（`AgreementScrollViewer` 唯一滚动区，滚动到底解锁勾选）→ 游戏路径 → 下载源 → 代理 → 复核。显示前固定落默认种子色；协议更新模式仅展示协议单步。

### 4.4 资源面板、日志、游戏报告与崩溃窗口

- **资源面板**：`DialogSurface` Panel 外壳，UID 单卡三态、分段来源（独立焦点层）与复选框草稿保护。
- **日志查看器与导出**：仅保留日志查看器与导出对话框。
- **游戏报告**：`DialogSurface` Panel 外壳并注册模态栈，含累计概览、24h/7d/30d 分段切换、柱状图、折叠时长明细、近期任务与两步清空确认。
- **崩溃窗口**：独立进程承载，700 固定宽、中性冷灰蓝 Fluent 表面、默认折叠技术详情，动作带为「打开日志目录 / 复制详情 / 退出启动器」。

## 5. 主题与壁纸

- 主题支持 System / Light / Dark；**不提供 Windows 高对比度变体**，可读性由 AA Token 契约承担（已接受风险 `AUD-UI-001`，见[审计台账](../../CODEBASE_AUDIT.md)）。
- 视频背景绘于覆盖层下方，首帧前与失败时回退内置静态壁纸（12 月 8 日切彩蛋壁纸），降动效停于首帧静帧，处于稳定冻结态。

## 6. 动态配色设置项

外观「主题颜色」提供 3 项动态配色设置（即时预览并纳入草稿事务）：

| 设置项 | 选项 | 默认 | 说明 |
| --- | --- | --- | --- |
| 取色算法 | M3（Celebi+Score）/ Octree / Wu / Wsmeans | M3 | 仅作用于壁纸模式种子提取 |
| 配色变体 | TonalSpot / Vibrant / Expressive / Fidelity / Content / Monochrome / Neutral / Rainbow | TonalSpot | 控制种子到 M3 色阶的风格 |
| 中性色 | 品牌蓝调（固定）/ 种子跟随 | 品牌蓝调 | 选「种子跟随」时展示条件提示 |

## 7. 无障碍

- **WCAG AA 对比度**：正文 ≥4.5:1、UI 组件 ≥3:1，由 `DesignTokenContrastTests` 与 `MaterialSchemeGeneratorTests`（8 变体 × 7 种子 × 双主题 × 双中性策略）自动守护。
- **豁免区（须人工走查复核）**：自绘标题栏文字、标题栏 `chrome` 按钮、右侧社交列、底栏渐变/scrim 上的 `on-dark` 文字；豁免前提是叠加最小 scrim 保障任意壁纸可读。
- **键盘与焦点**：全表面支持 Tab 序与仅键盘可见焦点环（全局清空框架 `FocusAdorner`）；覆盖层启用 `OverlayFocusBehavior` 焦点陷阱；实心主/危险按钮内部焦点用 `OnPrimary`/`OnError`，动态表面对比不足 3:1 时回退 `OnSurface`。

## 8. 组件走查与验收

- **自动化门禁**：`UiStyleContractTests`、`DesignTokenContrastTests`、`MaterialSchemeGeneratorTests`、`UiAccessibilityContractTests`、`HeadlessTests`、`Test-LocalizationContract.ps1` 与 `pwsh ./verify.ps1`。
- **人工走查**：见[设计走查清单](design-walkthrough-checklist.md)，覆盖真实 DPI、多屏切换、任意壁纸 scrim 可读性与完整键鼠路径。

## 9. 有意搁置（Don't-do 清单）

- OS 独立字体缩放的全应用自动缩放矩阵。
- Windows 高对比度主题变体（已接受风险 `AUD-UI-001`）。
- 日志查看器列表视觉重设计（仅保持 Token 兼容）。
- 外部设计工具（如 Figma）自动同步。
- 主壳首页与底栏整体形态重设计。

## 10. 维护约定

本规范为活文档：视觉与组件规格变更随 PR 同步更新本文件与走查清单，常规调整不新增微型 ADR（见 [ADR 索引](adr/README.md)）。

## 11. 实施现状

| 范围 | 状态 | 依据 |
| --- | --- | --- |
| 底座与 Token | M3 / M3 Expressive 语义 + FluentTheme；`Launcher.*` 十二家族；AA 契约；动态配色（稳定冻结） | §2、§7 |
| 跨功能共享组件 | 全圆胶囊按钮、MD3 Filled 输入/下拉、MD3 Menu/Switch/CheckBox/Slider/ProgressBar/Snackbar；1 DIP 描边 | §2.5、§3 |
| 主壳与任务界面 | 稳定操作面板、双段分离 `GameOperationsSplitButton`、安装准备对话框、非模态 `GameTaskCard`、`PlayTimeButton` | §4.1 |
| 设置页与关于 | 双栏无边框 `SurfaceContainerLow` 分组卡、草稿事务与维护目标、网络兼容、关于身份卡与 12 月 8 日彩蛋 | §4.2、ADR-060 |
| 对话框与向导 | `DialogSurface`（Basic 28 / Panel 16）与 Fluent 动作序；七步双栏向导含协议同意与欢迎页 | §3.1、§4.3、ADR-058 |
| 资源面板 / 游戏报告 / 日志 | MD3 资源面板草稿保护；独立游戏报告覆盖层；日志查看器与导出 | §4.4、ADR-062 |
| 崩溃窗口 | 独立 `Crash.*` Fluent 系统，隔离报告进程承载（稳定冻结） | §3.5、§4.4、ADR-062 |
