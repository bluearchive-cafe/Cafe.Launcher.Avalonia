# 设计走查清单（Design Walkthrough Checklist）

> 用途：表面与组件视觉改动的人工复核清单，与 [design-system-spec.md](./design-system-spec.md) 共同维护。新增或调整表面后同步更新本清单。

## 1. 跨功能组件与状态矩阵（spec §3、ADR-050）

在主窗口、设置页、对话框、向导、资源面板与日志导出中操作真实控件，按亮暗主题与两种中性色策略核对状态：

| 组件 | normal | hover | pressed | disabled | focus-visible | invalid |
|---|---|---|---|---|---|---|
| Filled 按钮（`primary-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| Filled Tonal 次要按钮（`flat-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| Text 按钮（`text-link`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| Error-filled 按钮（`danger-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| 卡片 / Snackbar 卡 | ✓ | ✓ | ✓ | ✓ | ✓ | 不适用 |
| 设置行（Select / 字段输入 / Switch） | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

- **共享几何与底色**：标准按钮与字段 40 DIP 高度（显式紧凑操作 36 DIP）；通用按钮为全圆胶囊（`Radius.Full`），Basic 对话框 28 DIP、Panel 对话框 16 DIP、页面分组卡 12 DIP。次要操作与表面在浅色/深色与两种中性策略下切换不残留旧色。
- **状态层与边框**：装饰描边与分隔线统一 **1 DIP**（禁止 0.5 DIP），键盘焦点环 **2 DIP**（常驻预留厚度，聚焦不位移）。
- **焦点环纪律（ADR-040）**：焦点环只在键盘导航（Tab / 方向键）时出现，鼠标点击、打开叠层或程序式初始取焦不得画焦点环；框架默认 `FocusAdorner` 全局关闭。实心主/危险填充内部焦点分别用 `OnPrimary`/`OnError`；动态表面对比不足时回退 `OnSurface`；壁纸上焦点仍需人工目测 ≥3:1。
- **下拉选择与菜单**：MD3 Filled 触发器与 MD3 Menu 弹窗（`SurfaceContainer` 底 + 4 DIP 圆角 + 满宽项 + `SecondaryContainer` 选中态）在亮暗主题与动态配色切换时同步刷新，不残留旧底色。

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
- `GameOperationsSplitButton` 在所有安装状态共用：双段 2 DIP 间隙分离结构，主区执行主操作，右侧 `ChevronDown` 向上展开管理菜单（卸载单独分隔）；Tab 停靠一次，Enter/Space 执行，Alt+↓/F4 展开菜单，ESC 收起并恢复焦点。
- 开启游玩记录时，主按钮左侧显示 `PlayTimeButton` 时钟入口：悬停展开今日游玩时长（降动效瞬时定格），点击打开游戏报告面板。
- 隐藏可选状态面板后保留主操作与任务入口；托盘仍显示启动中/运行中。
- 活动任务与自动续传在分体按钮上方 16 DIP 处显示固定紧凑悬浮卡片（无折叠/展开，不移动主按钮）；不注册模态栈，ESC 不关闭卡片；停止须确认，停止收尾前阻止新任务。
- 首次安装准备对话框编辑独立路径草稿，关闭即放弃，显式安装/定位已有游戏才保存。

### 3.2 设置页（ADR-056 / ADR-060）
- 双栏外壳 + 无边框 `SurfaceContainerLow` 色调分组卡（12 DIP 圆角）：左侧导航为全圆胶囊 `SecondaryContainer` 选中态；顶部标题与关闭 ✕ 垂直居中对齐；切换分类正文回顶，保留草稿、高级配色折叠状态与导航焦点。
- 跨分类固定底栏：显示未保存状态；保存中显示「正在保存…」与不定进度并禁用导航/关闭/编辑；成功后清除，失败恢复提示并可重试，放弃后清除。
- **游戏**：含游戏窗口模式与活动记录开关/查看报告入口；路径草稿变更时，当前安装维护区仍显示实际目录，并禁用目录/修复/卸载入口且说明原因。
- **下载与网络**：按「下载 → 网络」分组，含网络诊断与内联结果条。
- **外观**：按「主题与动效 → 背景 → 主题配色 → 独立高级配色折叠卡」排列；布尔项用 M3 `ToggleSwitch`，2–3 项短互斥用分段按钮；高级配色默认收起且折叠不致脏；自定义文件夹提供「下一张壁纸」；自定义视频显示音量滑块与静音开关；改动即时预览到主窗口。
- **高级**：按「诊断 → 网络兼容（允许本机或内网地址）→ 数据与恢复」分组，重置保留危险样式与确认。
- **关于**：顶部 `SurfaceContainer` 身份卡 → 链接 / 贡献者 / 特别感谢 / 默认折叠构建信息 / 法律信息分组卡；12 月 8 日彩蛋期产品名可 5 连击触发单次祝福并追加彩蛋署名。

### 3.3 对话框族与 Snackbar（ADR-015 / ADR-033 / ADR-040）
- 统一 `DialogSurface` 外壳（Basic 28 DIP / Panel 16 DIP）：Fluent 动作顺序（do-it 在左、安全动作在右）；非破坏性确认设默认按钮，破坏性确认不设默认按钮且初始焦点在安全动作。
- Toast 采用 MD3 Snackbar（`InverseSurface`/`InverseOnSurface`、无自动消失进度条，仅操作执行中显示底部 indeterminate 进度条）；关闭命中区 ≥36 DIP；指针悬停暂停计时，移开重新计时。

### 3.4 设置向导（ADR-058 / ADR-059 / ADR-061）
- 模态 `DialogSurface`（920×480）五段结构 + 860 双栏舞台（300 左引导 + 528 右面板），七步顺序：欢迎 → 语言 → 协议（滚动到底解锁勾选）→ 游戏路径 → 下载源 → 代理 → 复核。
- 333ms 顺序两段换页，快速连点可中断；降动效瞬切。

### 3.5 日志查看器、资源面板、游戏报告与崩溃窗口
- **日志查看器 / 导出**：列表维持 Fluent 基础模板，仅 token 兼容；导出对话框四行 `CheckBox` 均带本地化 `AutomationProperties.Name`。
- **资源面板**：`DialogSurface` Panel 外壳；复选框变更修改草稿并显示未保存状态，关闭/ESC/刷新/切换来源或 UID 前有未保存草稿须弹出放弃确认。
- **游戏报告覆盖层**：`DialogSurface` Panel 外壳并注册进模态栈；核对 24 小时 / 7 天 / 30 天分段切换、柱状图、折叠明细、任务记录摘要与两步清空确认。
- **崩溃窗口（独立 Fluent，稳定冻结态）**：仅由隔离报告进程承载，使用 `Crash.*` 令牌，700 固定宽、默认折叠技术详情，动作带仅「打开日志目录 / 复制详情 / 退出启动器」。

## 4. 自动化验证与人工复核边界

- **自动化契约与回归**：
  - `UiStyleContractTests`（token 存在/禁裸值/禁 0.5 DIP/透明度纪律/覆盖层 Z 序）。
  - `DesignTokenContrastTests` 与 `MaterialSchemeGeneratorTests`（WCAG AA 文本 ≥4.5:1 / UI ≥3:1 + 动态配色矩阵）。
  - `UiAccessibilityContractTests` 与精简后的 `HeadlessTests` 交互/焦点/线程回归。
  - `pwsh ./scripts/Test-LocalizationContract.ps1`、`pwsh ./dev.ps1 ui`、`pwsh ./verify.ps1`。
- **仍需人工复核**：真实 OS DPI 与多屏切换、系统独立文字缩放、任意壁纸下的焦点与 scrim 可读性、屏幕阅读器、真实鼠标与键盘完整交互路径。
