# 设计走查清单（Design Walkthrough Checklist）

> 用途：表面与组件视觉改动的人工复核清单，与 [design-system-spec.md](./design-system-spec.md) 共同维护。新增或调整表面后同步更新本清单。

## 1. 跨功能组件与状态矩阵（spec §3、ADR-050）

在主窗口、设置页、对话框、向导、资源面板与日志导出中操作真实控件，按亮暗主题与两种中性色策略核对状态：

| 组件 | normal | hover | pressed | disabled | focus-visible | invalid |
|---|---|---|---|---|---|---|
| Filled 按钮（`primary-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| 中性次要按钮（`flat-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| Text 按钮（`text-link`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| Error-filled 按钮（`danger-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| 卡片 / Toast 卡 | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| 设置行（Select / 字段输入） | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

- **共享几何与底色（ADR-050）**：标准按钮与字段统一 40 DIP 高度、8 DIP 圆角（显式紧凑操作 36 DIP）；对话框/表单/覆盖层外圆角统一 16 DIP；主界面大型任务按钮 48/58 DIP 保持现状。次要操作在浅色/深色与两种中性策略下均为实底，切换策略不残留旧色。
- **状态层与边框**：状态层不透明度取 `Launcher.StateLayer.*`（hover 8% / focus 12% / pressed 16% / disabled 内容 38%）。装饰描边与分隔线统一 **1 DIP**（禁止 0.5 DIP），输入边框 1 DIP，键盘焦点环 2 DIP（常驻预留厚度，聚焦不位移）。
- **焦点环纪律（ADR-040）**：焦点环只在键盘导航（Tab / 方向键）时出现，鼠标点击、打开叠层或程序式初始取焦不得画焦点环；框架默认 `FocusAdorner` 全局关闭。实心主/危险填充内部焦点分别用 `OnPrimary`/`OnError`；动态表面对比不足时回退 `OnSurface`；壁纸上焦点仍需人工目测 ≥3:1。
- **下拉选择与菜单**：字段、弹出列表、游戏管理菜单与右键菜单共用圆角、行高、文字与状态色；字段右侧使用 16 DIP Material `ChevronDown`。选中下拉项与设置导航静止/悬停/按下文字 ≥4.5:1，下拉项焦点内缩 2 DIP、描边 2 DIP。打开菜单后切换主题/动态配色同步刷新，不残留旧底色（截图基线：`choice-popup-light/dark`、`choice-popup-fidelity-focus/hover`、`launch-split-menu`）。

## 2. 无障碍豁免区（spec §7，逐项人工复核）

豁免前提：文字叠于 scrim（`Launcher.Color.TitleBar.Gradient` + `Launcher.Color.Overlay.Scrim*`），保证与任意壁纸可读。标题栏前景固定为白字档、三段黑色渐变 scrim，浅色壁纸下同样复核白字可读性。

| # | 豁免区 | 位置 | scrim 依据 | 复核 |
|---|---|---|---|---|
| 1 | 自绘标题栏文字 | `MainWindow.axaml` 标题栏 | `Launcher.Color.TitleBar.Gradient` | |
| 2 | 标题栏按钮（chrome 态） | `Button.chrome` | 同标题栏渐变 + `Launcher.Color.Chrome.Hover/Pressed` | |
| 3 | 右侧社交列 | `StackPanel.social-actions` | 壁纸区域 scrim（`Overlay.Scrim.Md` 等） | |
| 4 | 底栏渐变/scrim 上的 on-dark 文字 | `Border.control-panel` / `TextBlock.on-dark-caption` | `Launcher.Color.ControlPanel.Gradient` + `Color.Overlay.Scrim.*` | |

## 3. 表面级走查

### 3.1 主壳、统一操作面板与任务界面（ADR-057）
- 首页整体布局保持现状（无既定重设计蓝图）；`GameOperationsSplitButton` 在所有安装状态共用。
- 开启游玩记录时，主操作分体按钮左侧显示 `PlayTimeButton` 时钟入口：悬停按 167ms 点到点过渡展开今日游玩时长（降动效瞬时定格），点击打开游戏报告面板。
- 主区单击执行当前主操作（安装/更新/修复/刷新/开始游戏/终止游戏/查看任务），右侧省略号向上间隔 8 DIP 展开游戏管理菜单，卸载单独分隔；Tab 停靠一次，Enter/Space 执行，Alt+↓/F4 展开菜单，ESC 收起并恢复焦点。
- 隐藏可选状态面板后保留主操作与任务入口；主操作左侧无会话文字，托盘仍显示启动中/运行中。
- 活动任务与自动续传在分体按钮上方 16 DIP 处显示固定紧凑悬浮卡片（无折叠/展开，不移动主按钮）：下载直接显示已下载/总大小与速度，暂停保留大小并隐藏速度；校验显示已处理/总文件数，30 秒无推进仅提示等待；停止、日志与重试无需展开即可操作。
- 悬浮卡片不注册模态栈，ESC 不关闭卡片；停止须确认，停止收尾前阻止新任务。前台结果原位保留，被覆盖时通知一次，后台完成在恢复前台后通知一次。
- 首次安装准备对话框编辑独立路径草稿，关闭即放弃，显式安装/定位已有游戏才保存。

### 3.2 设置页（ADR-013 / ADR-056 / ADR-060）
- 双栏外壳：左侧导航选中为 `SecondaryContainer` + `OnSecondaryContainer` + leading icon（无指示条）；顶部固定标题与关闭 ✕ 垂直居中对齐；切换分类正文回顶，保留草稿、高级配色折叠状态与导航焦点。
- 列表层级：组标题 14 DIP 强调字重（`group-title`），行标题 14 DIP 常规字重，行间 **1 DIP** 分隔线（各组首行无顶线）。
- 跨分类固定底栏：显示未保存状态；保存中显示「正在保存…」与不定进度并禁用导航/关闭/编辑；成功后清除提示，失败恢复提示并允许重试，放弃后清除。
- **游戏**：含游戏窗口模式（窗口化时联动尺寸来源与自定义宽高）与活动记录开关/查看报告入口；路径草稿变更时，当前安装维护区仍显示实际目录，并禁用目录/修复/卸载入口且说明原因；恢复或保存后可用。
- **下载与网络**：按「下载（下载源、限速）→ 网络（代理、HTTP/2、网络诊断）」分组。
- **外观**：按「主题与动效 → 背景 → 主题配色」排列；短标签 2–3 项互斥使用分段按钮（整组两端圆角，段内接缝方角）；高级配色默认收起，折叠/展开不致脏，焦点在内容中收起时归还标题；自定义文件夹壁纸时背景区与标题栏右键菜单均提供「下一张壁纸」入口；自定义视频显示音量滑块（固定 `100%` 宽度槽右对齐）与独立静音复选框；无独立预览区，改动即时预览到主窗口。
- **高级**：按「诊断（日志级别、查看/导出日志）→ 网络兼容（允许本机或内网地址，ADR-060）→ 数据与恢复（数据目录、配置导入与导出、重置设置）」分组，重置保留危险样式与确认。
- **关于**：文本身份卡（含版本与构建时间）→ 仓库/反馈链接 → 贡献者/特别感谢双行模板（64 DIP 最小高）→ 默认折叠「构建与运行信息」→ 法律信息；12 月 8 日彩蛋期身份卡产品名可 5 连击触发单次祝福并追加彩蛋署名。

### 3.3 对话框族（ADR-015 / ADR-040）
- 统一 `DialogSurface` 外壳：头部 → 可滚动正文 → `dialog-footer` 1 DIP 发丝底带；具备完整明示关闭路径（✕ / 取消）。
- **Fluent 动作顺序**：do-it 动作（确认/下载/导出）在最左，安全动作（取消/稍后/关闭）在最右。
- **默认按钮**：非破坏性确认设默认按钮（强调填充 + Enter + 初始焦点）；破坏性确认（`IsDangerConfirm`）不设默认按钮，初始焦点在安全动作，Enter 不触发破坏性操作。
- 次要动作使用中性静止填充（`Dialog.Action.Background`），禁用按钮保留 1 DIP 描边。

### 3.4 Toast（ADR-033）
- 无自动消失进度条；仅操作执行中显示底部 indeterminate 进度条。
- 关闭按钮命中区 ≥36 DIP（`Launcher.Control.Height.Setting`），图标 16 DIP；指针悬停暂停计时，移开重新计时；四类严重性对比度 ≥3:1。

### 3.5 设置向导（ADR-058 / ADR-059 / ADR-061）
- 模态 `DialogSurface`（920×480）五段结构：全幅头部（标题 + 步骤计数 + `wizard-skip` + 七段进度轨）→ 1 DIP 分隔线 → 860 固定宽双栏舞台（300 左引导 + 32 间距 + 528 右面板）→ 1 DIP 分隔线 → 全幅动作带（上一步在左，下一步/完成在右，`MinWidth` 100）。
- 七步顺序：欢迎（只读五项概览）→ 语言 → 协议（`AgreementScrollViewer` 唯一滚动区，滚动到底解锁同意勾选，左引导带版次胶囊与语言声明）→ 游戏路径（`wizard-status-row`）→ 下载源 → 代理（`wizard-option` 单选行）→ 复核（`wizard-summary-row` + 修改，Success 完成徽章无庆祝动画）。
- 动效：333ms 顺序两段换页（166.5ms 淡出 → 中点换面与壳层翻转 → 166.5ms 淡入 + ±14px 方向滑入），快速连点可中断；降动效瞬切。

### 3.6 日志查看器与日志导出（ADR-062）
- 内置调试面板与设计画廊已移除；仅保留日志查看器与日志导出。
- 日志查看器列表维持 Fluent 基础模板，仅 token 兼容；工具栏与筛选按钮复用共享视觉并预留 2 DIP 焦点边框。
- 日志导出对话框使用 `setting-checkbox`，四行均带本地化 `AutomationProperties.Name`（基线：`log-export.png`）。

### 3.7 资源面板（ADR-041 / ADR-056）
- `DialogSurface` Panel 外壳；UID 单卡三态（展示/编辑/缺失，等宽字距）；来源为分段按钮（独立胶囊焦点层不参与测量，段内方角无缺口）；资源条目为单卡三行（标题 + 状态 chip + 版本行 + `CheckBox.setting-checkbox`）。
- 复选框变更仅修改草稿并显示未保存状态，点「保存设置」统一提交；关闭/ESC、刷新或切换来源/UID 前如有未保存草稿须弹出放弃确认；保存中不可编辑复选框。

### 3.8 崩溃窗口（ADR-019 / ADR-020 / ADR-062，独立 Fluent 设计系统）
- 仅由隔离报告进程（`CrashReportApp`）承载；`Crash.*` 令牌就近定义于 `CrashReportWindow.axaml`（Light/Dark 两档），不引用 `Launcher.*`，`CrashReportApp.axaml` 注册 `FluentTheme` + `MaterialIconStyles`。
- 700 固定宽、高度随内容、不可缩放；层级：状态行（危险色）→ 标题 20 → 说明 15 → 摘要行（编号/时间/版本/完整 40 位提交 SHA）→ 默认折叠技术详情 → 动作带（仅「打开日志目录 / 复制详情 / 退出启动器」）。

### 3.9 游戏报告覆盖层（`MainWindowPlayTimeReportOverlay`）
- `DialogSurface` Panel 外壳并注册进模态栈（ESC 与关闭按钮均返回主界面）；基线为 `play-time-week-zh.png`。
- 核对 24 小时 / 7 天 / 30 天分段切换、统计摘要、柱状图、`Time breakdown` 折叠明细、任务记录摘要与两步内联清空确认的布局与对比度。

## 4. 自动化验证与人工复核边界

- **自动化契约与回归**：
  - `UiStyleContractTests`（token 存在/禁裸值/禁 0.5 DIP/透明度纪律/覆盖层 Z 序）。
  - `DesignTokenContrastTests` 与 `MaterialSchemeGeneratorTests`（WCAG AA 文本 ≥4.5:1 / UI ≥3:1 + 动态配色矩阵）。
  - `UiAccessibilityContractTests` 与 Headless 布局/对齐/像素取整矩阵 + 黄金截图基线。
  - `pwsh ./scripts/Test-LocalizationContract.ps1`、`pwsh ./dev.ps1 ui`、`pwsh ./verify.ps1`。
- **仍需人工复核**：真实 OS DPI 与多屏切换、系统独立文字缩放、任意壁纸下的焦点与 scrim 可读性、屏幕阅读器、真实鼠标与键盘完整交互路径。
