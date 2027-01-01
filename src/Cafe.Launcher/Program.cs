using Avalonia;
using Avalonia.Threading;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Constants;
using Cafe.Launcher.Composition;
using Cafe.Launcher.Services;
using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Services.Diagnostics;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher;

sealed class Program
{
    private const string MutexName = @"Local\Cafe_Launcher_SI";
    private const string ShowWindowSignalName = @"Local\Cafe_Launcher_SI_Show";

    /// <summary>
    /// 在 Debug 构建中默认隔离单实例端点（附加 <c>_Dev</c> 及可选的自定义实例名后缀），
    /// 避免开发调试时误激活已安装的正式启动器，并支持通过不同实例名并行运行多个调试实例；
    /// Release 构建保持正式标识（返回空字符串）。
    /// </summary>
    internal static string GetSingleInstanceSuffix(string? configuredInstanceName = null)
    {
#if DEBUG
        var suffix = "_Dev";
        if (!string.IsNullOrWhiteSpace(configuredInstanceName))
        {
            var chars = configuredInstanceName.Trim()
                .Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')
                .ToArray();
            var normalized = new string(chars).Trim('_');
            if (normalized.Length > 0)
            {
                suffix += "_" + normalized;
            }
        }
        return suffix;
#else
        return string.Empty;
#endif
    }

    /// <summary>
    /// Unix 单实例锁的名称（仅用作锁套接字文件名的哈希键）：.NET 的 <c>Local\</c>
    /// 命名空间在 Unix 上按 POSIX 会话隔离，无法承载跨启动环境的单实例语义，
    /// 因此 Unix 的所有权判定走数据根内的锁套接字，互斥量仅在 Windows 使用。
    /// </summary>
    internal const string LockSignalName = @"Local\Cafe_Launcher_SI_Lock";

    /// <summary>
    /// 首个实例用于监听启动游戏请求的跨进程信号名，使后续带 <c>--launch-game</c> 的调用
    /// 能将请求转发给已运行的实例，而不会启动重复进程。
    /// </summary>
    internal const string LaunchGameSignalName = @"Local\Cafe_Launcher_SI_LaunchGame";

    /// <summary>通过完整启动器流程直接启动游戏的命令行参数。</summary>
    internal const string LaunchGameArgument = Cafe.Launcher.Core.Constants.LauncherConstants.LaunchGameArgument;

    /// <summary>独立崩溃报告应用使用的内部命令行参数。</summary>
    internal const string CrashReportArgument = "--crash-report";

    /// <summary>
    /// 当当前进程携带 <see cref="LaunchGameArgument"/> 启动并获得单实例所有权时为 <c>true</c>，
    /// 应用将在初始状态刷新后自动启动游戏。由 <see cref="Main"/> 维护。
    /// </summary>
    internal static bool LaunchGameRequested { get; private set; }

    /// <summary>
    /// 首个实例持有的跨进程启动游戏信号端点。在 <see cref="Main"/> 获得单实例所有权并完成绑定后赋值，
    /// 由 <see cref="App"/> 的启动游戏监听器轮询，并随 <see cref="Main"/> 释放。
    /// </summary>
    internal static CrossProcessLaunchSignal? LaunchGameSignal { get; private set; }

    /// <summary>
    /// 首个实例持有的跨进程显示窗口信号端点。在 <see cref="Main"/> 获得单实例所有权并完成绑定后赋值，
    /// 由 <see cref="App"/> 的显示窗口监听器轮询，并随 <see cref="Main"/> 释放。
    /// </summary>
    internal static CrossProcessLaunchSignal? ShowWindowSignal { get; private set; }

    /// <summary>
    /// 进程启动时启动器配置文件与游戏配置文件均不存在时为 <c>true</c>。
    /// 供 <see cref="App"/> 在常规刷新前展示首次启动引导向导。
    /// </summary>
    internal static bool FirstLaunch { get; private set; }

