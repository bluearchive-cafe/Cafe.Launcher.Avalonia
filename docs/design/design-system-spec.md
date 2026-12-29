# Cafe Launcher 设计系统规范（Design System Specification）

> 状态：**现行设计规范**。§1–§10 是现行规则，§11 是实施现状；历史决策脉络与替代关系见 [ADR 索引](adr/README.md)。
>
> 分工：视觉数值、组件与表面规格归本文件；界面行为语义（模态交互权、ESC、动效模式）归 [CONTEXT.md「设计系统」](../../CONTEXT.md#设计系统)；XAML 与样式写法归[开发规范 §4](../../PROJECT_CONVENTIONS.md#4-xaml-与视觉规范)。

---

## 1. 设计原则

1. **壁纸优先**：主壳身份 = 动态壁纸画布 + 悬浮信息层（M3 表面语义）。任何改动不得牺牲壁纸表现力，壁纸区域文字以最小 scrim 保证可读（见 §7 豁免区）。
2. **M3 语义、Fluent 底座**：Material Design 3 是规范与语义模型（tokens、色阶、形状字阶动效）；Avalonia FluentTheme 是实现底座；**不引入 Material.Avalonia**（其为 M2 世代，无 HCT/动态色，主题系统已 Obsolete）。
3. **全 token 化**：视图 XAML 只允许引用 `Launcher.*` token；原始色值、裸间距/圆角只允许出现在 `App.axaml` 定义处（`UiStyleContractTests` 锁定）。**唯一豁免（[ADR-020](adr/ADR-020-崩溃窗口独立Fluent设计系统.md)）**：崩溃窗口 `Views/CrashReportWindow.axaml` 使用自带的 `Crash.*` 令牌，原始值就近定义在自身 `Window.Resources`——隔离报告进程（`CrashReportApp`）没有 `App.axaml`。
4. **离线自包含**：动态色在本地生成（壁纸取色、M3 scheme 计算均无网络/遥测）。
5. **功能与阅读优先**：保留业务行为、动态主题设置、风险确认与恢复指导；通过留白、字重和分组建立层级，删除重复说明，不使用中点作为普通 UI 分隔符。
6. **契约优先、分阶段演进**：AA 对比度、token 存在性、覆盖层 Z 序由测试锁定；视觉变化按 P1（token 体系）→ P2（组件）→ P3（表面）落地，每阶段可独立验收回退。

## 2. Token 体系

### 2.1 命名与引用

- 格式：`Launcher.<Family>.<Role>[.<State>]`，点分层、字符串键、PascalCase 段。示例：`Launcher.Color.Primary`、`Launcher.Spacing.Md`、`Launcher.Motion.Duration.Normal`、`Launcher.Elevation.Shadow.Md`。不设别名层，全部消费方与 `UiStyleContractTests` 同步。
- 引用规则：**静态 token 一律 `{StaticResource}`**；仅主题变体/运行时覆盖（scheme 角色、Dark/Light 分档）用 `{DynamicResource}`。
- 原始色值只允许出现在 `App.axaml` 的 token 定义处。阴影值集中在 `Launcher.Elevation.Shadow.*`，样式通过 `BoxShadowsExtension` 将字符串资源解析为 `BoxShadows`，见 `Views/Styles/DialogSurface.axaml`。

### 2.2 家族清单

| 家族 | 内容 | 示例 |
|---|---|---|
| `Launcher.Color.*` | M3 scheme 角色（primary/secondary/tertiary + containers + surface/outline/error 族）+ 业务语义色（Success/Warning/Info）+ 主题无关特殊色（Chrome/Overlay/scrim/媒体占位） | `Color.Primary`、`Color.OnPrimary`、`Color.PrimaryContainer`、`Color.Surface`、`Color.Outline`、`Color.Danger`、`Color.Success`、`Color.Overlay.Scrim` |
| `Launcher.Text.*` | 应用文本专用角色（Primary/Secondary/Body/Link/OnChrome/OnDark/Placeholder 等） | `Text.Primary`、`Text.OnChrome` |
| `Launcher.Spacing.*` | 间距 0/4/8/12/16/20/24/32/40 全档（Double，含 `Spacing.None`=0、`Spacing.Xxl`=24）+ 通用 `Spacing.Thickness.*`（含 `Horizontal.Md/Lg`、`Right.Sm`、`Compact`、`Row`、`Pill` 共享内缩/边距） | `Spacing.Md`、`Spacing.Thickness.Lg` |
| `Launcher.Radius.*` | 目标字阶 0/4/8/12/16/28/999（`None/Xs/Sm/Md/Lg/Xl/Full`）；Basic 对话框采用 `Radius.Xl`（28），Panel 对话框采用 `Radius.Lg`（16），页面内分组与内容卡片统一 `Radius.Md`（12），通用按钮与图标按钮采用 `Radius.Full` | `Radius.None`、`Radius.Md`、`Radius.Xl`、`Radius.Full` |
| `Launcher.Typography.*` | M3 桌面 6 档字阶（Label.Md 12 / Body.Sm 13 / Body.Md 14 / Title.Md 16 / Headline.Md 18 / Display 22）+ 字重 + 字体族 + `LetterSpacing.Lg` | `Typography.FontSize.Body.Md`、`Typography.FontWeight.Strong`、`Typography.FontFamily.Monospace` |
| `Launcher.Icon.*` | 图标尺寸 16/18/20/24（`Sm/Md/Lg/Xxl`） | `Icon.Md` |
| `Launcher.Control.*` | 控件高度/宽度（Setting36/Dialog40/Launch56/Field40/Chip32/Swatch28 等，全量对齐 4dp 网格） | `Control.Height.Setting` |
| `Launcher.Layout.*` | 视口级布局常量（banner 高 220、news 视口 184、日志窗 720×592 等） | `Layout.Banner.Height` |
| `Launcher.Motion.*` | 时长/缓动/偏移（见 §2.7） | `Motion.Duration.Normal` |
| `Launcher.Elevation.*` | 模态/浮层阴影（`Elevation.Shadow.Dialog`、`Elevation.Shadow.Menu`、`Elevation.Shadow.Snackbar`，经 `BoxShadowsExtension` 解析） | `Elevation.Shadow.Dialog` |
| `Launcher.StateLayer.*` | `Selected` 24% + `Disabled.Content` 38%（悬停/按压由 `MaterialSchemeGenerator` 预混画刷表达）；**消费纪律（统一-0921）**：样式/视图/控件的 `Opacity` 只允许结构性 `0`/`1` 或引用本族 | `StateLayer.Selected`、`StateLayer.Disabled.Content` |
| `Launcher.Border.*` | 边框厚度刻度（Default 1 / Focus 2，2026-08-26 补录） | `Border.Thickness.Default` |
| `Launcher.Component.*` | 组件专属覆盖（Toast 宽度、对话框标题高度等） | `Component.Toast.Width` |

### 2.3 语义层级

- **Primitive**（原始刻度：色值、间距、字号、时长）→ **Semantic**（角色：`Color.Primary`、`Text.Secondary`、`Radius.Md`）→ **Component**（组件专属：`Component.Toast.Width`）。
- Light/Dark：由 `ResourceDictionary.ThemeDictionaries` 承载每变体值（沿用现状）；**scheme 角色（Primary/Container 族）由运行时按主题模式与 DynamicScheme 覆盖**——XAML 中声明值仅为占位/回退。

### 2.4 色板与动态色（Q13/Q17/Q23/Q24）

```text
壁纸/系统/自定义 种子 ──取色算法──┐
（算法：Octree[保留] / Celebi+Score[默认] / Wu / Wsmeans）
                                 └──> 种子色 ──配色变体（Variant）──> 完整 M3 DynamicScheme
                                  （TonalSpot[默认]/Vibrant/Expressive/Fidelity/Content/Monochrome/Neutral/Rainbow，共 8 变体）
                                                                          │
                                                     ┌────────────────────┴────────────────────┐
                                    中性色策略=品牌蓝调（默认）                中性色策略=种子跟随
                                    surface/outline 用固定 token 值        surface/outline 由 neutral/neutralVariant 生成
                                                                          （tone 档位固定，仅色相随种子→对比度仍安全）
```

- **角色集**：primary/secondary/tertiary + 各自 `On*`/`*Container`/`On*Container`（`PrimaryContainer`/`OnPrimaryContainer` 于 2026-08-26 补齐，占位+运行时覆盖）；surface 族（`Surface`/`SurfaceContainerLow`/`SurfaceContainer`/`OnSurface`，2026-12-28 补齐 `SurfaceContainerLow`/`SurfaceContainer` 供无边框 M3 色调分组容器与身份卡使用，品牌蓝调使用校准蓝灰色阶，种子跟随直接映射 `DynamicScheme` 对应角色）、outline 族、error 族（映射现有 Danger/DangerSoft/危险图标底）；业务色 Success/Warning/Info（Toast 等，不参与动态色）。**落地范围声明**：`SurfaceVariant`/`OutlineVariant` 由业务 token 承担（hairline 用 `Color.Card.Border`，ADR-013 M3 修正 2）；可见实心表面 = 对话框覆盖层的**表面配色族** `Dialog.Background/Header/Footer/Close.Hover/Close.Pressed`（`Header` 仅供首次设置向导自绘头部使用）（品牌蓝调时五键恒复位为声明默认值，种子跟随时整套随 scheme 中性表面梯度染色——Background/Header/Footer=`SurfaceContainerHigh`，Close.Hover/Pressed 为 `OnSurface` 的预混状态层；2026-08-28 由仅 `Dialog.Background` 扩展为全族并防残留——Q13/Q23 两决策合流）；`Surface/OnSurface/Outline` 保留为语义角色（`Outline` 由 `dialog-card` 的 1 DIP 装饰描边使用；`Surface/OnSurface` 为未来表面预留）。
- **on-color 按亮度计算**（P1 必修）：`Launcher.Color.OnPrimary` 不硬编码白；按背景色相对亮度选黑/白（浅种子时用深 on-color），写入 `ColorUtils` 并测试锁定。
- **选中容器三态前景**：`OnSecondaryContainer`、`.Hover`、`.Pressed` 分别与 `SecondaryContainer` 同状态配对。保留方案原前景；若该状态不足 4.5:1，先回退同方案 `OnSurface`，仍不足时选对比度更高的纯黑／白。背景继续按方案原前景预混 8%／16%，避免修复文字时改变状态层强度；每次主题／策略切换重建全部配对。
- **实现**：`ThemeApplier.ApplyScheme`（`Services/ThemeApplier.cs`）接收 seed/variant/theme/neutralStrategy 并原位覆盖资源画刷；`MaterialColorMapper`（`Helpers/MaterialColorMapper.cs`）承载 ArgbColor↔Avalonia Color/Brush 转换；`MaterialSchemeGenerator`（`Services/MaterialSchemeGenerator.cs`）基于 `Shirasagi0012.MaterialColorUtilities` 核心包（不引入第三方 Avalonia Token 集成包，固定 `Spec2021 × Platform.Phone`）生成 8 变体方案；`ColorUtils`（`Helpers/ColorUtils.cs`）负责颜色解析、明暗调整与前景对比度计算。`Launcher.Color.Info` 为固定业务色，不随动态色漂移；主题模式切换时按 `ActualThemeVariant` 重放 scheme。

- （2026-11-07）`ThemeApplier` 原位更新已有方案画刷时同时同步 `Color` 与 `Opacity`，保留画刷实例；生成颜色中的 alpha 不再乘以静态占位画刷的旧透明度。`Primary.Soft` 的有效 alpha 为 `0x24`（约 14%），分段按钮、设置下拉和其他消费者共用该修正；`Primary.Border` 与 `FocusRing` 同样不保留过时的额外透明度。

### 2.5 字阶与字体（Q14，2026-12-28 修订）

| M3 角色 | 字号 | 字重 | 用途映射 |
|---|---|---|---|
| Display | 22 | SemiBold | 向导步骤标题、卸载大号指标、游戏报告总计时 |
| Headline.Md | 18 | SemiBold | Basic 对话框标题、分类/设置窗口标题、关于产品名、UID 展示值 |
| Title.Md | 16 | SemiBold | Panel 对话框标题、`titlebar-brand`、主启动分体按钮、进度标题 |
| Body.Md | 14 | Normal/SemiBold | 正文、设置行标题、分组标题、按钮与输入控件 |
| Body.Sm | 13 | Normal | 次要说明（`caption`）、轻操作标签、芯片文本 |
| Label.Md | 12 | Normal/SemiBold | 状态 chip、标题栏版本徽标、工具提示、卸载步骤编号 |

- 字体栈：`Noto Sans`（若系统可用/安装）→ `Segoe UI` → `Microsoft YaHei`（CJK 回退）→ `sans-serif`；等宽 `Consolas`。沿用 `Shell.FontFamily` 机制；**不内嵌字体文件**（Q14-a）。
- 收敛为 **M3 桌面 6 档字阶**（`12 / 13 / 14 / 16 / 18 / 22`），移除重复键 `Label.Sm` 与 1px 碎步档（`Body.Lg=15`、`Title.Lg=17`、`Headline.Lg=19`）；等价文本样式类（`panel-title`/`section-title`/`group-title`/`wizard-welcome-name` 与 `dialog-title`/`category-title`/`about-product-name`）在 `MainWindow.Styles.axaml` 合并维护。

### 2.6 尺寸与形状

- 间距与内边距全面对齐 **4dp 网格**：基础刻度 0/4/8/12/16/20/24/32/40（含 `Spacing.Xxl=24` 与共享 `Spacing.Thickness.Horizontal.*`/`Compact`/`Row`/`Pill`）；消除零散非 4dp 组件内边距（如 6/9/10/13/14/18/28/58 等，主启动分体钮对齐 56 DIP + 192 DIP、Basic 对话框对齐 24 DIP 内边距）。
- 圆角目标字阶：0（None）/ 4（Xs）/ 8（Sm）/ 12（Md）/ 16（Lg）/ 999（Full）。对话框外壳复用 `Radius.Lg`（16）；页面内分组与内容卡片统一为 12 DIP 无边框 `SurfaceContainerLow` 色调卡（`Border.dialog-card`、`Border.settings-section-card`、`Border.wizard-panel`、`Border.uninstall-directory`）；独立浮层/Toast 保留 `Card.Border` 描边。
- 图标 16/18/20/24（`Sm/Md/Lg/Xxl`）；控件高度 Setting36/Dialog40/Launch56/Field40/Chip32/Swatch28/DialogTitle56（[ADR-050](adr/ADR-050-跨功能共享组件视觉基准.md)）；所有筛选芯片（含日志级别筛选）统一使用 32 DIP（`Height.Chip`）。
- **跨功能统一复用控件（2026-12-28）**：
  - `Controls/SettingsCardGroup`：封装设置页 20 处重复分组标题 + 无边框色调卡 + 可选描述/页脚。
  - `Controls/InlineBanner`：统一原 `dialog-alert`、`info-strip`、`settings-inline-banner` 为单一四语义（Neutral/Info/Warning/Danger）8 DIP 圆角 + 12 DIP 内边距提示条。
  - `Controls/IconLabel`：封装跨视图高频重复的水平图标 + 文本按钮内容（`button-content`）。
  - `Controls/WizardStepLayout`：封装设置向导 7 步统一左引导 + 右卡片双栏舞台。
  - `DialogSurface` 默认自带 24 DIP（`Spacing.Thickness.Xxl`）视口外边距；全应用 1 DIP 分隔线统一复用 `Dialog.Section.Divider`（`Border.m3-divider` 族）。

#### 描边、分隔线与像素对齐

- 生产界面的装饰描边和分隔线统一为 **1 DIP**，不得使用 **0.5 DIP**。输入边框为 **1 DIP**，键盘焦点环为 **2 DIP**。本规则适用于线宽、单边边框厚度和用作分隔线的元素宽度或高度。字距按字阶规范，透明度按状态层规范。
- 主界面完整描边复用 `Launcher.Border.Thickness.Default`，顶边分隔复用 `Launcher.Component.Dialog.Footer.BorderThickness`，向导和卸载的水平分隔线复用 `Launcher.Component.Wizard.Divider.Height`。独立崩溃窗口使用本地 `Crash.*` 令牌。
- 保留 Avalonia 默认的 `UseLayoutRounding`。DIP 是逻辑单位，1 DIP 在 150% 缩放时取整前对应 1.5 个物理像素。验收时检查静止状态下直边的边界坐标是否落在整数物理像素上，并复核实际截图。无头回归测试 `Visual_DecorativeBordersAndDividers_SnapToDevicePixels` 覆盖 100%、125%、150%、175%、200% 显示缩放。
- `UiStyleContractTests.ProductionMarkup_DoesNotUseHalfDipStrokesOrDividers` 检查生产 XAML 的描边和分隔线尺寸，包括直接赋值与资源引用。用普通元素绘制分隔线时，以含 `divider` 或 `separator` 的类名标识用途，便于检查其宽度和高度。

### 2.7 动效

- 本节旧有 M3 数值已由 [ADR-016](adr/ADR-016-Fluent动效层.md) 取代；视觉层继续使用 M3 语义，行为型动效改用 Windows Fluent 原则并映射为 Avalonia 资源。动效模式与家族的行为语义见 [CONTEXT.md「设计系统」](../../CONTEXT.md#设计系统)。
- 时长收敛为 83ms（即时反馈）/ 167ms（快速转换）/ 250ms（标准转换）；仅较大的连续空间变化允许 333ms。进入、退出和点到点移动分别使用 Windows 减速、加速与点到点语义曲线，不再使用 `ExponentialEaseOut/In`。
- 动效家族统一为即时反馈、内容切换、空间连续、临时表面与重要完成。常规控件不缩放、不弹跳；模态表面只移动外壳一次，内部内容不重复移动；自动轮播只淡化。向导步骤切换属空间连续家族的方向变体：以空间档 333ms 对半分做顺序两段换页（先退出加速淡出、后进入减速滑入 ±14px；入场前以起势帧消化布局、收尾留缓冲再结算，换页墙钟约 370ms），由后置代码编排并可中断（ADR-017）。
- **组件标准 Material 3 动效（2026-12-29 增补）**：交互组件的状态过渡采用标准 Material 3 曲线（`Launcher.Motion.Easing.Standard` = `0.2, 0, 0, 1`、`StandardDecelerate` = `0, 0, 0, 1`、`StandardAccelerate` = `0.3, 0, 1, 1`）与时长（`Short2Duration` = 100ms 状态层/描边/图标淡入、`Short4Duration` = 200ms 开关滑移与变径/折叠箭头与下拉箭头 180° 旋转/分段与导航选中/复选框填充），全部限定在 `Grid.motion-shell.motion-enabled` 下，降动效时自动撤除过渡并瞬时切换。覆盖按钮/图标按钮/分体按钮/筛选芯片/链接、M3 开关（`ToggleSwitch.setting-toggle`，拖拽态禁用滑移过渡）、复选框、折叠面板（`Expander` 箭头旋转 + `CrossFade`）、设置导航胶囊项、分段按钮、输入框/下拉框/菜单项、色板、滑块与资源状态芯片。
- `Full` 始终启用完整动效，`System` 跟随系统动画开关，`Reduced` 关闭空间移动、自动轮播和大面积淡化，仅允许临时表面保留最多 83ms 的纯透明度变化。**显式豁免（审计-0828）**：Fluent 基础模板内建的 indeterminate 进度条循环（`LoadingOverlay`、Toast 操作进度条与设置保存进度条）在 Reduced 下保留——“进行中”语义必需，且无空间位移或大面积淡化；如未来需要更强降级，应替换为静态“进行中”呈现而非直接隐藏。
- 动画始终以最新状态为准且不得排队。连续容器变化无法保持流畅或正确中断时，降级为交叉淡化或立即切换。
- 入场锚点一次性：叠层（`MotionVisibility`）与常驻内容（设置分类、Toast 卡片，`MotionEntrance`）的 `motion-enter` 只在打开/显现时挂上，并在对应时长（快速或标准档）后由后置代码摘除。锚点只在控件真正呈现后挂上：叠层首次打开时若让可见性与锚点同批次生效，样式动画会随首次布局直接跳到终态（实测 scrim 与表面都不动），因此 `MotionVisibility` 在首次呈现前先跑一遍布局再挂类；常驻内容的触发若发生在控件仍被隐藏时（启动时默认分类、叠层尚未打开），直接丢弃本次入场、等下一次触发——Avalonia 不为 `IsEffectivelyVisible` 发属性通知，无法在转为可见时补挂。摘除时同步复位 `Opacity` 与既有 `TranslateTransform` 位移，防止动画未渲染即被摘除后内容停留在不可见状态。此后运行期重开动效偏好只恢复后续动画能力，不得让已显示内容重播入场；Reduced 档打开的表面也不携带锚点。
- 进度条厚度：主界面 `Component.Progress.Bar.Height` = 8px、Loading = 4px、Toast = 3px（M3 LinearProgressIndicator 4dp；主进度条 8px 为产品加粗值，记录性偏差）。

## 3. 组件规范

- **2026-12-29 MD3 / M3 Expressive 形态升级**：
  - **表面与反色角色补齐**：补齐 `SurfaceContainerHigh`、`SurfaceContainerHighest`（供 Basic 对话框与 MD3 Filled 输入框/下拉框使用，BrandBlue 与 SeedFollowing 双策略同步覆盖）、`InversePrimary`（及其 `.Hover`/`.Pressed` 与 `InverseSurface.Hover/Pressed`）及 `Snackbar.Info/Success/Warning/Danger`（在 `InverseSurface` 上满足 AA ≥3:1 的语义图标色）；`Button.Flat.Hover/Pressed` 在 BrandBlue 与 SeedFollowing 下统一改用中性 `OnSurface` 状态层（8% / 12%）。
  - **通用按钮与动作**：`Launcher.Component.Button.Theme` 升级为 MD3 全圆胶囊（`Radius.Full`）+ **Filled Tonal**（`SecondaryContainer`/`OnSecondaryContainer`，键盘焦点用 `OnSecondaryContainer`）+ M3 Expressive 按压微收圆角（`12 DIP`，动效开启时经 `CornerRadiusTransition` 过渡）+ MD3 禁用透明度（`0.38`）；`QuietAction.Theme` 升级为 MD3 Text Button（`Primary` 前景 + `Primary.Soft` 悬停）；`IconButton.Theme` 全部升级为正圆（`Radius.Full`），`GameTaskCard` 紧凑图标按钮扩至 `32×32 DIP`；`FilterChip.Theme` 升级为未选中透明底 + 1 DIP `Outline` 描边、选中 `SecondaryContainer`/`OnSecondaryContainer` + 前置 `Check` 图标；`Segmented` 外框改用 `Outline`，选中态升级为 `SecondaryContainer`/`OnSecondaryContainer` 并补齐选中悬停/按压态。
  - **M3 Expressive 启动分体按钮**：`GameOperationsSplitButtonTheme` 改为双段 2 DIP 间隙（`Launcher.Spacing.Xxs`）分离结构，外侧全圆、内侧 4 DIP 小圆角（菜单展开时尾部段收圆为 28 DIP），右侧图标改为 `ChevronDown` 并随展开旋转 180°。
  - **表单与选择控件**：`TextBox.field-input`、`ComboBox`、`ColorPicker` 统一采用 **MD3 Filled** 风格（`SurfaceContainerHighest` 底 + 顶 4 / 底 0 圆角 + 底部 1 DIP `Outline` / 悬停 `Text.Primary` / 聚焦 2 DIP `Primary` / 错误 2 DIP `Error` 活跃指示线）；`ComboBox` 弹窗、`MenuFlyout`、`ContextMenu` 统一为 **标准 MD3 Menu**（`SurfaceContainer` 底 + 4 DIP 圆角 + 无外描边 + `Elevation.Shadow.Menu` + 上下 8 / 左右 0 内边距 + 满宽矩形项 + `SecondaryContainer` 选中态）；`CheckBox` 自绘 MD3 模板（18×18 / 2 DIP 圆角 / 2 DIP 描边 / 36 DIP 圆形状态层 / 2 DIP 焦点环 / indeterminate 态）；`Switch` 补齐按压旋钮放大（24 DIP）与圆形状态层光晕；`Slider` 自绘经典 MD3 模板（4 DIP 圆角轨 `Primary`/`SecondaryContainer` + 20 DIP 实心圆钮 + 36 DIP 状态层光晕）。
  - **进度条、对话框、Snackbar 与主壳卡片**：`ProgressBar` 自绘 **2024 MD3 线性进度条**（全圆胶囊端点 + `SecondaryContainer` 轨道 + 确定态 4 DIP 间隙与 4 DIP 终点小圆点）；`DialogSurface` Basic 形态升级为 `Radius.Xl`（28 DIP）+ `SurfaceContainerHigh`，Panel 形态维持 `Radius.Lg`（16 DIP）+ `Dialog.Background`；`Border.toast-card` 升级为 **MD3 Snackbar**（`InverseSurface`/`InverseOnSurface` + 4 DIP 圆角 + 无描边 + `Elevation.Shadow.Snackbar` + `InversePrimary` 文本动作按钮）；`NewsTabs` 升级为 **MD3 Primary Tab**（未选中 `Text.Secondary`、选中 `Primary` + 3 DIP 顶部圆角指示条 + 1 DIP 底部分隔线）；`Banner` 指示点改为全圆胶囊（`999`），主壳资讯卡/公告卡/轮播外框圆角统一为 `Radius.Md`（12 DIP）。

### 3.1 对话框家族 v2（ADR-015）

唯一载体 = `Controls.DialogSurface` TemplatedControl，视觉契约集中于 `Views/Styles/DialogSurface.axaml`。Basic 和 Panel 的标题行共用对话框表面背景，只显示标题；Panel 保留关闭命令对应的 ✕，Basic 通过动作按钮退出。版本、目标和警示等必要信息放在正文。Panel 保留 56 DIP 标题行、滚动正文和含左辅助槽的发丝底带；无标题的 Panel 由内容自管布局（设置和首次设置向导等）。组件共用 16 DIP 外圆角及双层阴影；关闭矩阵、动效与自适应尺寸详见 ADR。

短文案确认框（重置设置、停止下载、放弃更改、退出向导）宽度上限为 440 DIP，正文上下分别留 8 DIP 和 12 DIP。修复、切换下载源和下载中退出的确认框宽度上限为 540 DIP，为较长的说明或操作按钮留出空间。正文随语言与文字大小换行。

### 3.2 按钮与动作

- 既有 class 选择器**一律保留**：`Button.primary-action`/`flat-action`/`danger-action`/`text-link`/`icon-link`/`icon-button`、`Border.*card`、`ListBox.settings-navigation` 等（headless 测试与视图依赖此兼容面）。
- 按钮四型 M3 映射：`primary-action`→filled；`flat-action`→中性 filled/tonal（跨功能共用）；`text-link`→text；`danger-action`→error-filled。共享模板 `LauncherBorderButtonTemplate` 保留，标准操作通过 `Launcher.Component.Button.Theme` 复用几何与中性外观（[ADR-050](adr/ADR-050-跨功能共享组件视觉基准.md)）。
- 低强调文本操作复用 `Launcher.Component.QuietAction.Theme`：跳过、修改等次级入口保留各自语义 class 与自动化名称，统一使用 36 DIP 最小命中高度、8 DIP 内缩、2 DIP 焦点预留和 Content.Row 状态层；页面不得分别复制这组几何与状态样式。
- 图标与关闭按钮复用 `Launcher.Component.IconButton.Theme`：`dialog-close`、`toast-close`、`icon-button`、`social-chip` 与 `chrome` 统一复用 `LauncherBorderButtonTemplate`、36×36 DIP 标准命中区、8 DIP 圆角、2 DIP 透明焦点预留及悬停/按下/焦点/禁用态；各语义类仅覆写紧凑尺寸或所在表面的专属前景/状态底色（如 `Dialog.Close.Hover/Pressed` 与标题栏 `OnChrome`/`Chrome.Hover`）。
- 切换型筛选芯片复用 `Launcher.Component.FilterChip.Theme`：`filter-tab` 统一复用 `LauncherBorderButtonTemplate`、2 DIP 焦点预留与禁用态，未选中态使用中性按钮状态层（`Button.Secondary.Hover/Pressed`），选中态（`.active`）使用 `Primary`/`OnPrimary` 与 `OnPrimary` 焦点描边。
- 依据 [ADR-050](adr/ADR-050-跨功能共享组件视觉基准.md)：`Launcher.Component.Button.Theme` 负责 40 DIP 标准最小高度、80 DIP 动作最小宽度、14 DIP 字号、8 DIP 圆角、居中、2 DIP 透明焦点预留，以及中性次要操作的悬停/按下/禁用与键盘焦点状态。主/次/危险类仅选择语义，`flat-action`、`wizard-action`、`toast-primary-action`（叠加 `primary-action`）与 `toast-secondary-action` 不再各自复制交互态，`dialog-action` 保留兼容尺寸入口，`confirm-dialog-action` 保留调用和自动化标记。
- 次要操作共用不透明的 `Launcher.Color.Button.Secondary.Background/Hover/Pressed`。BrandBlue 使用固定中性底，SeedFollowing 使用方案的 `SurfaceContainerHighest`；hover/pressed 以当前中性前景预混 8%/16%，三态在每次主题应用时一起重建。`Dialog.Action.Background` 同步为兼容底色。
- 设置、资源面板、确认框、向导和 Toast 复用同一角色。Toast 与显式 compact 操作保留 36 DIP 紧凑密度；主界面任务区 48/58 DIP 尺寸和布局保持现状。按钮采用 `MinHeight`，文字放大与长文案自然增高。
- 键盘焦点只改描边颜色；禁用仍保留 2 DIP 厚度，不因取焦或禁用改变几何。中性焦点在表面、字段与次要操作三态上满足 3:1；实心主操作/危险操作用 `OnPrimary`/`OnError`。跨场景实际渲染与动态方案对比度分别由 `ActionButtonThemeHeadlessTests`、`MaterialSchemeGeneratorTests` 守护。
- 崩溃窗口继续使用独立 `Crash.*` 与本地模板，映射同一 40 DIP 操作高度、14 DIP 正文、8 DIP 控件/16 DIP 面板圆角及键盘焦点规则，不引入 `Launcher.*` 或正常 DI 依赖。

### 3.3 设置行与表单控件

- 设置行与表单行的控件语义：
  - **设置页布尔选项（2026-12-28 修订）**：虽保持事务式批量保存（底栏保存/取消 + 脏态确认），设置页内的布尔选项统一采用 M3 `ToggleSwitch.setting-toggle`（`Launcher.Component.Switch.Theme`：48×28 DIP 全圆胶囊轨道 + 未选中 2 DIP `Outline` 描边 + 选中态 `Primary` 填充与内置 `Primary` 勾号的 `OnPrimary` 旋钮 + 外圈不改变几何的 2 DIP `FocusRing` + 禁用态 `StateLayer.Disabled.Content`）并封装为 `Controls/SettingSwitch`（与 `SettingSelect` 对称）；外观页视频静音项在音量行内同步使用 `ToggleSwitch.setting-toggle`。
  - **表单对话框与独立多选**：日志导出对话框「包含内容」四行与资源面板的独立资源选择继续使用 `CheckBox.setting-checkbox`（描边 `Launcher.Color.Outline`、选中态 `Launcher.Color.Primary`、勾号 `Path#CheckGlyph` 显式设为 `Launcher.Color.OnPrimary`——每个 `:checked` 变体均须同步，禁用态显式降 `StateLayer.Disabled.Content` 不透明度），对话框行复用 `Controls/SettingCheckBox`。
- 字段、下拉选择与取色器触发器使用 40 DIP 标准高度、8 DIP 圆角；`TextBox.field-input` 补齐 `:error`（`Error` 描边）与 `:disabled`（`Content.Row` 底色 + `Card.Border` 描边 + `Text.Secondary` 前景）状态，与 `ComboBox` 保持一致。确认、表单、通知等 `DialogSurface` 统一为 16 DIP 外圆角，Basic/Panel 结构和模态交互权不变。

- 色板由 `RadioButton.color-swatch-button` 承载互斥选择；保留色块、勾号和索引同步，选中状态通过 `IsChecked` 对辅助技术可见，键盘可切换。色块命中区 36 DIP，2 DIP 焦点预留不改变几何。
- 视频音量滑块保留 Fluent 原生输入模板，将值轨道、滑块与 hover/pressed 映射到 `Primary` 家族，剩余轨道用 `Field.Border`，焦点用 `FocusRing`；禁用统一使用 `StateLayer.Disabled.Content`。原生蓝色不再作为该控件的独立强调色。

### 3.4 下拉选择与菜单（2026-11-01 增补）

- **设置页修订（2026-11-07）**：常规、游戏、下载与网络、外观、高级分区以 `settings-section` 限定新下拉主题，覆盖全部 `SettingSelect` 与主题色来源下拉；向导、日志导出和命令菜单继续沿用下述通用基线。触发器保留 40 DIP 最小高度、14 DIP 字号、8 DIP 圆角、220 DIP 最小宽度和现有箭头／输入模板；静止使用 `Dialog.Background` + `Outline`，悬停强调中性描边，按下／展开不填满灰色。展开与键盘焦点使用既有独立 `HighlightBackground` 绘制 2 DIP `FocusRing`，不参与内容测量；错误态仍用 `Error`，禁用不改几何。
- 设置下拉弹窗保留 8 DIP 外圆角，内缩改为 8 DIP；选项填充圆角为 4 DIP，最小高度仍为 40 DIP，长标签和放大文字自然换行增高，长列表继续原生滚动。前置 16 DIP 勾选槽 + 8 DIP 间距，未选项保持占位；主题色来源按“勾选槽 → 来源色点 → 标签”排列，收起内容保留原有模板。选中底为 `Primary.Soft`，悬停／按下叠加既有中性状态底；`Settings.Select.Selected.Foreground{,.Hover,.Pressed}` 优先取 `Primary`，仅在实际合成背景对比度低于 4.5:1 时使用可读回退色，文字、勾号和选中焦点同步。勾号对辅助技术隐藏，选中语义继续由原生 `ComboBoxItem` 提供。
- 四语言 × 明暗 × 100%／150%／200% 字号的设置下拉渲染矩阵、动态变体／两种中性色策略的状态对比度、Enter 提交与 Escape 放弃均由 Headless 与配色测试覆盖；实际设置页展开截图为 `settings-select-source-light` / `settings-select-source-dark`。
- 全局 `ComboBox` 共用 40 DIP 最小高度、14 DIP 正文、8 DIP 圆角及字段底色／描边；`setting-control` 保留原有 220 DIP 最小宽度。悬停和按下／展开使用共享中性按钮状态色，键盘焦点使用 2 DIP `FocusRing`；选中文字与箭头跟随控件前景，右侧箭头使用现有 Material `ChevronDown`（16 DIP 图标槽），仅替换原生箭头部件的绘制模板，保持位置、命中区域与展开行为；取焦不移动内容，校验错误仍使用 `Error`。
- 下拉弹窗、`MenuFlyoutPresenter`、`ContextMenu` 及子菜单统一使用 `Dialog.Background`、`Card.Border` 的 1 DIP 外描边、8 DIP 圆角和 4 DIP 内缩。选项及命令菜单项共用 40 DIP 最小高度、14 DIP 正文、8 DIP 圆角，文字放大时自然增高；分隔线为 1 DIP，水平／垂直边距为 8／4 DIP。
- 普通悬停／按下使用 `Button.Secondary.Hover/Pressed`；已选下拉项使用 `SecondaryContainer`／`OnSecondaryContainer` 与对应状态色，禁用项使用次要文字和统一禁用透明度。命令菜单保留图标、快捷键、勾选与子菜单，卸载项通过 `danger-menu-item` 使用 `Error`，命令及确认流程不变。
- 保留原生选择框、弹窗、滚动与菜单模板和输入行为；下拉项只替换呈现模板。对原生部件使用具有状态优先级的样式转发，覆盖 Fluent 模板局部赋值与状态颜色，避免只修改控件根属性而保留另一套表面；沿用既有 `Launcher.*` 动态角色，切换主题与动态方案时同步更新。
- `SelectionMenuThemeHeadlessTests` 覆盖实际绘制、几何稳定、禁用项跳过、Enter 提交／Escape 放弃、长列表滚动、文字放大、子菜单及打开时换主题。截图基线包括 `choice-popup-light`、`choice-popup-dark` 与游戏管理 `launch-split-menu`；独立崩溃窗口继续使用自身隔离主题。

### 3.5 新组件、状态矩阵与批次

- 新组件（Select、Chip、分页、滑块等）以 **ControlTheme + 新命名** 落地，token 走 `Launcher.Component.*`。
- **状态矩阵**（见走查清单）：normal / hover / pressed / disabled / focus-visible / invalid × 各组件；状态层按 `StateLayer.*` 不透明度。
- **跨功能组件基准**：当前跨功能组件几何与状态基准见 [ADR-050](adr/ADR-050-跨功能共享组件视觉基准.md)；状态层 Opacity 8/12/16/24% 见 `Launcher.StateLayer.*`（早期 P2 分批编号 ADR-004/008 已归并入本规范并移除）。

### 3.6 例外

- 日志查看器列表控件维持 Fluent 基础模板，仅 token 兼容；内置调试面板已按 [ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md) 移除。
- 崩溃窗口（`Views/CrashReportWindow.axaml`）使用独立 Fluent 设计系统与自带 `Crash.*` 令牌，不复用 `Launcher.*`（[ADR-020](adr/ADR-020-崩溃窗口独立Fluent设计系统.md)）。

### 3.7 工具提示

- 主界面工具提示采用 M3 的 `InverseSurface` 底色和 `InverseOnSurface` 文字，随明暗主题和中性色策略更新。容器使用 4 DIP 圆角、无描边，文字为 12 DIP 常规字重。
- 内边距为水平 8 DIP、垂直 4 DIP，最小高度为 24 DIP，最大宽度为 320 DIP。长标题、网址和路径在上限内换行并撑高容器。沿用 Avalonia 的原生提示模板和触发逻辑。

## 4. 表面规范

### 4.1 主窗口、标题栏与任务表面

- 主窗口标题栏在产品名右侧以 `v{version}` 显示宿主版本（保留完整预发布后缀，语言切换不改变格式）。版本徽标使用 `Label.Sm` 常规字重、`Text.OnChrome.Muted` 前景、`Color.TitleBar.Version.Background` 背景、`Radius.Xs` 圆角及 8×2 DIP 内缩，与产品名保持 `Spacing.Sm` 间距；徽标区域保留标题栏拖动行为。
- 标题栏文字与按钮统一使用 `Text.OnChrome` 族白字，底色固定为 `Color.TitleBar.Gradient` 三段黑色 scrim（alpha 0x8C/0x2E/0x00）：顶部加深并延长过渡，保证白字在任意壁纸上可读，不随壁纸亮度切换前景或 scrim 颜色。
- 单窗口 + 覆盖层：Z 序 = 主内容 → 设置 100 → 对话框 200 → 向导 500 → 向导退出确认 501 → Toast 1000。`ZIndex` 是兄弟节点排序，声明在 `MainWindow` / `MainWindowDialogsOverlay` 的使用点上；覆盖层的样式不设置 `ZIndex`。
- 功能分区（Shell / GameOperations / Settings / SetupWizard / Diagnostics / ResourcePanel）与“单窗口内选分类”模型不变；表现级布局自由（如设置页留白、卡片形态）。
- **统一操作分体按钮（2026-11-07，ADR-057）**：`GameOperationsSplitButton` 在所有安装状态共用。底座为 Avalonia `SplitButton`，`GameOperationsSplitButtonTheme` 承载视觉模板；主区按当前状态提供安装、更新、修复、刷新、开始游戏、终止游戏（游戏启动中／运行中且无活动任务时）或查看任务，菜单选择不会替换主操作。
  - 2026-11-08 按用户要求移除主按钮左侧的操作摘要与游戏会话文字组，会话文字并入底部可选状态行首项，复用 `on-dark-caption`；空闲时隐藏，会话启动后显示启动中／运行中／已退出及启动失败，随「不显示」隐藏整行。主操作、悬浮卡片与状态栏保持原有位置，会话看护与托盘状态继续保留。
  - 两区共用 `Primary` / `OnPrimary` 和 `Radius.Md` 外轮廓，不留外部空隙。主区最小宽度 190 DIP，右区宽度与最小高度沿用 58 DIP，常规中文总宽 248 DIP；文字增长时主区和整体高度自然扩展。分隔线 1 DIP、上下内缩 12 DIP，使用 `OnPrimary` 与 `StateLayer.Selected` 透明度。
  - 指针悬停、按下只改变所在区的 `Primary.Hover` / `Primary.Pressed`；菜单打开时右区保持按下色。短操作忙碌时整个控件禁用；活动任务允许「查看进度」，文件操作菜单继续禁用。键盘焦点以 `OnPrimary` 的 2 DIP 内描边覆盖整体，不改变几何；内部两按钮不单独占用 Tab 停靠点。
  - Enter / Space 执行主操作，Alt+↓ / F4 展开菜单，Escape 收起菜单并恢复焦点。两区保留各自本地化 tooltip 和自动化名称。
  - 管理菜单使用 `TopEdgeAlignedRight`，与分体按钮右缘对齐，向上展开并留 8 DIP 间距；屏幕边缘空间不足时沿用原生弹窗避让。保留检查更新、创建快捷方式、打开游戏文件夹、修复、终止游戏（危险项，触发前需确认）与卸载；卸载前额外分隔。所有状态共用稳定面板；安装路径准备进入 `GameTaskDialog`，执行与结果使用主操作上方的 `GameTaskCard`。
  - 自动化覆盖统一布局的分区点击、键盘与焦点、忙碌禁用，以及默认/最小窗口下菜单的右缘对齐与上方间距。亮色与深色中文黄金基线分别为 `launch-split-button` / `launch-split-button-dark-zh`，展开菜单基线为 `launch-split-menu`。
- **安装准备对话框（2026-11-08 修订）**：复用 `DialogSurface` 的 Panel 形态、滚动正文、固定动作区与动效；仅承接安装准备，执行与结果由非模态悬浮卡片承接。安装准备正文为路径标签、可编辑的路径文本框与「更改」按钮、下载量／所需空间、桌面快捷方式复选框与「定位已安装的游戏」帮助文案；文本框直接编辑路径草稿，长路径随光标横向滚动，容量元数据允许换行。路径文本框仅在可编辑时接受输入，开始安装或定位已有游戏时提交草稿并归一化。底部「定位已安装的游戏」「开始安装」并排居右，定位按钮同时提供工具提示与自动化帮助文本，关闭仅保留标题栏入口。安装准备关闭放弃草稿；执行阶段不打开模态进度框。行为归 [CONTEXT.md「游戏任务对话框」](../../CONTEXT.md#游戏任务对话框)。卸载保留其删除范围、残留信息和不可关闭执行态。
- **任务悬浮卡片（2026-11-08 精简修订）**：固定宽 320 DIP，右边缘与拆分主按钮对齐，位于按钮上方 16 DIP；不参与操作面板测量，不压缩壁纸和资讯区。固定紧凑布局，不提供折叠或展开详情。仅显示阶段、阶段百分比，下载时直接显示已下载大小／总大小和速度，检查与校验显示文件计数；不显示剩余时间、路径或逐文件列表。结果摘要最多两行并提供完整工具提示。暂停／继续、停止、日志、适用的重试与结果关闭直接位于标题旁，均具备本地化名称和工具提示。使用现有 M3 表面、阴影、圆角和文字角色。主按钮名称按任务／状态动态变化，任务执行中点击返回卡片。
- **底栏边距（2026-11-07）**：操作面板左右采用 40 DIP、底部采用 24 DIP 内边距，顶部保留 20 DIP 以维持最小窗口的资讯区域空间，内容组靠底排列；主操作与状态栏右缘对齐，状态栏与按钮之间留 16 DIP。隐藏状态详情时同时去除该行间距，按钮距窗口底部改为 40 DIP，与右侧一致；文字放大或状态换行时面板按内容增高。
- **主界面游玩时长入口（`PlayTimeButton`）**：游戏记录开启时，主操作分体按钮左侧显示 36 DIP 时钟图标按钮（`Button.play-time-button`）；指针悬停时按 167ms 点到点过渡向右卷轴式展开至 `Launcher.Component.PlayTime.Expanded.Width` 露出今日游玩时长（降动效瞬时定格），点击打开独立的游戏报告面板。
- **底栏形态**：当前沿用既有控制面板的稳定布局（2026-11-07，ADR-057），不再按安装或执行状态改变结构。历史上的 Q18 仲裁结论已于 2026-08-25 撤销；材质对比结论仅作历史参考。前期结论（M3 贴边：对比度恒定 ≥7:1、三态一致；浮动胶囊：浅壁纸 ≈4.8:1 边缘 + 安装态高度需验证）保留为决策素材，`prototypes/bottom-bar` 分支已随一次性原型清理移除；重新裁决时仍按原走查/原型仲裁标准重走（早期 ADR-001 已移除，详见 Git 历史）。

### 4.2 设置页

- **M3 色调分组重设计（2026-12-28 修订，取代 [ADR-013](adr/ADR-013-设置页重设计方向.md) 的无卡片纯列表形态）**：
  - **外壳与导航**：保留双列与固定顶/底栏骨架（「设置」在导航列顶部 header，关闭 ✕ 在内容区标题行右端）；导航项主题 `Launcher.Component.Settings.NavItem.Theme` 升级为 M3 标准全圆胶囊（`Radius.Full`）+ `SecondaryContainer` 激活填充 + 内嵌 2 DIP 键盘焦点环（选中态取 `OnSecondaryContainer`）+ leading icon + 标签（无指示条）；底栏 `Border.settings-content-actions` 增加 1 DIP 顶部分隔线（`Dialog.Section.Divider`），在滚动长色调卡片时明确表面分层。
  - **色调分组容器**：常规、游戏、下载与网络、外观、高级与关于 6 个分页统一采用 `settings-section` + `settings-group`（组间 16 DIP、组标题与卡片间 8 DIP）+ 无边框 M3 色调分组容器（`Border.settings-section-card`：`SurfaceContainerLow` 底色 + `Radius.Md` 12 DIP 圆角 + `ClipToBounds`）；卡片内 `SettingRow`（及其直接子类 `SettingSelect`、`SettingSwitch`、`SettingCheckBox`，通过 `StyleKeyOverride` 共享样式与自适应换行度量）左右内缩 16 DIP（`Settings.CardRow.Padding`），行间 1 DIP 分隔线自动左右缩进 16 DIP；底栏同步为 16 DIP 左右对齐边距。
  - **前置图标与动作行语义**：普通设置行保持无图标纯文本左对齐；纯跳转/打开类单动作行（游戏页「查看记录」、高级页「打开数据目录」、关于页链接与法律条款）统一复用 `Controls/SettingActionRow`（直接继承 `Button` 并使用 `settings-action-row` 与 `InteractiveRow.Theme`，前置图标 + 标题/可选说明 + 右侧 `ChevronRight`）；执行类、多动作及危险操作行（网络诊断、日志查看/导出、配置导入导出、当前安装维护、重置设置）保留右侧显式操作按钮（`flat-action` / `danger-action`）。
  - **内联反馈条**：网络诊断结果、配置导入导出结果使用无左边线的 M3 色调提示条 `Border.settings-inline-banner`（`SurfaceContainer` + `Radius.Sm` + 前置图标）；背景加载回退、Linux Proton 探测失败与游戏路径待保存提示复用 `Border.settings-inline-banner.warning`（`Warning.Background` + `Warning` 前景）。
  - **覆盖层表面与字段**：覆盖层由 `DialogSurface` 统一承载 16 DIP 圆角 + 双层 `Elevation.Shadow.Dialog` + `Dialog.Background`（品牌蓝调中性，种子跟随由 scheme neutral 覆盖）；控件统一 `Field` 形态。
- **信息密度与几何（2026-10-24）**：
  - 设置页保留分类标题和有实际分类价值的组标题；移除复述分类内容的副标题，以及语言、关闭行为、启动后行为、记住窗口位置/大小、主题和壁纸适配方式的重复行说明。下载源、启动校验、网络、风险和恢复说明保留；卸载范围细节使用可换行 caption，避免分类副标题样式移除后丢失换行。
  - 设置页两侧标题区统一采用 16 DIP 顶部内缩，标题槽最小高度复用关闭按钮的 36 DIP 命中区；「设置」、当前分类标题与关闭按钮按同一条水平中心线对齐，文字放大时标题槽自然增高。
  - `SettingRow` 最小行高 52 DIP，说明换行时自然增高；无说明不预留行。横排文案块与操作相对整行垂直居中，剩余高度上下平分，文案块保留上下 8 DIP 内缩。横排说明区目标最小宽度复用 220 DIP 控件宽度令牌，间距 12 DIP；容纳不了当前操作时改为竖排，不重建控件。竖排操作区底部复用 `Launcher.Component.Settings.Row.Content.Padding` 令牌的 8 DIP 内缩，与下一行分隔线保持间距；恢复横排时清除该内缩，保持原有行高与居中。仍由各页滚动区承载长内容。保存/取消按钮共享 40 DIP 最小高度，基类 filled 按钮也使用最小高度，避免继承的固定高度造成底栏按钮不齐。
  - 设置行分隔线和卡片描边遵循 [§2.6 描边、分隔线与像素对齐](#描边分隔线与像素对齐)。
  - 警示以图标、文字与语义背景共同表达，取消装饰左边线，保留全部原因与恢复操作。Markdown 引用的左边线有引用语义，使用独立组件令牌保留。
  - 更新弹窗最小尺寸为 480×320 DIP，最大宽度仍为 620 DIP，长内容沿用共享滚动区。正文加载中显示文字与不定进度条，失败时显示说明及「前往发布页」，操作按钮保持可用。图片独立显示加载与失败提示。
  - 启动器更新说明支持 Markdown 图片与可点击链接：图片按通知可用宽度等比缩小，链接使用 `Launcher.Text.Link` 并保留下划线。图片加载不阻塞正文和更新动作；生命周期与外部地址策略见 [领域契约](../../CONTEXT.md#资源面板与远程内容)。
  - 对话框 16 DIP 外圆角与共享组件圆角体系保留；双层阴影减为 `0 16 40 #33` / `0 2 6 #14`（完整色值见 token），不为页面添加新阴影。
  - 动态状态色沿用原混合配方；仅在文字对比度低于 4.5:1 时，向远离前景亮度的方向混合，使悬停/按下仍可辨认。此修正不改变 M3 基础角色、取色算法、8 个变体或中性色选项。
- （2026-11-07，[ADR-056](adr/ADR-056-提交式选项与维护目标语义统一.md))所有 `SettingRow` 行标题统一 14 DIP 普通字重，组标题 14 DIP 强调字重与 `Text.Primary`，说明 13 DIP `Text.Secondary`；分类标题仍为 18 DIP 强调。正文顶部按分类说明用途：常规说明语言、窗口、显示与更新；游戏说明目录、启动校验、运行环境和维护；下载与网络说明来源、限速与代理；外观说明主题、背景、配色、动效与可撤销预览；高级说明日志、数据目录和重置；关于说明版本、更新、帮助与法律信息。保存要求写入相关分类说明，不再重复显示统一保存提示。分类说明复用选项的本地化 Description，随导航和语言切换更新。路径草稿与当前安装维护分组，维护区显示实际安装目录；路径未保存时显示说明并禁用维护操作。

- **分类与保存反馈（2026-11-07）**：保留六分类、双列外壳、固定标题/关闭与底部操作区；分类切换将共享正文滚动位置归零，不改变草稿、外观折叠状态或导航焦点。底栏左侧跨分类显示未保存状态；保存时状态与保存按钮改为「正在保存…」，显示不定进度条，并沿用导航/关闭/编辑的禁用规则。失败后恢复未保存提示并可重试，成功或放弃后清除提示。状态文本可换行，通过 polite live region 暴露给辅助技术；按钮保持右侧位置。保存进度复用 8 DIP `Progress.Bar.Height` 与 220 DIP 设置控件宽度，不另建令牌家族。
- **任务分组（2026-12-28 修订）**：游戏页按「游戏文件：安装目录、启动校验、游戏窗口模式（含窗口化时的尺寸来源与自定义宽高）」→「游戏时长与任务记录：记录开关 + 查看记录整行入口」→「当前安装：打开目录/修复/卸载与路径待保存警告条」→（Linux）「兼容运行环境」排列；下载与网络按「下载：下载源、下载速度限制」→「网络：代理、HTTP/2、网络诊断与内联结果条」排列；高级按「诊断：日志级别、查看/导出日志」→「网络兼容：允许本机或内网地址（[ADR-060](adr/ADR-060-高级设置可显式允许本机与内网地址.md)）」→「数据与恢复：数据目录整行入口、配置导入与导出及内联结果条、重置设置」排列。重置继续保留危险操作样式与确认；各组卡片首行不画顶部分隔线。
- **回归范围**：默认/最小窗口下的分类滚动复位与键盘焦点；保存等待、成功、失败重试、放弃与语言刷新；四语言下的 100%/150%/200% 底栏文字布局。新增黄金图 `settings-advanced-zh`、`settings-saving-dark-scaled`，并更新受影响的设置截图；不把无头文字放大等同于系统 DPI 或读屏器实测。

#### 外观设置分组与高级配色

- （2026-11-01）「当前背景」的说明随实际加载结果更新：自带和远程壁纸显示本地化来源名称，远程壁纸通过 tooltip 提供完整图片地址，自定义背景显示所选具体文件路径；远程加载回退到自带壁纸时同步显示自带来源名称。长路径省略显示并通过 tooltip 保留完整内容。
- 常用项按「主题与动效 → 背景 → 主题配色 → 独立高级配色折叠卡」排列，组标题保留强调字重、行标题使用普通字重；动态效果从常规移到外观，字段、默认值和应用时机不变。背景预览在「背景」卡片内以 `Border.settings-appearance-preview-card`（`SurfaceContainer` + `Radius.Sm`）高亮承载缩略图与当前背景信息；「高级配色」独立为 `Border.settings-section-card` 包裹的默认收起折叠卡，与关于页构建信息折叠卡统一。背景操作紧邻来源，图片与视频合并为「选择图片或视频」入口，使用同一文件选择器同时筛选两类格式；文件夹与清除入口独立保留，文件夹可随机选择图片或视频。缩略图按图片／视频类型展示，「当前背景」显示本次选中的具体文件路径，长路径省略显示并通过 tooltip 保留完整路径。路径与媒体类型随最新加载结果一起更新，不把随机结果写回文件夹设置。填充色仅在适应模式出现，音量按实际选中的文件类型显示，包含文件夹随机选中的视频。
- （2026-11-07，[ADR-056](adr/ADR-056-提交式选项与维护目标语义统一.md)）主题、背景来源、壁纸适配与中性色策略这四组 2–3 项短标签互斥值改用共享分段按钮：整组整圆胶囊描边、段间 1 DIP 竖线、选中段使用 `Primary.Soft` 底并显形勾选图标；`Segmented.Selected.Foreground` 优先取 `Primary`，仅在对话框或资源卡片上的实际合成背景不足 4.5:1 时回退到可读前景，焦点环使用独立覆盖层、不参与内容测量。圆角只属于整组两端：段内接缝与中间段四角保持方角，段模板不继承 Fluent `RadioButton` 主题的 `CornerRadius`（否则选中底色会在分隔线上下露出 3 DIP 圆角缺口）。未选中段的反选不写回来源，双向接缝由 `SegmentOptionConverter` 承担；长标签或 ≥4 项的动态效果、取色算法、配色变体与主题色来源仍用下拉菜单。共享视觉契约在 `Views/Styles/Segmented.axaml`。
- 同一分段门槛适用于其余设置页：常规页的关闭行为、状态面板、更新通道与下载与网络页的下载源（2 项短标签）使用分段按钮；游戏启动后行为、代理、下载限速、日志级别与游戏运行器因标签较长或选项 ≥4 项继续用下拉。
- 主题色来源下拉的每一项前置一枚圆点，预演「该来源当前解析出的主色」；触发器与菜单共用同一 `ItemTemplate`，行内不再单放与选项无关的色块。圆点随亮暗主题、壁纸取色、系统强调色与自定义色即时刷新，包括尚未选中的来源。打开设置时补齐当前壁纸色板，壁纸或算法变化也刷新未选中的壁纸预览；这些后台预览不改变当前主题色来源、不标记草稿为已修改，也不把未选中来源应用到主窗口。系统事件直接使用事件携带的强调色与明暗值，避免资源字典更新时间差导致预览滞后。
- 自定义背景的清除动作收为图标按钮，保留 tooltip 与辅助名称；两个选择动作仍是带文字的 `flat-action`，避免清除与选择争夺视觉重量。使用自定义文件夹时，背景操作区与主窗口标题栏右键菜单均提供「下一张壁纸」切换入口。
- 取色算法、配色变体、中性色策略及种子跟随提示归入默认收起的「高级配色」。仍保留全部既有主题色来源与枚举值，算法继续只作用于壁纸模式；色板刷新与自定义取色器保持原绑定。
- 视频音量行在滑块与百分比旁提供「静音」标签与 M3 `ToggleSwitch.setting-toggle`，仅自定义视频时显示。静音是独立的草稿设置，静音期间保留并允许调整音量，取消静音后恢复；保存和放弃改动沿用原流程，旧配置缺少静音字段时按 false 读取，默认音量仍为 0。
- 音量百分比按当前字号的 `100%` 测量值预留固定显示槽，并右对齐；数值从 0% 到 100% 切换不改变音量行宽度或移动静音选项，文字放大时预留槽随字体测量增大。
- 不提供独立的「预览效果」区域；外观变更继续即时应用到主窗口，背景组保留当前背景缩略图，不新增独立播放控件或逐帧取色。图片缩略图使用当前图片；视频缩略图异步加载，MP4 优先使用内嵌封面，封面缺失或不可用时提取第一帧；图像叠加 3 DIP 模糊与暗色遮罩，中央显示清晰的视频图标。模糊半径使用 `Launcher.Component.Settings.Appearance.Thumbnail.VideoBlurRadius`，加载失败保留静态回退图及视频标记；视频封面或首帧的原始图像同时供壁纸主题取色使用，等待加载期间保留旧色板；两者均不可用时使用内置图取色。仅切换视频来源或文件内容指纹变化时自动重新取色，音量、静音、适配和窗口尺寸变化不重取，不逐帧更新；手动刷新色板或切换取色算法沿用缓存图像。
- 高级配色原生 `Expander` 的展开状态只属于设置会话：切换分类保留，重新打开设置时复位，不进入设置草稿或 `settings.json`，不启用保存按钮。程序式收起时，若焦点在隐藏的内容中，将焦点归还对应标题。标题使用继承共享按钮几何的 `Launcher.Component.Settings.ExpanderHeader.Theme`：最小高度 48 DIP、内容左右各内缩 12 DIP（`Launcher.Component.Settings.Expander.Header.*`），并保留 2 DIP 焦点预留；静止态融入列表，悬停／按下整行使用中性按钮状态色，箭头共用 Material 图标且没有独立底块，箭头右缘随内容一并内缩。标题模板由本地主题控制，避免 Fluent 内部模板的交互色覆盖；鼠标操作不显示键盘焦点环，禁用和取焦不改变几何。- 背景加载失败状态由现有背景加载结果给出，警示与文件选择入口始终放在折叠区之外。过期加载不更新状态；成功加载或切回内置来源后清除警示，视频失败保持原有不重复重试语义。
- 设置外壳、分类 code、固定标题和关闭按钮、正文滚动、取消／保存及未保存确认均保留。回归覆盖展开不致脏、折叠不丢值与焦点回归、背景缩略图和加载失败恢复；四语言／文字放大矩阵包含展开状态，截图基线为 `settings-appearance` 和 `settings-appearance-advanced-dark`。

### 4.3 对话框、Toast 与更新说明

- 对话框族已由 [ADR-015](adr/ADR-015-对话框家族v2统一框架.md) 统一为 `DialogSurface`；动作顺序、默认按钮、动作底色与边框、焦点视觉由 [ADR-040](adr/ADR-040-对话框动作按Fluent对齐顺序与默认按钮.md) 按 Fluent 裁决。组件解剖见 §3.1。
- **Toast**：删除自动消失进度条，仅保留操作执行中的 indeterminate 进度条；关闭命中区提升到 36px。消失时长、悬停暂停与严重级默认档见 [CONTEXT.md「Toast 消失时长」](../../CONTEXT.md#设计系统)。
- **更新说明**：Markdown 图片与链接的加载、缓存、协议白名单和释放行为见 [领域契约「启动器更新说明」](../../CONTEXT.md#资源面板与远程内容)；视觉使用 `Launcher.Text.Link` 并保留下划线，图片按通知可用宽度等比缩小，不阻塞正文和更新动作。

### 4.4 首次设置向导

设置向导表面为 920×480 DIP（2026-11-07 收紧高度）。2026-11-11 起由 [ADR-059](adr/ADR-059-设置向导统一舞台与双栏解剖.md) 统一解剖，替代 [ADR-017](adr/ADR-017-设置向导动效落地与M3界面细化.md) 的居中单列与 [ADR-058](adr/ADR-058-协议同意并入首次向导并按版本重新征询.md) 修订中的双卡协议版式；2026-11-12 由 [ADR-061](adr/ADR-061-设置向导新增欢迎首步与配置概览.md) 在流程最前新增欢迎页，步骤扩为七步。

- **五段表面**：全幅头部 → 发丝线 → 正文滚动舞台 → 发丝线 → 全幅动作带，头部与动作带贴表面边缘，留白只由 `Wizard.Header.Padding`、`Wizard.Footer.Height/Padding` 消费。
- **头部**：向导标题 + 本地化步骤计数（`setupWizardStepProgress`，「第 N 步，共 7 步」）+ 跳过钮 + 七段进度轨；计数与到达段在换面中点由 `ApplyChromeState` 翻转（不绑定 `Step`），协议更新模式（单步）折叠整条进度轨并计数为「第 1 步，共 1 步」。跳过钮是头带的次要逃逸口，取 `wizard-skip` 安静文本钮（静止透明底、Secondary 前景、Body.Sm 文案，悬停/按压铺 `Content.Row.Hover` 并转 Primary），不与标题和主/次动作争层级。
- **正文舞台**：860 固定舞台 = 300 左引导 + 32 舞台间距 + 528 右面板，七步结构一致，差异仅在右面板。左引导为 56 圆形语义图标（七步依次为挥手、翻译、文档、路径检索、云端下载、路由切换、清单勾选，复核页徽章取 Success 底）+ 步骤标题 + 说明；右面板为 Card 表面（内边距 20），承载欢迎概览、语言选择、协议阅读器、路径输入与状态行、`wizard-option` 选项行或复核 hairline 摘要行。语言与路径字段在控件上方标注本地化字段名，路径字段补充重新检查提示；复核行编辑入口为 Pencil 图标 + 「修改」文本。步骤纵向拉伸铺满视口，正文留白由右面板的 `Wizard.Body.Margin` 承担。
- **欢迎步**：首步只建立预期，不改配置。左引导徽章为 `HandWave`；右面板为只读概览——caption（`setupWizardWelcomePlan`）+ 五行「图标块 + 名称 + 一句话」，顺序与后续步骤一致（语言、协议、游戏路径、下载源、代理），行间发丝线分界且首行之前不画线，行内无按钮与单选。图标块取 `Content.Row` 静底（`Wizard.Welcome.Row.MinHeight`=42、`Wizard.Welcome.Icon.Size`=34），保持预览语气；清单需随步骤增删同步维护。
- **协议步骤**：左引导追加版次胶囊与语言声明（声明图标顶部对齐说明首行，不随换行整块居中）；右面板为 `AgreementScrollViewer`（唯一滚动区）+ 固定底栏同意项。步骤绑定 `ScrollViewer` 视口高度使文档在有界高度内滚动；滚动提示仅保留为复选框的 `AutomationProperties.HelpText`，勾选门禁仍由滚动到底驱动。文档正文以 `Launcher.Typography.FontFamily.Document` 钉住 CJK 字族，不继承随界面语言切换的拉丁字体栈。同意底栏不铺独立底色（透明，与卡片同表面），只以顶缘发丝线分界——卡片 Border 的圆角不裁剪子元素，不透明底会盖住卡片左右/底边描边与圆角。
- **动作带**：上一步与下一步/完成同为 `wizard-action`、`MinWidth`=100（贴近中文动作自然宽度，短文案不拉出多余空档），现有四语文案下两枚动作同宽；下一步/完成叠加 `primary-action`，上一步在左、主操作在右。宽度是表面级布局例外，按钮的角色外观仍由共享主题决定。
- **步骤切换**：沿用 ADR-017 的顺序换页（333ms 对半分、中点换内容与滚动复位、Enter/Exit 曲线、起势帧、±14px 方向滑入、壳层中点翻转）与可中断所有权守卫，仅布局与壳层解剖变更。
- **配色**：向导打开时按设置页「主题色 = 默认」的方案落色（默认种子、TonalSpot、BrandBlue、明暗由当前主题模式决定：首启取系统默认，协议复核取已保存模式，会话在显示前先落该模式）。首启与协议复核都在完整初始化之前显示，不能沿用进程内残留的系统强调色；落色发生在 `ShowSetupWizard` 置可见之前，避免先闪一帧旧色。
- **令牌**：舞台宽、左引导宽、引导图标尺寸、头/动作带留白、正文边距、进度轨高度、动作最小宽度与欢迎概览行度量均为组件令牌；布局间距一律取 `Launcher.Spacing` 标度（舞台间距取 `Spacing.Xxxl`=32、进度轨间距 8），面板内边距取 `Spacing.Thickness.Xl`，组件令牌不得进入 `Spacing`/`Padding`；样张复刻的组件内部内边距（头部 24,16,24,14、选项行 14,13、版次胶囊 8,2）是显式例外，以组件令牌固定。截图基线为 `setup-wizard`（欢迎页）、`setup-wizard-agreement`、`setup-wizard-agreement-read-dark-zh`。

### 4.5 资源面板

资源面板在 [ADR-056](adr/ADR-056-提交式选项与维护目标语义统一.md) 中改为提交式复选框并增加未保存状态；关闭、刷新或更换 UID 前保护草稿，确认使用既有 Basic 对话框和模态栈。资源面板已由 [ADR-041](adr/ADR-041-资源面板MD3结构级重设计.md) 完成 MD3 结构级重设计：UID 单卡三态、分段来源、单卡三行 + 状态 chip，`DialogSurface` 外层骨架与命令接线不动。来源分段控件以独立胶囊焦点层绘制，不参与内容测量；四语言、亮暗主题及 100%／150%／200% 文字下取焦不改变段宽、相邻位置或选择值。

### 4.6 关于分区

依据 [ADR-018](adr/ADR-018-关于分区重设计方向.md) 及 2026-12-28 M3 无边框色调分组修订：关于分区留在设置页外壳内（保留顶部标题、分类说明与底部「保存 / 取消」栏），全页取消卡片外描边，统一采用 12 DIP 圆角的无边框 M3 色调容器。顶部身份卡使用 `Launcher.Color.SurfaceContainer` 建立轻微 M3 色调层次，左侧呈现 56 DIP 圆角应用图标（`Assets/app-icon.png`），右侧为产品名、版本与构建时间 caption 与应用简介，底部为可换行的常用动作行（「检查更新」保留 `primary-action`，官方网站与帮助文档保持 `flat-action`，共用 40 DIP 最小高度、14 DIP 字号、8 DIP 圆角）。下方五个分组（链接、贡献者、特别感谢、默认折叠的构建信息、法律信息）统一收进 `Launcher.Color.SurfaceContainerLow` 无边框圆角容器（`ClipToBounds="True"`），行悬停与按下状态层贴合容器圆角裁切，组内相邻条目使用对齐文字起点的 1 DIP 缩进发丝分隔线（`Card.Border`，按物理像素取整），键盘焦点描边不改变内容布局。贡献者与特别感谢共用 64 DIP 双行模板与 40 DIP 圆形 `SecondaryContainer` 图标头像，社区致谢文案位于特别感谢容器下方。构建信息保持默认折叠与纯信息展示（5 项等宽键值行）。法律信息将用户协议、隐私政策（单行）、默认背景插画及 12 月 8 日当天显示的彩蛋插画署名（双行）收为可点击的 M3 列表项（带右箭头），最底部统一展示开源版权声明与非官方免责声明 caption。12 月 8 日彩蛋期（每年本地 12 月 8 日，含运行期跨零点与窗口激活复核动态切换），未触发彩蛋提示前身份卡产品名切换为可激活按钮（独立焦点环模板 `Launcher.Component.About.ProductName.Template`，不产生 2 DIP 偏移，按下态 `RenderTransform="none"` 禁缩放），5 连击触发单次生日祝福提示后切回静态文字；法律分组在整个彩蛋生效期内追加彩蛋壁纸署名列表行与独立无障碍名。

### 4.7 崩溃窗口

崩溃窗口（[ADR-019](adr/ADR-019-不可恢复崩溃两级兜底.md) / [ADR-020](adr/ADR-020-崩溃窗口独立Fluent设计系统.md) / [ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md)）是独立于主壳的终端表面，仅由隔离报告进程（`CrashReportApp`）承载，**不参与主窗口 MD3 令牌体系**——中性冷灰蓝表面（不随动态色）+ 8/16 圆角 + 12/14/20 字阶 + 危险红/链接蓝双语义色；700 固定宽、高度随内容、不可缩放；默认折叠技术详情，动作带仅「打开日志目录 / 复制详情 / 退出启动器」。操作高度、正文与键盘焦点规则同 §3.2，但不引入 `Launcher.*` 或正常 DI 依赖。

### 4.8 日志查看器与日志导出

日志查看器列表控件维持 Fluent 基础模板，仅 token 兼容；工具栏和表单控件复用共享视觉（内置调试面板已按 [ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md) 移除）。日志导出对话框使用 `setting-checkbox`，四行均带本地化 automation name，由 `Baselines/log-export.png` 与渲染对比度断言守护。

### 4.9 游戏报告覆盖层

独立游戏报告面板（`MainWindowPlayTimeReportOverlay`，样式归档于 `Views/Styles/PlayTimeReport.axaml`）复用 `DialogSurface` 的 Panel 形态并注册进模态栈（`ModalHost.IsPlayTimeReportInteractive`，关闭或 ESC 返回主界面）。面板依次呈现累计概览、24 小时 / 7 天（默认）/ 30 天分段切换、总计/均值/峰值摘要、柱状图（`PlayChartBars`）、默认折叠的「时长明细」（`Expander.play-time-report-expander`）、近期任务记录摘要与两步内联清空确认。黄金截图基线为 `play-time-week-zh.png`。

## 5. 主题与壁纸

- `RequestedThemeVariant="Default"` 跟随系统不变；主题模式（System/Light/Dark）持久化机制不变。
- 背景来源/适配/填充/自定义图片/图片文件夹机制保留，自定义图片与视频共用文件选择入口，并提供仅选中视频时显示的音量滑块，默认静音；使用既有设置行、令牌和本地化无障碍名称。视频置于真实内容/覆盖层下方，首帧前和失败时保留内置默认壁纸（常规为 `launcher-background.png`，12 月 8 日彩蛋期含跨日动态切换为 `launcher-background-1208.png`）；减少动态效果时暂停并显示首帧静帧，最小化和托盘隐藏时暂停。
- 壁纸取色：现有“壁纸模式色板 + 刷新”交互保留并整合进新管线（种子 = 刷新时的算法输出；色板刷新 = 重新取种子 → 重新生成 scheme）。
- **高对比度变体不支持**：仓库没有 `HighContrast` 的 `ThemeDictionaries`，主题解析只在 Light/Dark 之间切换；Windows 高对比度模式下应用继续使用自身 token 与 AA 契约（§7）保证的可读性，但不宣称满足系统高对比度主题的专项对比度要求。登记为接受风险 `AUD-UI-001`（[审计台账](../../CODEBASE_AUDIT.md)）。

## 6. 设置项（动态配色）

外观组「主题颜色」新增 3 个设置项（每个 1 行，走 `SettingOption` 枚举 + 4 语言 resx + `AutomationProperties.Name`）：

| 设置项 | 选项 | 默认 | 说明 |
|---|---|---|---|
| 取色算法 | Octree（现状保留）/ **M3（Celebi+Score）** / Wu / Wsmeans | M3 | 决定壁纸种子来源 |
| 配色变体 | *8 变体（全量，包内现成）* | TonalSpot | 决定种子→色阶风格 |
| 中性色 | **品牌蓝调（固定）** / 种子跟随 | 品牌蓝调 | surface/outline 是否随种子染色 |

- 持久化：`LauncherSettings` 持久化 `themeColorExtractionAlgorithm`/`themeColorVariant`/`neutralColorStrategy`（默认 `CelebiScore`/`TonalSpot`/`BrandBlue`），向后兼容旧 `settings.json` 并遵循设置草稿事务。中性色选中「种子跟随」时显示条件提示（[ADR-010](adr/ADR-010-中性色切换交互.md)）；三项改动均即时预览，保存后持久化（[ADR-009](adr/ADR-009-设置三项UI与算法落地.md)）。

## 7. 无障碍

- **AA 契约（自动化）**：正文文本 ≥4.5:1、UI 组件/非文本 ≥3:1（WCAG 相对亮度计算）。实现为 `DesignTokenContrastTests`（token 对清单驱动），P1 调色不达标的现役 token（如发现）微调 Light/Dark 双档值。
- **M2 静态 token 最小调色记录（before → after，均经契约测试锁定）**：

  | Token | Light | Dark | 修复对象 |
  |---|---|---|---|
  | `Color.Danger` | `#E5484D` → `#D93840`（白标签 3.91→4.58） | 同单值 | danger-action 白字 ≥4.5 |
  | `Color.Danger.Hover` | `#F15B60` → `#D32F35`（3.28→4.97） | 同单值 | 同上（hover 态） |
  | `Color.Success` | 单值 `#22C55E` → 拆双档：Light `#15803D`（白底 2.22→5.02）/ Dark `#4ADE80`（暗底 9.8） | | 向导就绪状态文字；单值无法同时满足明暗 |
  | `Color.Warning` | `#F59E0B` → `#B45309`（白底 2.15→5.03；暗底 3.07≥3） | 同单值 | toast 警告严重性 UI |
  | `Text.Secondary`（Light） | `#68717D` → `#646D79`（警告面 4.41→4.69；ContentRow 4.51→4.80） | 不变 | 警告/提示底上的次级文字 |
  | `Text.Media.Placeholder` | `#88FFFFFF` → `#99FFFFFF`（4.47→5.19） | 不变 | 媒体占位文字 ≥4.5 |

  `Danger.Pressed` 保留 `#C9353A`（白标签 5.18；其填充态消费由标签对覆盖，不做表面图标对）。全部为同色相单阶加深/提亮，未改视觉意图；UI ≥3:1 额外覆盖 Danger×Card/Dialog 与 Toast 严重性四色。
- **Soft 底色配对（2026-11-12）**：`Success`/`Danger` 直接压在同色 `*.Soft` 底上只有 4.32/4.03:1；资源面板状态 chip 的文字与图标改用配对 token——`Color.Success.OnSoft`（Light `#126B33` 5.69 / Dark `#4ADE80` 8.09）与 `Color.Danger.OnSoft`（Light `#C42B33` 4.94 / Dark `#E4676F` 4.69），由 `DesignTokenContrastTests` 的文本对锁定。新增 soft 底色一律同时定义对应 `OnSoft` 前景。
- **豁免区（显式声明 + 测试用例列出）**：自绘标题栏文字、标题栏按钮（chrome 态）、右侧社交列、底栏渐变/scrim 上的 `on-dark` 文字——豁免前提是叠加 scrim（`Color.TitleBar.Gradient` 三段黑色 scrim + `Color.Overlay.Scrim*` token，最小 scrim 语义：保证该区文字与当前壁纸任意色对比度可读，豁免在走查清单中逐项复核）。
- **键盘**：全表面 Tab 序、可见焦点环（`Button:focus-visible` 等既有规则随重命名迁移）、覆盖层焦点陷阱（`OverlayFocusBehavior` 保留）。`wizard-option`（ADR-017）与设置导航/更新文件列表同样接入 token 焦点环（审计-0828 补全）；**动态焦点环单独验证**：`FocusRing` 使用不透明强调色，在对话框/输入表面不足 3:1 时回退到同一 M3 方案的 `OnSurface`；实心主操作/启动按钮的内部焦点描边使用 `OnPrimary`，危险按钮使用 `OnError`，避免描边融入同色填充。选中下拉项使用对应状态的 `OnSecondaryContainer` 前景绘制焦点；独立 2 DIP 描边向内缩 2 DIP，仅邻接容器填充，避免强迫单一颜色同时对比饱和容器与中性弹窗。设置导航保留 Fluent 模板焦点绘制，验收检查实际模板而非只读取控件根画刷。资源面板的来源分段控件以独立胶囊焦点层绘制，不参与内容测量；四语言、亮暗主题及 100%／150%／200% 文字下取焦不改变段宽、相邻位置或选择值。`MaterialSchemeGeneratorTests` 覆盖 8 变体、7 种种子、双主题、双中性策略及状态背景；壁纸与实际键盘路径仍须人工走查。**ESC 语义**：ESC 始终作用于模态栈顶层，焦点在搜索框等可编辑控件内也不改变路由；需要保留未提交改动的表面把确认接在关闭命令上（设置页脏态），既不吞 ESC 也不静默丢弃。
- **动效**：保留 System 默认值、完整动效与降动效语义，以及可中断的向导步骤过渡。
- **内容自适应**：共享设置行按操作实际宽度为说明预留空间，不足时改为上下排列，保持控件实例/焦点/选中值；空说明折叠，提示文本为空或被 `IsHintVisible` 关闭时同样折叠（设置提示无需再显式开启）。对话框文本按钮使用 `MinHeight`，设置操作组、统一操作面板、安装准备对话框和任务悬浮卡片的元数据可换行。无头测试覆盖四语言、1300×754 / 1024×640、亮暗主题与 100%/125%/150% 文字放大。测试直接放大控件文字，不等价于 OS 文字大小偏好已自动接线，也不覆盖物理 DPI 的全部渲染差异。

## 8. 组件状态走查（Q11）

按[走查清单](design-walkthrough-checklist.md)在实际界面验证组件状态。令牌和无障碍约束由契约测试覆盖。内置画廊已按 [ADR-062](adr/ADR-062-启动器仅保留隔离崩溃报告.md)移除。

## 9. 验收与流程（Q10）

- **每阶段门禁**：`UiStyleContractTests` 全绿（含新契约）+ 新增测试全绿 + 编译零警告 + `scripts/Test-LocalizationContract.ps1`（涉及新字符串时）+ `.\verify.ps1`；PR 附截图（可见 UI 变更）。
- **契约测试扩展点**：token 存在性/旧键清零、禁裸色值与 `{StaticResource}` 规则、AA 对比度、覆盖层 Z 序（既有）。
- **headless 黄金截图**：已接线（`UseHeadlessDrawing=false` + `UseSkia()` + `RenderTargetBitmap`），基线 PNG 平铺存储于 `tests/Cafe.Launcher.HeadlessTests/Baselines/`，阈值 diff（每通道容差 8/255、失配 ≤1%），通过 `pwsh ./test.ps1 -UpdateGolden`（`CAFE_GOLDEN_UPDATE=1`）重新生成；常规基线固定英文/降动效/Segoe UI，扩展基线显式固定语言、主题与文字倍率。
- **走查清单**：维护于 [`design-walkthrough-checklist.md`](./design-walkthrough-checklist.md)（状态矩阵 + §7 豁免区 + 各表面逐项），新增或调整表面时同步复核。

## 10. 有意搁置（Don't-do 清单）

- OS 独立文字大小偏好的自动接线与全应用文字缩放矩阵（共享设置行和文本按钮自适应及设置页 125–150% 文字放大验证已落地，见 §7）。
- Windows 高对比度主题变体（§5 已记录边界，接受风险 `AUD-UI-001`）。
- 日志查看器列表的视觉重设计（仅 token 兼容；资源面板已由 [ADR-041](adr/ADR-041-资源面板MD3结构级重设计.md) 完成）。
- 对外部设计工具（Figma 等）的同步链路。

## 11. 实施现状

规格与代码的当前对应关系；实现细节见各节与 [ADR 索引](adr/README.md)。

| 范围 | 状态 | 依据 |
| --- | --- | --- |
| 底座 | M3 语义 + FluentTheme；`Launcher.*` 十二家族 token；AA 契约；动态色 `ThemeApplier.ApplyScheme`；黄金截图；组件状态走查 | §2、§7、§8 |
| 统一操作面板与任务界面 | 稳定操作面板、`GameOperationsSplitButton`、安装准备对话框与任务悬浮卡片 | §4.1、ADR-057 |
| 设置页 | ADR-013 双栏布局；ADR-056 提交式选项、维护目标、字重层级与折叠技术信息；ADR-060 网络兼容分组 | §4.2、ADR-013/056/060 |
| 对话框 / Toast / 向导 | `DialogSurface` 与 Fluent 动作顺序；七步统一双栏向导含协议同意与欢迎首步 | §3.1、§4.3、§4.4、ADR-015/017/033/040/058/059/061 |
| 游戏报告 | 主窗口 `PlayTimeButton` 时钟入口与 `MainWindowPlayTimeReportOverlay` 面板（基线 `play-time-week-zh.png`） | §4.1、§4.9 |
| 关于分区 | 身份卡、贡献者/特别感谢双行模板、默认折叠构建信息与 12 月 8 日彩蛋 | §4.6、ADR-018、ADR-056 |
| 崩溃窗口 | 独立 `Crash.*` Fluent 系统，仅由隔离报告进程承载（已移除内置调试面板与设计画廊） | §4.7、ADR-019/020/062 |
| 资源面板 | MD3 结构级重设计；提交式复选框选择与草稿保护 | §4.5、ADR-041、ADR-056 |
| 跨功能共享组件 | 按钮、字段、下拉与菜单统一几何和状态；1 DIP 统一描边与分隔线 | §2.6、§3.2–§3.4、ADR-050 |
| 仍开放 | 底栏形态（走查/原型仲裁标准保留）；主壳首页重设计（已搁置，无既定蓝图） | §4.1 |

---

*维护约定：本规范为活文档，视觉与组件规格变更随 PR 同步更新本文件与走查清单；重大取舍记录为 ADR 并登记于 [ADR 索引](adr/README.md)。*
