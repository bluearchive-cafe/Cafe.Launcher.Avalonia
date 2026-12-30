using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Models;

/// <summary>描述提示条中呈现的异步操作。</summary>
/// <param name="Label">界面上显示的操作按钮本地化文本。</param>
/// <param name="ExecuteAsync">用户触发该操作时执行的异步委托。</param>
/// <param name="Timeout"><paramref name="ExecuteAsync"/> 在自动取消前的最长执行时间。</param>
internal sealed record ToastAction(
    string Label,
    Func<CancellationToken, Task<ToastActionResult>> ExecuteAsync,
    TimeSpan? Timeout = null);

/// <summary>表示提示条操作的执行结果。</summary>
internal sealed record ToastActionResult
{
    private ToastActionResult(bool isSuccess, string? message, string? title)
    {
        IsSuccess = isSuccess;
        Message = message;
        Title = title;
    }

    /// <summary>获取操作是否执行成功。</summary>
    public bool IsSuccess { get; }

    /// <summary>获取操作失败时可向用户展示的错误消息。</summary>
    public string? Message { get; }

    /// <summary>获取操作失败后用于替换提示条标题的可选标题。</summary>
    public string? Title { get; }

    /// <summary>创建表示执行成功的操作结果。</summary>
    public static ToastActionResult Success() => new(true, null, null);

    /// <summary>创建包含用户可读错误消息的失败结果。</summary>
    public static ToastActionResult Failure(string message, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new ToastActionResult(false, message, title);
    }
}

/// <summary>配置提示条的内容、严重度、停留时长与可执行操作。</summary>
internal sealed class ToastOptions
{
    public string? Title { get; init; }
    public required string Message { get; init; }
    public ToastSeverity Severity { get; init; } = ToastSeverity.Info;

    /// <summary>
    /// 获取决定提示条在屏幕上停留时长的档位。
    /// 为 <see langword="null"/> 时，使用 <see cref="ToastDurations"/> 中对应严重度的默认档位。
    /// </summary>
    public ToastDuration? Duration { get; init; }

    public ToastAction? PrimaryAction { get; init; }
    public ToastAction? SecondaryAction { get; init; }
}

/// <summary>
/// 表示在 UI 中显示的单条提示条通知。
/// </summary>
internal sealed partial class ToastNotification : ObservableObject
{
    [ObservableProperty]
    private bool isExiting;

    [ObservableProperty]
    private bool isActionExecuting;

    [ObservableProperty]
    private string? title;

    [ObservableProperty]
    private string message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconKind))]
    [NotifyPropertyChangedFor(nameof(IsInfoSeverity))]
    [NotifyPropertyChangedFor(nameof(IsSuccessSeverity))]
    [NotifyPropertyChangedFor(nameof(IsWarningSeverity))]
    [NotifyPropertyChangedFor(nameof(IsErrorSeverity))]
    private ToastSeverity severity = ToastSeverity.Info;

    [ObservableProperty]
    private string severityLabel = "";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>获取决定提示条在屏幕上停留时长的档位。</summary>
    public ToastDuration Duration { get; set; } = ToastDuration.Brief;
    public DateTimeOffset CreatedAt { get; set; }
    public ToastAction? PrimaryAction { get; init; }
    public ToastAction? SecondaryAction { get; init; }
    public bool HasPrimaryAction => PrimaryAction is not null;
    public bool HasSecondaryAction => SecondaryAction is not null;
    public bool HasActions => HasPrimaryAction || HasSecondaryAction;
    public string PrimaryActionLabel => PrimaryAction?.Label ?? "";
    public string SecondaryActionLabel => SecondaryAction?.Label ?? "";

    public string IconKind => ToastSeverityProfile.For(Severity).IconKind;
    public bool IsInfoSeverity => Severity == ToastSeverity.Info;
    public bool IsSuccessSeverity => Severity == ToastSeverity.Success;
    public bool IsWarningSeverity => Severity == ToastSeverity.Warning;
    public bool IsErrorSeverity => Severity == ToastSeverity.Error;
}

public enum ToastSeverity
{
    Info,
    Success,
    Warning,
    Error
}
