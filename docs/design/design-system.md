# 界面与 XAML 规范

## 主界面

主界面在 Avalonia `FluentTheme` 基础上实现 Material 3。颜色、形状、间距和控件尺寸优先复用 [App.axaml](../../src/Cafe.Launcher/App.axaml) 中的 `Launcher.*` 资源。修改共享样式前，先在[样式目录](../../src/Cafe.Launcher.UI/Views/Styles/)查找现有控件主题和使用位置。

- 在视图和数据模板中声明正确的 `x:DataType`，让编译绑定检查属性路径。界面文案使用[本地化资源](../dev/localization.md)。
- 避免硬编码色号、`Transparent`、裸圆角与裸间距，统一引用 `Launcher.*` 设计令牌；通过语义 `Classes` 挂接共享样式，不写内联 `Style`。
- 覆盖层 `ZIndex` 常量取自 `LauncherConstants` 且须写在覆盖层的**直接子项使用点**（写在样式内部根容器无效）。焦点在 Snackbar 内时 Esc 只关闭该消息，其余情况由模态栈注册表处理。
- 确认框复用 [ConfirmDialog](../../src/Cafe.Launcher.UI/Controls/ConfirmDialog.axaml) 和 `DialogSurface`。主操作在左，取消等安全操作在右。危险操作打开时聚焦安全按钮，避免按回车误删数据。
- [卸载对话框](../../src/Cafe.Launcher.UI/Views/UninstallDialog.axaml)在同一个 `Basic` 表面切换确认、执行和结果页。标题和关闭按钮放在固定的 `Toolbar` 中，省略 `Title` 时不占用默认标题行；正文独立滚动，重新打开时回到顶部。执行期间隐藏关闭按钮，保留最小化操作。
- [资源面板](../../src/Cafe.Launcher.UI/Views/ResourcePanelOverlay.axaml)在同一个 `Panel` 表面切换资源列表和 UID 管理页。每行资源用一个尾部带勾选框的 `CheckBox`，整行共用点击区域和键盘焦点。版本详情随正文滚动，底部操作固定。已有 UID 时，管理页的 Esc 只请求返回列表，关闭按钮请求关闭整个面板；取消放弃确认时恢复原控件的焦点。
- 图标按钮要有本地化的无障碍名称；键盘可达的控件要能看清焦点。检查浅色和深色下的默认、悬停、按下、禁用及选中状态。
- 沿用现有动效开关。减少动态效果时仍要能看清操作结果和进度。快速打开、关闭或切换内容时检查焦点和最终可见性。

## 消息反馈

先判断结果是否已可见、用户是否必须响应、稍后是否还要处理，再选择反馈位置。`MessageSeverity` 仅描述含义；同一次操作只在需要的位置反馈。

| 层级 | 适用场景 | 组件与行为 |
| --- | --- | --- |
| L0 控件 | 复制、选项切换 | [CopyFeedback](../../src/Cafe.Launcher.UI/Features/Diagnostics/CopyFeedback.cs) 让复制图标变为勾，2 秒后恢复。连续复制从最后一次成功重新计时。开关和选项直接体现结果。 |
| L1 临时消息 | 设置保存、恢复默认值、被遮挡的任务结果入口 | [Snackbar](../../src/Cafe.Launcher.UI/Views/MainWindowSnackbarOverlay.axaml) 在所有页面底部居中，一次一条，最多一个快捷操作。 |
| L2 页内消息 | 字段校验、保存失败、视频背景回退、初始化失败 | [InlineMessage](../../src/Cafe.Launcher.UI/Controls/InlineMessage.cs) 使用语义容器、图标、正文及可选说明和文字操作。放在字段下方、功能区内或页面顶部，问题解决后清除。滚动表单可用 `RevealOnShow` 在失败时露出消息。 |
| L3 持续状态 | 新版本、游戏任务、游戏操作失败 | 更新标记、[任务卡](../../src/Cafe.Launcher.UI/Views/GameTaskCard.axaml)和启动区的可关闭错误各自维护状态。任务执行时优先保证进度和控制按钮可见，启动失败仍保留任务结果。 |
| L4 对话框 | 用户必须决定的风险操作、用户主动查看的详情 | 确认卸载、修复损坏文件或放弃草稿。用户主动打开[错误详情](../../src/Cafe.Launcher.UI/Views/ErrorDetailsDialog.axaml)后先看原因与建议，可展开、复制安全技术详情或查看本地日志。关闭后焦点逐层返回入口。 |
| L5 独立报告 | 无法安全继续运行 | 由独立进程加载 Fluent 报告窗口。 |

### Snackbar 的展示与生命周期

- 使用 `Launcher.Color.InverseSurface`、`InverseOnSurface` 和 `InversePrimary`。4 DIP 圆角、`Launcher.Elevation.Shadow.Snackbar` 阴影，无描边、独立标题或严重度图标。正文优先一行，最多两行；需要完整阅读的信息放到页内或详情中。
- 纯消息默认 4 秒，超过 48 个 UTF-16 代码单元或含换行时为 10 秒。悬停或键盘焦点在消息内时暂停，两者均离开后重新完整计时。带操作的消息保留至执行、关闭或失效，并提供关闭按钮。业务功能应另有常规入口。
- 按到达顺序展示，合并相同的纯消息。独立的操作回调分别排队；同一业务键可原位替换，调用 `Withdraw` 可撤销当前或排队中的消息。
- 使用快速动效令牌（167 ms）从下方滑入淡显，退出向下淡出。减弱动效时直接切换。使用 `Polite` 播报，保持原焦点，Tab 可访问正文、操作和关闭按钮。

### 持续状态与恢复

- 前台能看到任务卡时直接更新卡片。普通面板遮挡结果时提供「查看结果」，回到前台或结束待处理决策后重新判断。查看结果沿用各面板的关闭流程，尊重未保存草稿和执行中的操作；卡片已可见或结果失效时撤销提醒。

## 独立崩溃报告窗口

主应用可能在主题或服务初始化时崩溃。宿主通过 `--crash-report` 启动独立的 [CrashReportApp](../../src/Cafe.Launcher/CrashReportApp.axaml)，单独加载 Fluent 控件主题和图标样式。报告进程没有主窗口的资源字典。修改[崩溃报告窗口](../../src/Cafe.Launcher.UI/Views/CrashReportWindow.axaml)时，在 `Window.Resources` 中维护局部 `Crash.*` 资源，避免依赖 `Launcher.*`。窗口自身的属性在局部资源之前解析，引用这些资源时使用 `DynamicResource`。

保留窗口宽度、最大高度和按内容调整高度的行为。用长异常消息和路径检查滚动、复制与关闭操作，确保文字放大后操作按钮仍可访问。

## 验证

小范围样式调整先运行 `pwsh ./test.ps1 -Suite Unit -FilterClass '*UiStyleContractTests'`。修改共享组件、交互或窗口布局时运行 `pwsh ./dev.ps1 ui`。颜色改动另查 [DesignTokenContrastTests](../../tests/Cafe.Launcher.Tests/DesignTokenContrastTests.cs)。[反馈交互](../../tests/Cafe.Launcher.HeadlessTests/MainWindowHeadlessTests.Feedback.cs)检查主要交互、键盘焦点和命中区域。实际桌面上的显示缩放、键盘焦点和屏幕阅读器行为需要人工确认。
