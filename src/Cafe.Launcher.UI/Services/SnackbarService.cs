using System;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>只接收可短暂显示的正文与一个可选快捷操作。业务方负责在状态失效时撤销。</summary>
internal sealed class SnackbarService
{
    public event Action<SnackbarMessage>? MessageEnqueued;
    public event Action<string>? Withdrawn;

    public void Show(string message, MessageSeverity severity = MessageSeverity.Info,
        SnackbarAction? action = null, string? key = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
            MessageEnqueued?.Invoke(new SnackbarMessage(message.Trim(), severity, action, key));
    }

    public void Withdraw(string key) => Withdrawn?.Invoke(key);
}
