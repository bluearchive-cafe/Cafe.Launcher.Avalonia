# ADR-040：对话框动作按 Fluent 对齐（顺序翻转、默认按钮、中性底色与仅键盘焦点）

- 状态：✅ 已接受（跨功能组件共享视觉基准后续由 [ADR-050](ADR-050-跨功能共享组件视觉基准.md) 统一；本 ADR 取代 ADR-015 中的旧动作顺序）
- 日期：2026-09-25
- 相关：[ADR-015](ADR-015-对话框家族v2统一框架.md)、[ADR-050](ADR-050-跨功能共享组件视觉基准.md)

## 背景

此前对话框沿用「取消在左、确认在右」与透明描边次要按钮，与 Windows Fluent `ContentDialog`（主操作在左、安全关闭在右、默认按钮带 Accent 与 Enter 触发、标准控件有静止中性填充）相反；同时无边框按钮聚焦时出现 2–4px 宽度跳动，且程序式/鼠标聚焦会显示多余焦点环。

## 决策

1. **动作顺序**：`StackPanel.confirm-actions` 内 do-it 动作（确认/下载/导出）在最左，安全动作（取消/稍后/关闭）在最右（设置工作区常驻页脚不适用此翻转）。
2. **默认按钮**：非破坏性确认设确认动作为默认按钮（强调填充、Enter 触发、初始焦点落于确认按钮）；破坏性确认（`IsDangerConfirm`）不设默认按钮，初始焦点保留在安全动作上，Enter 不触发破坏性操作。不使用窗口级 `Button.IsDefault`，由 `ConfirmDialog.DefaultActionCommand` 与冒泡 `KeyDown` 本地判定。
3. **中性底色与常驻焦点预留**：次要动作使用中性静止填充（`Launcher.Color.Dialog.Action.Background`，不跟随种子色）。动作带按钮无可见边框但常驻预留 2 DIP `BorderThickness`（透明 `BorderBrush`），`:focus-visible` 仅切换 `BorderBrush` 为 `FocusRing`，确保聚焦前后几何零位移。
4. **仅键盘导航显示焦点环**：全局禁用 Avalonia 默认 `FocusAdorner`，由各控件 `:focus-visible` 规则绘制焦点环；`OverlayFocusBehavior` 与 `ConfirmDialog` 的程序式聚焦统一使用 `NavigationMethod.Unspecified`，使打开叠层与鼠标点击不画环、仅按 Tab/方向键时显示。

## 备选方案与取舍

- **使用 Avalonia `Button.IsDefault`**：主窗口同时存在多个互斥 `ConfirmDialog` 实例，窗口级默认按钮归属无法局部约束。
- **破坏性确认也设默认按钮**：容易被误按 Enter 直接触发不可逆操作，刻意偏离 WinUI 默认规则。

## 后果

- 动作顺序、默认按钮落点、几何稳定与仅键盘焦点均由 `UiStyleContractTests` 与 `ConfirmDialogHeadlessTests` 守护。
