using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 首次关闭主窗口时的关闭行为选择对话框状态模型：
/// 维护当前选中的关闭行为（最小化到托盘 / 退出）与是否记住选择，
/// 确认后先关闭对话框再通知宿主保存偏好并执行关闭动作。
/// </summary>
internal sealed partial class CloseBehaviorPromptViewModel : ObservableObject
{
    private const string LogTitle = "CloseBehaviorPrompt";
    private readonly ILauncherDiagnostics diagnostics;

    public CloseBehaviorPromptViewModel(ILauncherDiagnostics diagnostics)
    {
        this.diagnostics = diagnostics;
    }

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private string selectedBehavior = CloseBehaviors.Minimize;

    [ObservableProperty]
    private bool rememberChoice = true;

    /// <summary>用户确认后触发，传入所选关闭行为与是否记住选择。</summary>
    public event Func<string, bool, Task>? Confirmed;

    public void Show(string initialBehavior)
    {
        SelectedBehavior = string.Equals(initialBehavior, CloseBehaviors.Exit, StringComparison.Ordinal)
            ? CloseBehaviors.Exit
            : CloseBehaviors.Minimize;
        RememberChoice = true;
        IsVisible = true;
    }

    [RelayCommand]
    private void Cancel() => IsVisible = false;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (!IsVisible)
        {
            return;
        }

        var behavior = string.Equals(SelectedBehavior, CloseBehaviors.Exit, StringComparison.Ordinal)
            ? CloseBehaviors.Exit
            : CloseBehaviors.Minimize;
        var remember = RememberChoice;
        IsVisible = false;

        var handlers = Confirmed;
        if (handlers is null)
        {
            return;
        }

        try
        {
            foreach (var handler in handlers.GetInvocationList())
            {
                await ((Func<string, bool, Task>)handler)(behavior, remember);
            }
        }
        catch (Exception exception)
        {
            await diagnostics.ErrorAsync(
                LogTitle,
                "Close behavior prompt confirmation handler failed.",
                exception,
                CancellationToken.None);
        }
    }
}
