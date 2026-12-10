using System;
using Serilog.Events;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// Thin compatibility wrapper around <see cref="UnifiedLogger"/>.
/// All public signatures are preserved so existing call sites compile unchanged.
/// 实例侧门面是拥有诊断实例的模块的首选；静态 <see cref="LogAsync"/>/
/// <see cref="LogSync"/> 仅留给没有注入缝的调用点——组合根（App/Program 的
/// pre-DI 阶段）、纯静态帮助类（ExternalLinkService、跨进程转发、注册表代
/// 理读取）。新的可注入模块不要再走静态入口（R2-c11①）。
/// </summary>
internal sealed class LocalDiagnostics : ILauncherDiagnostics, IDisposable
{
    private readonly UnifiedLogger logger;

    /// <summary>
    /// 这个门面是否**拥有** <see cref="logger"/>。只有「容器里没有 UnifiedLogger、由本类兜底
    /// 自建」这一条路径为 true（Core-only 容器，例如单元测试的辅助容器）；生产路径由组合根
    /// 把 pre-DI 的日志器登记进容器，所有权留在进程，<c>Program.RunSession</c> 最后显式释放。
    /// 不区分的话，兜底日志器连同它的 Serilog 异步 sink 永远不会被释放。
    /// </summary>
    private readonly bool ownsLogger;

    /// <summary>
    /// Thread-safe static reference used by the static entry points to reach the
    /// logger registered once by the composition root (see
    /// <see cref="RegisterSharedLogger"/>). Uses Volatile.Read/Write to avoid
    /// stale reads without locking. Falls back to Debug.WriteLine when no logger
    /// has been registered (e.g. before DI init, or after disposal during shutdown).
    /// </summary>
    private static UnifiedLogger? syncLogger;

    /// <summary>
    /// Creates a <see cref="LocalDiagnostics"/> writing to a test-only temporary directory.
    /// Only for use by test projects (see <c>InternalsVisibleTo</c>) and legacy call sites.
    /// Production code should always go through the DI container which provides the real
    /// <see cref="UnifiedLogger"/> path via <see cref="LocalDiagnostics(UnifiedLogger)"/>.
    /// </summary>
    public LocalDiagnostics() : this(new UnifiedLogger(Path.Combine(
        Path.GetTempPath(),
        "Cafe.Launcher.Tests",
        Environment.ProcessId.ToString(CultureInfo.InvariantCulture))))
    {
    }

    public LocalDiagnostics(UnifiedLogger logger)
        : this(logger, ownsLogger: false)
    {
    }

    /// <summary>
    /// 兜底构造：调用方自建了日志器且不再有人释放它。容器会在释放本门面时一起释放它
    /// （登记的是工厂，容器拥有工厂产出的实例）。
    /// </summary>
    internal static LocalDiagnostics Owning(UnifiedLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return new LocalDiagnostics(logger, ownsLogger: true);
    }

    private LocalDiagnostics(UnifiedLogger logger, bool ownsLogger)
    {
        this.logger = logger;
        this.ownsLogger = ownsLogger;
    }

    /// <summary>仅释放本类自己兜底创建的日志器；注入进来的那一个由它的所有者释放。</summary>
    public void Dispose()
    {
        if (ownsLogger)
        {
            logger.Dispose();
        }
    }

    /// <summary>
    /// Registers the process-wide logger backing the static <see cref="LogAsync"/>
    /// and <see cref="LogSync"/> entry points. <see cref="Composition.ServiceConfiguration"/>
    /// 是唯一的登记所有方（R2-c12）；按进程先注册者胜——此后构造的容器（包括
    /// 多容器测试）不得改绑共享静态缝，各自的实例门面走自己注入的
    /// <see cref="UnifiedLogger"/>。返回是否由本次调用完成登记。
    /// </summary>
    internal static bool RegisterSharedLogger(UnifiedLogger logger) =>
        Interlocked.CompareExchange(ref syncLogger, logger, null) is null;

    /// <summary>Only for test projects (see <c>InternalsVisibleTo</c>): save/restore the shared slot around registration tests.</summary>
    internal static UnifiedLogger? SharedLoggerForTests
    {
        get => Volatile.Read(ref syncLogger);
        set => Volatile.Write(ref syncLogger, value);
    }

    public string LogFilePath => logger.LogFilePath;

    /// <inheritdoc />
    public LogEntrySeverity MinimumLevel => FromSerilog(logger.MinimumLevel);

    /// <inheritdoc />
    public void SetMinimumLevel(LogEntrySeverity severity) => logger.SetMinimumLevel(ToSerilog(severity));

    private static LogEventLevel ToSerilog(LogEntrySeverity severity) => severity switch
    {
        LogEntrySeverity.Verbose => LogEventLevel.Verbose,
        LogEntrySeverity.Debug => LogEventLevel.Debug,
        LogEntrySeverity.Info => LogEventLevel.Information,
        LogEntrySeverity.Warn => LogEventLevel.Warning,
        LogEntrySeverity.Error => LogEventLevel.Error,
        LogEntrySeverity.Fatal => LogEventLevel.Fatal,
        _ => LogEventLevel.Information
    };

    private static LogEntrySeverity FromSerilog(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogEntrySeverity.Verbose,
        LogEventLevel.Debug => LogEntrySeverity.Debug,
        LogEventLevel.Information => LogEntrySeverity.Info,
        LogEventLevel.Warning => LogEntrySeverity.Warn,
        LogEventLevel.Error => LogEntrySeverity.Error,
        LogEventLevel.Fatal => LogEntrySeverity.Fatal,
        _ => LogEntrySeverity.Info
    };

