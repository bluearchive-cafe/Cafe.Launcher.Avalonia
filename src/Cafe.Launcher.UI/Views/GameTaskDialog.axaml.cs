using Avalonia.Controls;

namespace Cafe.Launcher.UI.Views;

/// <summary>安装准备阶段使用共享模态层；实际执行进度与结果展示位于 <see cref="GameTaskCard"/>。</summary>
internal partial class GameTaskDialog : UserControl
{
    public GameTaskDialog() => InitializeComponent();
}
