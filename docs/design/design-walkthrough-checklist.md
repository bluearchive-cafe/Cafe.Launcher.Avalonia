# 设计走查清单

> 用途：界面与组件视觉改动交付前的人工验收清单，与[设计系统规范](design-system-spec.md)配套维护。新增或调整表面时同步更新本清单。

## 1. 跨功能组件状态矩阵

在主窗口、设置页、对话框、向导、资源面板与日志导出中，于亮/暗主题与两种中性色策略下逐项核对真实控件状态：

| 组件 | normal | hover | pressed | disabled | focus-visible | invalid |
| --- | --- | --- | --- | --- | --- | --- |
| Filled 主按钮（`primary-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| Filled Tonal 次要按钮（`flat-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| Text 按钮（`text-link`） | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| Error-filled 危险按钮（`danger-action`） | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| 卡片 / Snackbar | ✓ | ✓ | ✓ | ✓ | ✓ | — |
| 设置行（Select / 字段输入 / Switch） | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

核对要点：
- **几何与切色**：标准按钮与输入 40 DIP（紧凑操作 36 DIP）；通用按钮全圆胶囊，Basic 对话框 28 DIP、Panel 16 DIP、分组卡 12 DIP。切换主题或中性色策略不残留旧色。
- **描边与焦点**：装饰描边与分隔线统一 **1 DIP**（无 0.5 DIP）；键盘焦点环 **2 DIP** 且预留厚度不引起位移。
- **仅键盘焦点环**：仅 Tab / 方向键导航时绘制焦点环，鼠标点击、打开叠层或程序式初始取焦不绘制；实心主/危险按钮内部用 `OnPrimary`/`OnError`，壁纸上焦点目测 ≥3:1。
- **菜单与下拉**：MD3 Filled 触发器与 MD3 Menu（`SurfaceContainer` 底、4 DIP 圆角、满宽项、`SecondaryContainer` 选中态）随主题与动态色同步刷新。

## 2. 无障碍豁免区（须逐项人工目测）

以下区域叠于壁纸之上，依赖 scrim 保证浅色与深色壁纸下的可读性：

| # | 豁免区 | 位置 | Scrim 依据 | 复核 |
| --- | --- | --- | --- | --- |
| 1 | 自绘标题栏文字 | `MainWindow.axaml` 标题栏 | `Launcher.Color.TitleBar.Gradient` | [ ] |
| 2 | 标题栏 `chrome` 按钮 | `Button.chrome` | 标题栏渐变 + `Launcher.Color.Chrome.Hover/Pressed` | [ ] |
| 3 | 右侧社交列 | `StackPanel.social-actions` | 壁纸 scrim（`Overlay.Scrim.Md` 等） | [ ] |
| 4 | 底栏渐变上的 `on-dark` 文字 | `Border.control-panel` / `TextBlock.on-dark-caption` | `Launcher.Color.ControlPanel.Gradient` + `Overlay.Scrim.*` | [ ] |

## 3. 逐表面走查

### 3.1 主壳、操作面板与任务卡片
- [ ] `GameOperationsSplitButton` 双段 2 DIP 间隙清晰；主区触发主动作，右侧 `ChevronDown` 向上展开菜单（卸载项单独分隔）；Tab 单停靠、Enter/Space 执行、Alt+↓/F4 展开、ESC 收起归焦。
- [ ] 开启游玩记录时 `PlayTimeButton` 悬停展开今日时长（降动效瞬时定格），点击打开游戏报告。
- [ ] 状态面板设为「不显示」时主操作与任务入口保持可见；托盘仍正确反映启动中/运行中。
- [ ] 任务悬浮卡片位于主按钮上方 16 DIP，固定紧凑无折叠，不挤压主按钮或资讯区；ESC 不关闭任务，停止须确认并在收尾前阻止新任务。
- [ ] 首次安装准备对话框仅改独立路径草稿，关闭即放弃，显式点击安装或定位已有游戏才提交。

### 3.2 设置页
- [ ] 双栏外壳 + 无边框 `SurfaceContainerLow` 12 DIP 分组卡；左侧胶囊导航选中态清晰；顶部标题与 ✕ 居中对齐；切换分类正文回顶，保留草稿、高级配色折叠态与导航焦点。
- [ ] 底栏显示未保存态；保存中显示「正在保存…」与不定进度并锁定交互；失败恢复可重试，放弃后清除。
- [ ] **游戏**：窗口模式、游玩记录入口齐全；路径草稿变更时维护区显示实际已保存目录，并禁用目录/修复/卸载且给出原因。
- [ ] **下载与网络**：分组清晰，网络诊断返回内联结果条。
- [ ] **外观**：布尔项用 M3 `ToggleSwitch`，2–3 项短互斥用分段按钮；高级配色默认收起且折叠不致脏；文件夹壁纸提供「下一张壁纸」，视频背景显示音量与静音；改动即时预览主窗口。
- [ ] **高级**：诊断 / 网络兼容 / 数据与恢复分组清晰；重置保留危险按钮与确认。
- [ ] **关于**：顶部 `SurfaceContainer` 身份卡 + 链接/贡献者/特别感谢/默认折叠构建信息/法律信息；12 月 8 日彩蛋期验证 5 连击祝福与署名。

### 3.3 对话框族与 Snackbar
- [ ] 统一 `DialogSurface` 外壳（Basic 28 / Panel 16）；主执行动作在左、安全动作在右；破坏性确认无默认按钮且初始焦点在安全动作。
- [ ] Toast 采用 MD3 反色表面，无自动消失进度条（仅执行中显示底部 indeterminate 条），关闭钮 ≥36 DIP，悬停暂停计时。

### 3.4 首次设置向导
- [ ] 920×480 模态五段结构 + 860 双栏舞台；七步（欢迎 → 语言 → 协议 → 游戏路径 → 下载源 → 代理 → 复核）正常推进，协议步滚动到底才解锁勾选。
- [ ] 333ms 两段换页可连点中断；降动效瞬切。

### 3.5 日志、资源面板、游戏报告与崩溃窗口
- [ ] **日志查看器 / 导出**：列表可读，导出对话框四项复选框均具备本地化无障碍名称。
- [ ] **资源面板**：复选框改草稿、显示未保存状态；关闭/ESC/刷新/切来源或 UID 前弹放弃确认。
- [ ] **游戏报告**：注册模态栈，24h/7d/30d 分段切换、柱状图、折叠明细、近期任务与两步清空确认正常。
- [ ] **崩溃窗口（稳定冻结）**：隔离进程启动，700 固定宽，默认折叠技术详情，仅含「打开日志目录 / 复制详情 / 退出启动器」。

## 4. 自动化与人工验收边界

- **自动化覆盖**：`UiStyleContractTests`、`DesignTokenContrastTests`、`MaterialSchemeGeneratorTests`、`UiAccessibilityContractTests`、`HeadlessTests`、`Test-LocalizationContract.ps1`、`pwsh ./verify.ps1`。
- **人工必查**：真实 OS DPI 与多屏切换、系统字体缩放、任意壁纸下的焦点与 scrim 可读性、屏幕阅读器与完整键鼠操作。