    /// <summary><see cref="ILauncherDiagnostics"/>：同步诊断，直接写入本实例持有的日志器。</summary>
    public void LogMessage(LogEntrySeverity severity, string title, string? message = null)
    {
        try
        {
            logger.Log(severity, title, message: message);
        }
        catch
        {
            // Best-effort — diagnostic logging must never crash the app.
        }
    }

    public Task ErrorAsync(string title, Exception exception, CancellationToken cancellationToken = default)
        => ErrorAsync(title, message: null, exception, cancellationToken);

    /// <summary>
    /// Error carrying a caller-supplied context message alongside the exception, so callers that
    /// need to name the failed step keep <paramref name="title"/> free for the module tag the
    /// log conventions require.
    /// </summary>
    public Task ErrorAsync(
        string title,
        string? message,
        Exception exception,
        CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Error, title, message, exception, cancellationToken);

    public Task MessageAsync(string title, string message, CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Info, title, message, exception: null, cancellationToken);

    public Task VerboseAsync(
        string title,
        string? message = null,
        CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Verbose, title, message, exception: null, cancellationToken);

    public Task DebugAsync(
        string title,
        string? message = null,
        CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Debug, title, message, exception: null, cancellationToken);

    public Task WarningAsync(
        string title,
        string message,
        CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Warn, title, message, exception: null, cancellationToken);

    public Task FatalAsync(
        string title,
        Exception exception,
        CancellationToken cancellationToken = default)
        => TryLogAsync(LogEntrySeverity.Fatal, title, message: null, exception, cancellationToken);

    /// <summary>
    /// The six facades' single implementation — the only 「永不抛」 wrapper on the instance side.
    /// <see cref="UnifiedLogger.LogAsync"/> already swallows its own failures; wrapping once here
    /// is what lets each call site stay unaware of that guarantee, and it is also where the
    /// <c>ConfigureAwait(false)</c> for these fire-and-forget writes lives.
    /// </summary>
    private async Task TryLogAsync(
        LogEntrySeverity severity,
        string title,
        string? message,
        Exception? exception,
        CancellationToken cancellationToken)
    {
        try
        {
            await logger.LogAsync(severity, title, message: message, exception: exception,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort — diagnostic logging must never crash the app.
        }
    }

    /// <summary>
    /// Asynchronous log write for use inside async methods, including catch/finally blocks.
    /// Preferred over the blocking <see cref="LogSync(LogEntrySeverity,string,string?)"/>:
    /// sync-over-async stalls the UI thread whenever the Serilog async sink buffer is full
    /// or the log file is contended (e.g. held open by the log viewer).
    /// Falls back to Debug.WriteLine when no logger has been registered yet or after disposal.
    /// </summary>
    public static Task LogAsync(LogEntrySeverity severity, string title, string? message = null)
        => LogViaSharedAsync(severity, title, message);

    /// <summary>
    /// Synchronous log write for use in synchronous contexts (e.g. static methods).
    /// Writes through the DI-resolved UnifiedLogger when available, falling back to
    /// Debug.WriteLine if no DI logger has been registered yet or after disposal.
    /// Inside async methods prefer <see cref="LogAsync(LogEntrySeverity,string,string?)"/>
    /// to avoid blocking the calling thread on sink backpressure.
    /// </summary>
    public static void LogSync(string title, string message)
        => LogSync(LogEntrySeverity.Info, title, message);

    /// <summary>
    /// Synchronous log write with explicit severity for synchronous contexts.
    /// </summary>
    public static void LogSync(LogEntrySeverity severity, string title, string? message = null)
        => LogViaSharedSync(severity, title, message);

    /// <summary>
    /// 静态入口的共同实现。回退行按要求用严重级本身而不是硬编码文本：
    /// 收敛前 <see cref="LogSync(string,string)"/> 那条写的是 <c>[INFO]</c>，现在与另一条一致写成
    /// <c>[Info]</c>——两处格式不同本就是手工展开留下的痕迹。
    /// </summary>
    private static async Task LogViaSharedAsync(LogEntrySeverity severity, string title, string? message)
    {
        try
        {
            var logger = Volatile.Read(ref syncLogger);
            if (logger is not null)
            {
                await logger.LogAsync(severity, title, message: message).ConfigureAwait(false);
                return;
            }
        }
        catch
        {
            // Best-effort — diagnostic logging must never crash the app.
        }

        DebugWriteFallback(severity, title, message);
    }

    /// <summary>
    /// 静态入口的同步实现。写入失败同样落到回退行（与收敛前一致：catch 之后并不 return）。
    /// </summary>
    private static void LogViaSharedSync(LogEntrySeverity severity, string title, string? message)
    {
        try
        {
            var logger = Volatile.Read(ref syncLogger);
            if (logger is not null)
            {
                logger.Log(severity, title, message: message);
                return;
            }
        }
        catch
        {
            // Best-effort — diagnostic logging must never crash the app.
        }

        DebugWriteFallback(severity, title, message);
    }

    private static void DebugWriteFallback(LogEntrySeverity severity, string title, string? message) =>
        System.Diagnostics.Debug.WriteLine($"{DateTimeOffset.Now:O} [{severity}] [{title}] {message}");
}
