using System;
using Serilog.Events;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// <see cref="UnifiedLogger"/> 的薄兼容封装，保持既有公开签名不变。
/// 持有诊断实例的模块应优先使用实例门面；静态 <see cref="LogAsync"/> 与
/// <see cref="LogSync(LogEntrySeverity, string, string?)"/> 仅留给无法通过 DI 注入的调用点
/// （如组合根的 pre-DI 阶段、纯静态帮助类、跨进程转发与注册表代理读取）。
/// 新增的可注入模块不应再使用静态入口。
/// </summary>
internal sealed class LocalDiagnostics : ILauncherDiagnostics, IDisposable
{
    private readonly UnifiedLogger logger;

    /// <summary>
    /// 这个门面是否**拥有** <see cref="logger"/>。无参临时目录构造与容器「没有 UnifiedLogger、
    /// 由本类兜底自建」的路径（<see cref="Owning"/>）为 true；生产路径由组合根把 pre-DI 的
    /// 日志器经 <see cref="LocalDiagnostics(UnifiedLogger)"/> 注入，所有权留在进程，
    /// <c>Program.RunSession</c> 最后显式释放。不区分的话，自建日志器连同 Serilog 异步 sink 永远不会被释放。
    /// </summary>
    private readonly bool ownsLogger;

    /// <summary>
    /// 供静态入口使用的线程安全共享日志器引用，由组合根经 <see cref="RegisterSharedLogger"/> 注册一次。
    /// 通过 Volatile 读写避免加锁和陈旧读取；尚未注册（如 DI 初始化前）或已释放（如关闭阶段）时回退到
    /// <see cref="System.Diagnostics.Debug.WriteLine(string?)"/>。
    /// </summary>
    private static UnifiedLogger? syncLogger;

    /// <summary>
    /// 创建写入测试专用临时目录的 <see cref="LocalDiagnostics"/> 实例。
    /// 仅供测试项目（通过 <c>InternalsVisibleTo</c>）及遗留调用点使用；
    /// 生产代码应始终通过 DI 容器经 <see cref="LocalDiagnostics(UnifiedLogger)"/> 注入真实日志器。
    /// </summary>
    public LocalDiagnostics() : this(new UnifiedLogger(Path.Combine(
        Path.GetTempPath(),
        "Cafe.Launcher.Tests",
        Environment.ProcessId.ToString(CultureInfo.InvariantCulture))), ownsLogger: true)
    {
    }

    /// <summary>测试缝：暴露当前门面是否负责释放底层日志器。</summary>
    internal bool OwnsLoggerForTests => ownsLogger;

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
    /// 注册供静态 <see cref="LogAsync"/> 与 <see cref="LogSync(LogEntrySeverity, string, string?)"/>
    /// 使用的进程级共享日志器。由组合根统一登记，进程内先注册者生效——后续构造的容器（包括多容器测试）
    /// 不会覆盖共享静态引用，各自的实例门面仍使用自身注入的 <see cref="UnifiedLogger"/>。
    /// 返回本次调用是否成功完成登记。
    /// </summary>
    internal static bool RegisterSharedLogger(UnifiedLogger logger) =>
        Interlocked.CompareExchange(ref syncLogger, logger, null) is null;

    /// <summary>仅供测试项目（通过 <c>InternalsVisibleTo</c>）使用：在注册测试前后保存和恢复共享槽位。</summary>
    internal static UnifiedLogger? SharedLoggerForTests
    {
        get => Volatile.Read(ref syncLogger);
        set => Volatile.Write(ref syncLogger, value);
    }

    public string LogFilePath => logger.LogFilePath;

    /// <inheritdoc />
    public LogEntrySeverity MinimumLevel => FromSerilog(logger.MinimumLevel);

    /// <inheritdoc />
    public void SetMinimumLevel(LogEntrySeverity severity) => logger.SetMinimumLevel(UnifiedLogger.ToSerilog(severity));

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
            // 尽力写入：诊断日志绝不能导致应用崩溃。
        }
    }

    public Task ErrorAsync(string title, Exception exception, CancellationToken cancellationToken = default)
        => ErrorAsync(title, message: null, exception, cancellationToken);

    /// <summary>
    /// 记录附带上下文消息的错误异常，使调用方在说明失败步骤的同时保持
    /// <paramref name="title"/> 仅用于日志约定的模块标签。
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
    /// 各异步日志门面方法的统一实现，也是实例侧唯一的“永不抛异常”包装层。
    /// 虽然 <see cref="UnifiedLogger.LogAsync"/> 自身也会吞掉异常，但在此统一兜底可让调用方无需关心内部细节，
    /// 并集中处理即发即弃写入所需的 <c>ConfigureAwait(false)</c>。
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
            // 尽力写入：诊断日志绝不能导致应用崩溃。
        }
    }

    /// <summary>
    /// 供异步方法（含 catch/finally 块）使用的静态异步日志写入入口。
    /// 相比 <see cref="LogSync(LogEntrySeverity, string, string?)"/> 更推荐在异步路径中调用以保持一致。
    /// Serilog 异步 sink 采用非阻塞入队（bufferSize 为 10000），队满时丢弃事件并通过 SelfLog 报告而非阻塞。
    /// 尚未注册日志器或日志器已释放时回退到 Debug.WriteLine。
    /// </summary>
    public static Task LogAsync(LogEntrySeverity severity, string title, string? message = null)
        => LogViaSharedAsync(severity, title, message);

    /// <summary>
    /// 供同步上下文（如静态方法）使用的 Info 级别同步日志写入入口。
    /// 可用时写入已注册的共享 <see cref="UnifiedLogger"/>，否则回退到 Debug.WriteLine。
    /// 在异步方法中建议改用 <see cref="LogAsync(LogEntrySeverity, string, string?)"/> 以保持一致。
    /// </summary>
    public static void LogSync(string title, string message)
        => LogSync(LogEntrySeverity.Info, title, message);

    /// <summary>
    /// 供同步上下文使用、可指定日志级别的静态同步日志写入入口。
    /// </summary>
    public static void LogSync(LogEntrySeverity severity, string title, string? message = null)
        => LogViaSharedSync(severity, title, message);

    /// <summary>
    /// 静态异步入口的共同实现。未注册或写入失败时统一回退到 Debug 输出，并以枚举值本身作为级别标签。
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
            // 尽力写入：诊断日志绝不能导致应用崩溃。
        }

        DebugWriteFallback(severity, title, message);
    }

    /// <summary>
    /// 静态同步入口的共同实现。未注册或写入失败时统一回退到 Debug 输出。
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
            // 尽力写入：诊断日志绝不能导致应用崩溃。
        }

        DebugWriteFallback(severity, title, message);
    }

    private static void DebugWriteFallback(LogEntrySeverity severity, string title, string? message) =>
        System.Diagnostics.Debug.WriteLine($"{DateTimeOffset.Now:O} [{severity}] [{title}] {message}");
}
