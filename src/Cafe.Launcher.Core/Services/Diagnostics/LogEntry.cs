using System;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>统一日志条目的严重级别。</summary>
public enum LogEntrySeverity
{
    Verbose,
    Debug,
    Info,
    Warn,
    Error,
    Fatal
}
