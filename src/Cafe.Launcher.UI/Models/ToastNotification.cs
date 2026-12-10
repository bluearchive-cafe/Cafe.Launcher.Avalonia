using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Models;

/// <summary>Describes an asynchronous action presented by a toast notification.</summary>
/// <param name="Label">Localized label displayed for the action.</param>
/// <param name="ExecuteAsync">Operation executed when the user selects the action.</param>
/// <param name="Timeout">Maximum duration for <paramref name="ExecuteAsync"/> before cancellation.</param>
internal sealed record ToastAction(
    string Label,
    Func<CancellationToken, Task<ToastActionResult>> ExecuteAsync,
    TimeSpan? Timeout = null);

/// <summary>Represents the outcome of a toast action execution.</summary>
internal sealed record ToastActionResult
{
    private ToastActionResult(bool isSuccess, string? message, string? title)
    {
        IsSuccess = isSuccess;
        Message = message;
        Title = title;
    }

    /// <summary>Gets whether the action completed successfully.</summary>
    public bool IsSuccess { get; }

    /// <summary>Gets the user-safe failure message when the action did not succeed.</summary>
    public string? Message { get; }

    /// <summary>Gets the optional title that replaces the toast title after a failure.</summary>
    public string? Title { get; }

    /// <summary>Creates a successful action result.</summary>
    public static ToastActionResult Success() => new(true, null, null);

    /// <summary>Creates a failed action result with a user-safe message.</summary>
    public static ToastActionResult Failure(string message, string? title = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new ToastActionResult(false, message, title);
    }
}

/// <summary>Configures the content, severity, lifetime, and actions of a toast notification.</summary>
internal sealed class ToastOptions
{
    public string? Title { get; init; }
    public required string Message { get; init; }
    public ToastSeverity Severity { get; init; } = ToastSeverity.Info;

    /// <summary>
    /// Gets the tier that decides how long the toast stays on screen before it disappears.
    /// Leave it <see langword="null"/> for the severity's tier from <see cref="ToastDurations"/>.
    /// </summary>
    public ToastDuration? Duration { get; init; }

    public ToastAction? PrimaryAction { get; init; }
    public ToastAction? SecondaryAction { get; init; }
}

/// <summary>
/// Represents a single toast notification to be displayed in the UI.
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

    /// <summary>Gets the tier that decides how long the toast stays on screen.</summary>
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