    /// <summary>
    /// 在 DI 容器建立前解析的进程级 <see cref="LauncherDataRoot"/>。
    /// <see cref="App"/> 会将其传入 <see cref="ServiceConfiguration.AddLauncherServices"/>，
    /// 确保 DI 前置诊断与 DI 服务始终共享同一个数据根目录。
    /// </summary>
    internal static LauncherDataRoot? PreDiDataRoot { get; private set; }

    /// <summary>
    /// 在 DI 容器建立前创建的 <see cref="UnifiedLogger"/> 实例。
    /// 由 <see cref="App"/> 复用，使崩溃处理与应用日志共享同一个日志器。
    /// </summary>
    internal static UnifiedLogger? PreDiLogger { get; private set; }

    /// <summary>独立崩溃报告模式下供 <see cref="CrashReportApp"/> 打开的快照文件路径。</summary>
    internal static string? CrashReportPath { get; private set; }

    /// <summary>在 DI 容器构建完成后由 <see cref="App"/> 赋值。</summary>
    internal static ServiceProvider? ServiceProvider { get; set; }

    [STAThread]
    public static void Main(string[] args)
    {
        if (MaintenanceNotificationHost.TryRun(args))
        {
            return;
        }

        if (TryGetCrashReportPath(args, out var crashReportPath))
        {
            CrashReportPath = crashReportPath;
            Environment.ExitCode = RunCrashReporter(
                () => BuildCrashReportApp().StartWithClassicDesktopLifetime(args));
            return;
        }

        if (TryHandleCommandLine(args, Console.Out))
        {
            return;
        }

        // 进程数据根在此解析一次：随后所有 DI 前置组件（崩溃快照、日志器、首启探测、
        // 单实例信号）与 DI 容器共用同一个实例。解析与快照存储构造纳入同一兜底，
        // 失败时退化到临时目录，保证致命崩溃报告路径仍可启动。
        var (dataRoot, reportStore) = ResolveDataRootAndReportStore(ResolveProcessDataRoot);
        PreDiDataRoot = dataRoot;
        UnifiedLogger crashLogger;
        try
        {
            crashLogger = new UnifiedLogger(dataRoot.LogDirectory, BuildInfo.Identity);
        }
        catch (Exception exception)
        {
            // 诊断初始化本身失败；快照存储仍具备临时目录回退能力，可在无 DI 情况下拉起独立崩溃报告进程。
            var emergencyCrashService = new FatalCrashService(
                logger: null,
                reportStore,
                new CrashReporterLauncher(),
                BuildInfo.Identity);
            emergencyCrashService.HandleUnhandledCrash(CrashOrigin.DiagnosticsInitialization, exception);
            Environment.ExitCode = 1;
            return;
        }

        PreDiLogger = crashLogger;
        LauncherLog.BindProcessLogger(crashLogger);
        var fatalCrashService = new FatalCrashService(
            crashLogger,
            reportStore,
            new CrashReporterLauncher(),
            BuildInfo.Identity);
        SetupCrashHandling(crashLogger, fatalCrashService);

        var sessionFailureCaptured = false;
        try
        {
            // 独立崩溃报告进程已在上方绕过此握手；正常启动仍会转发到首个实例，避免启动重复进程。
#if VIDEO_RETENTION_TEST
            const string instanceSuffix = "_VideoRetentionTest";
#else
            string instanceSuffix = GetSingleInstanceSuffix(
                Environment.GetEnvironmentVariable("CAFE_LAUNCHER_DEV_INSTANCE"));
#endif
            using var launchBridge = new CrossProcessLaunchBridge(
                LaunchGameSignalName + instanceSuffix, ShowWindowSignalName + instanceSuffix, LockSignalName + instanceSuffix, dataRoot);
            if (!launchBridge.TryEnterSingleInstance(MutexName + instanceSuffix, args))
            {
                return;
            }

            reportStore.CleanupOldReports();

            LaunchGameSignal = launchBridge.Signal;
            ShowWindowSignal = launchBridge.ShowSignal;
            LaunchGameRequested = HasLaunchGameArgument(args);
            FirstLaunch = DetectFirstLaunch(dataRoot);

            RunSession(
                crashLogger,
                () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args),
                exception =>
                {
                    sessionFailureCaptured = true;
                    fatalCrashService.HandleUnhandledCrash(CrashOrigin.Main, exception);
                });

            Environment.ExitCode = 0;
        }
        catch (Exception exception)
        {
            if (!sessionFailureCaptured)
            {
                fatalCrashService.HandleUnhandledCrash(CrashOrigin.Main, exception);
            }

            Environment.ExitCode = 1;
        }
        finally
        {
            PreDiLogger?.Dispose();
        }
    }

    /// <summary>
    /// 以与 <see cref="Main"/> 相同的临时目录回退策略解析数据根，
    /// 确保独立崩溃报告进程也不会因数据根解析失败而崩溃。
    /// </summary>
    internal static LauncherDataRoot ResolveDataRootWithFallback(Func<LauncherDataRoot> resolveRoot)
    {
        ArgumentNullException.ThrowIfNull(resolveRoot);
        try
        {
            return resolveRoot();
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Falling back to the temp data root: {exception}");
            return CreateFallbackDataRoot();
        }
    }

    internal static LauncherDataRoot ResolveProcessDataRoot() =>
        LauncherDataRoot.ForCurrentProcess(
            LauncherProfiles.Cafe.ProductName,
            LauncherProfiles.BlueArchiveJapan.RuntimeId);

    private static LauncherDataRoot CreateFallbackDataRoot() =>
        new(
            Path.Combine(Path.GetTempPath(), LauncherDataRoot.TempFolderName),
            LauncherProfiles.BlueArchiveJapan.RuntimeId);

    private static CrashReportStore CreateCrashReportStore(LauncherDataRoot root) =>
        new(root, CrashReportStore.DefaultFallbackDirectory, BuildInfo.Identity);

    /// <summary>
    /// 在同一兜底保护内解析进程数据根并构建崩溃快照存储。任一步骤发生异常（如环境异常、
    /// 路径不可写或无法解析）都不能在崩溃处理建立前逃逸出 <see cref="Main"/>，以保证所有
    /// 不可恢复的崩溃都能呈现诊断界面；降级后的数据根位于临时目录下，与快照存储自身的
    /// 回退目录一致。
    /// </summary>
    internal static (LauncherDataRoot Root, CrashReportStore Store) ResolveDataRootAndReportStore(
        Func<LauncherDataRoot> resolveRoot)
    {
        try
        {
            var root = resolveRoot();
            return (root, CreateCrashReportStore(root));
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Falling back to the temp data root: {exception}");
            var fallback = CreateFallbackDataRoot();
            return (fallback, CreateCrashReportStore(fallback));
        }
    }

    internal static bool TryHandleCommandLine(string[] args, TextWriter output)
    {
        if (args.Length != 1 ||
            !string.Equals(args[0], "--version", StringComparison.Ordinal))
        {
            return false;
        }

        var version = LauncherBuildIdentity.FromAssembly(typeof(Program).Assembly).LauncherVersion;
        output.WriteLine(version);
        return true;
    }

    /// <summary>严格区分大小写地精确匹配 <see cref="LaunchGameArgument"/>，不接受前缀或大小写变体。</summary>
    internal static bool HasLaunchGameArgument(string[] args) =>
        args.Any(argument => string.Equals(argument, LaunchGameArgument, StringComparison.Ordinal));

    internal static bool TryGetCrashReportPath(string[] args, out string? path)
    {
        path = null;
        if (args.Length == 0 || !string.Equals(args[0], CrashReportArgument, StringComparison.Ordinal))
        {
            return false;
        }

        if (args.Length == 1)
        {
            // 仅传入参数标志而无路径：崩溃进程未能持久化任何快照，报告进程将展示“快照不可用”界面而非无界面退出。
            return true;
        }

        if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
        {
            return false;
        }

        try
        {
            path = Path.GetFullPath(args[1]);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// 运行独立崩溃报告应用并返回进程退出码。报告界面属于终态诊断表面，绝不应返回成功码：
    /// 桌面生命周期在窗口正常关闭时会将 <see cref="Environment.ExitCode"/> 重置为 0，
    /// 因此此处固定返回 1，避免致命崩溃被误判为正常退出。
    /// </summary>
    internal static int RunCrashReporter(Func<int> startApplication)
    {
        ArgumentNullException.ThrowIfNull(startApplication);
        try
        {
            startApplication();
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Crash reporter failed: {exception}");
        }

        return 1;
    }

    internal static bool DetectFirstLaunch(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        return !File.Exists(dataRoot.SettingsPath) && !File.Exists(dataRoot.GameSettingsPath);
    }

    internal static void RunSession(
        UnifiedLogger logger,
        Action runApplication,
        Action<Exception>? handleCrash = null)
    {
        logger.WriteSessionStartAsync().GetAwaiter().GetResult();
        try
        {
            runApplication();
            logger.WriteSessionEndAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            if (handleCrash is null)
            {
                TryLogSync(logger, LogEntrySeverity.Fatal, "Main", ex);
            }
            else
            {
                handleCrash(ex);
            }

            throw;
        }
        finally
        {
            // 在所有日志写入完成后最后释放 DI 容器。
            // MS.DI 不会释放外部传入的单例实例，因此需显式释放共享的 UnifiedLogger 以刷空异步写入缓冲区。
            ServiceProvider?.Dispose();
            PreDiLogger?.Dispose();
        }
    }

    private static void SetupCrashHandling(UnifiedLogger logger, FatalCrashService fatalCrashService)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var exception = e.ExceptionObject as Exception
                            ?? new InvalidOperationException($"Unhandled object: {e.ExceptionObject}");
            fatalCrashService.HandleUnhandledCrash(CrashOrigin.AppDomainUnhandledException, exception);
            if (e.IsTerminating)
            {
                logger.Dispose();
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            TryLogSync(logger, LogEntrySeverity.Warn, "TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (!DispatcherExceptionPolicy.IsFatal(e.Exception))
            {
                // 取消属于退出清理控制流而非崩溃：FreeDesktop 托盘监听器（Avalonia 的 async void
                // DBusTrayIconImpl.WatchAsync）在退出释放图标时会将 OperationCanceledException
                // 重新抛到 UI 调度器。记录日志并允许正常退出，而不是上报崩溃。
                TryLogSync(
                    logger,
                    LogEntrySeverity.Warn,
                    "Dispatcher.OperationCanceled",
                    e.Exception,
                    "Cancellation surfaced on the UI dispatcher; treated as shutdown teardown.");
                e.Handled = true;
                return;
            }

            fatalCrashService.HandleUnhandledCrash(CrashOrigin.DispatcherUnhandledException, e.Exception);
            // 进程即将终止（Handled=false）；立即刷空异步日志写入器，避免外层 finally 未执行导致致命日志丢失。Dispose 是幂等的。
            logger.Dispose();
            e.Handled = false;
        };
    }

    private static void TryLogSync(
        UnifiedLogger logger,
        LogEntrySeverity severity,
        string source,
        Exception? exception,
        string? message = null)
    {
        try
        {
            logger.LogAsync(severity, source, message: message, exception: exception, cancellationToken: CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // 退出清理或致命失败期间的尽力而为诊断记录。
        }
    }

    // Avalonia 配置入口，切勿删除；可视化设计器也会使用此方法。
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    internal static AppBuilder BuildCrashReportApp()
        => AppBuilder.Configure<CrashReportApp>()
            .UsePlatformDetect()
            .LogToTrace();
}
