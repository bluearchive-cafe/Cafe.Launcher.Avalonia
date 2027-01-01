# 界面与 XAML 规范

## 主界面

主界面在 Avalonia `FluentTheme` 基础上实现 Material 3。颜色、形状、间距和控件尺寸优先复用 [App.axaml](../../src/Cafe.Launcher/App.axaml) 中的 `Launcher.*` 资源。修改共享样式前，先在[样式目录](../../src/Cafe.Launcher.UI/Views/Styles/)查找现有控件主题和使用位置。

- 在视图和数据模板中声明正确的 `x:DataType`，让编译绑定检查属性路径。界面文案使用[本地化资源](../dev/localization.md)。
- 避免硬编码色号、`Transparent`、裸圆角与裸间距，统一引用 `Launcher.*` 设计令牌；通过语义 `Classes` 挂接共享样式，不写内联 `Style`。
- 覆盖层 `ZIndex` 常量取自 `LauncherConstants` 且须写在覆盖层的**直接子项使用点**（写在样式内部根容器无效）；`ESC` 关闭统一走模态栈注册表处理。
- 确认框复用 [ConfirmDialog](../../src/Cafe.Launcher.UI/Controls/ConfirmDialog.axaml) 和 `DialogSurface`。主操作在左，取消等安全操作在右。危险操作打开时聚焦安全按钮，避免按回车误删数据。
- [卸载对话框](../../src/Cafe.Launcher.UI/Views/UninstallDialog.axaml)在同一个 `Basic` 表面切换确认、执行和结果页。标题和关闭按钮放在固定的 `Toolbar` 中，省略 `Title` 时不占用默认标题行；正文独立滚动，重新打开时回到顶部。执行期间隐藏关闭按钮，保留最小化操作。
- [资源面板](../../src/Cafe.Launcher.UI/Views/ResourcePanelOverlay.axaml)在同一个 `Panel` 表面切换资源列表和 UID 管理页。每行资源用一个尾部带勾选框的 `CheckBox`，整行共用点击区域和键盘焦点。版本详情随正文滚动，底部操作固定。已有 UID 时，管理页的 Esc 只请求返回列表，关闭按钮请求关闭整个面板；取消放弃确认时恢复原控件的焦点。
- 图标按钮要有本地化的无障碍名称；键盘可达的控件要能看清焦点。检查浅色和深色下的默认、悬停、按下、禁用及选中状态。
- 沿用现有动效开关。减少动态效果时仍要能看清操作结果和进度。快速打开、关闭或切换内容时检查焦点和最终可见性。

## 独立崩溃报告窗口

主应用可能在主题或服务初始化时崩溃。宿主通过 `--crash-report` 启动独立的 [CrashReportApp](../../src/Cafe.Launcher/CrashReportApp.axaml)，单独加载 Fluent 控件主题和图标样式。报告进程没有主窗口的资源字典。修改[崩溃报告窗口](../../src/Cafe.Launcher.UI/Views/CrashReportWindow.axaml)时，在 `Window.Resources` 中维护局部 `Crash.*` 资源，避免依赖 `Launcher.*`。窗口自身的属性在局部资源之前解析，引用这些资源时使用 `DynamicResource`。

保留窗口宽度、最大高度和按内容调整高度的行为。用长异常消息和路径检查滚动、复制与关闭操作，确保文字放大后操作按钮仍可访问。

## 验证

小范围样式调整先运行 `pwsh ./test.ps1 -Suite Unit -FilterClass '*UiStyleContractTests'`。修改共享组件、交互或窗口布局时运行 `pwsh ./dev.ps1 ui`。颜色改动另查 [DesignTokenContrastTests](../../tests/Cafe.Launcher.Tests/DesignTokenContrastTests.cs)。实际桌面上的显示缩放、键盘焦点和屏幕阅读器行为需要人工确认。
