using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Testing;

/// <summary>一次 <see cref="IErrorDiagnostics.RecordAsync"/> 调用的完整记录。</summary>
public readonly record struct HandledError(
    string Context,
    Exception Exception);

/// <summary>
/// 记录型 <see cref="IErrorDiagnostics"/> 替身（无 mocking 框架）。
/// </summary>
public sealed class RecordingErrorDiagnostics : IErrorDiagnostics
{
    /// <summary>按调用顺序记录的全部错误。</summary>
    public List<HandledError> Handled { get; } = [];

    public int HandleErrorCount => Handled.Count;

    public string? LastContext => Handled.Count == 0 ? null : Handled[^1].Context;

    public Exception? LastException => Handled.Count == 0 ? null : Handled[^1].Exception;

    public Task RecordAsync(string context, Exception exception)
    {
        Handled.Add(new HandledError(context, exception));
        return Task.CompletedTask;
    }
}
