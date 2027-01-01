using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Models;

internal sealed record SnackbarAction(string Label, Action Invoke, Action? Dismissed = null);

internal sealed partial class SnackbarMessage(
    string message, MessageSeverity severity, SnackbarAction? action = null, string? key = null) : ObservableObject
{
    public string Message { get; } = message;
    public MessageSeverity Severity { get; } = severity;
    public SnackbarAction? Action { get; } = action;
    public string? Key { get; } = key;
    public bool HasAction => Action is not null;
    public TimeSpan Duration => TimeSpan.FromSeconds(Message.Length > 48 || Message.Contains('\n') ? 10 : 4);
    [ObservableProperty] private bool isExiting;
}
