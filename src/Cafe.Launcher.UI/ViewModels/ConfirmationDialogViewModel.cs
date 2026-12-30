using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 统一封装确认对话框家族的通用机制：可见性、提示文案以及取消/确认命令对。
/// 确认契约在此单点实现——先关闭对话框，再按订阅顺序依次调用订阅方并记录异常，
/// 防止单个异常处理器阻断关闭或导致会话崩溃。<see cref="DialogsViewModel"/> 为每个
/// 确认场景聚合一个实例；新增确认对话框只需添加一个字段与一段 AXAML。
/// </summary>
internal sealed partial class ConfirmationDialogViewModel : ObservableObject
{
    private const string LogTitle = "ConfirmationDialog";
    private readonly ILauncherDiagnostics diagnostics;
    private readonly string operationContext;

    /// <summary>使用实例级诊断服务与操作上下文创建一个确认对话框。</summary>
    public ConfirmationDialogViewModel(
        ILauncherDiagnostics diagnostics,
        string operationContext)
    {
        this.diagnostics = diagnostics;
        this.operationContext = operationContext;
        ShowCommand = new RelayCommand(Show);
        CancelCommand = new RelayCommand(Cancel);
        ConfirmCommand = new AsyncRelayCommand(ConfirmAsync);
    }

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private string message = "";

    /// <summary>用户确认且对话框关闭后触发。</summary>
    public event Func<Task>? Confirmed;

    /// <summary>显示对话框的命令（供纯 XAML 触发的界面使用）。</summary>
    public IRelayCommand ShowCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public IAsyncRelayCommand ConfirmCommand { get; }

    /// <summary>保持现有文案不变并显示确认对话框。</summary>
    public void Show() => IsVisible = true;

    /// <summary>使用指定的提示文案显示确认对话框。</summary>
    public void Show(string message)
    {
        Message = message;
        IsVisible = true;
    }

    private void Cancel() => IsVisible = false;

    private async Task ConfirmAsync()
    {
        IsVisible = false;
        try
        {
            await AsyncEvent.InvokeSequentiallyAsync(Confirmed);
        }
        catch (Exception exception)
        {
            await diagnostics.ErrorAsync(
                LogTitle,
                $"{operationContext} confirmation handler failed.",
                exception,
                CancellationToken.None);
        }
    }
}
