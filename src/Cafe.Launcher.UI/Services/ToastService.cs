using System;

using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 集中管理瞬态 toast 通知的服务。
/// 订阅方（如主 ViewModel）监听 <see cref="ToastRaised"/> 事件以在 UI 中展示通知。
/// </summary>
internal sealed class ToastService
{
    /// <summary>
    /// 需要展示一条 toast 通知时触发。
    /// </summary>
    public event Action<ToastNotification>? ToastRaised;

    /// <summary>
    /// 显示一条在 <paramref name="severity"/> 对应时长档位后自动消失的 toast。
    /// </summary>
    /// <param name="message">toast 展示的文本内容。</param>
    /// <param name="severity">严重级别，决定图标、颜色和默认展示时长档位。</param>
    /// <param name="duration">展示时长档位；为 <see langword="null"/> 时使用严重级别对应的默认值。</param>
    public void Show(string message, ToastSeverity severity = ToastSeverity.Info, ToastDuration? duration = null) =>
        Show(new ToastOptions
        {
            Message = message,
            Severity = severity,
            Duration = duration
        });

    /// <summary>
    /// 使用结构化内容与可选操作按钮显示一条 toast。
    /// </summary>
    public void Show(ToastOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ToastRaised?.Invoke(new ToastNotification
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = options.Title,
            Message = options.Message,
            Severity = options.Severity,
            Duration = options.Duration ?? ToastDurations.ForSeverity(options.Severity),
            CreatedAt = DateTimeOffset.Now,
            PrimaryAction = options.PrimaryAction,
            SecondaryAction = options.SecondaryAction
        });
    }

    public void ShowError(string message) => Show(message, ToastSeverity.Error);
    public void ShowSuccess(string message) => Show(message, ToastSeverity.Success);
    public void ShowWarning(string message) => Show(message, ToastSeverity.Warning);
}
