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
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher;

sealed class Program
{
    private const string MutexName = @"Local\Cafe_Launcher_SI";
    private const string ShowWindowSignalName = @"Local\Cafe_Launcher_SI_Show";

    /// <summary>
    /// Unix 单实例锁的名字（只作锁套接字文件名的哈希键）：.NET 的 <c>Local\</c>
    /// 命名空间在 Unix 上按 POSIX 会话隔离，不能承载跨启动环境的单实例语义（ADR-034），
    /// 因此 Unix 的所有权判定走数据根内的锁套接字，互斥量只在 Windows 使用。
    /// </summary>
    internal const string LockSignalName = @"Local\Cafe_Launcher_SI_Lock";

    /// <summary>
    /// Signal the first instance raises its launch-game listener on, so a second
    /// <c>--launch-game</c> invocation forwards the request instead of starting
    /// a duplicate process.
    /// </summary>
    internal const string LaunchGameSignalName = @"Local\Cafe_Launcher_SI_LaunchGame";

    /// <summary>CLI argument that launches the game through the full launcher pipeline.</summary>
    internal const string LaunchGameArgument = Cafe.Launcher.Core.Constants.LauncherConstants.LaunchGameArgument;

    /// <summary>
    /// CLI argument that exposes conditional settings controls for diagnostics.
    /// This only affects the current process and is never persisted.
    /// </summary>
    internal const string ShowHiddenSettingsArgument = "--show-hidden-settings";

    /// <summary>Internal CLI argument used by the isolated crash-report application.</summary>
    internal const string CrashReportArgument = "--crash-report";

    /// <summary>
    /// True when this process itself was started with <see cref="LaunchGameArgument"/>
    /// and won the single-instance mutex: the app auto-launches the game after its
    /// initial state refresh. Managed by <see cref="Main"/>.
    /// </summary>
    internal static bool LaunchGameRequested { get; private set; }

    /// <summary>
    /// True when the launcher was started with <see cref="ShowHiddenSettingsArgument"/>.
    /// </summary>
    internal static bool ShowHiddenSettings { get; private set; }

    /// <summary>
    /// The cross-process launch-game signal endpoint owned by the first instance.
    /// Set by <see cref="Main"/> after the single-instance mutex is won and bound,
    /// then polled by the <see cref="App"/> launch-game listener. Disposed with <see cref="Main"/>.
    /// </summary>
    internal static CrossProcessLaunchSignal? LaunchGameSignal { get; private set; }

    /// <summary>
    /// The cross-process show-window signal endpoint owned by the first instance.
    /// Set by <see cref="Main"/> after the single-instance mutex is won and bound,
    /// then polled by the <see cref="App"/> show-window listener. Disposed with <see cref="Main"/>.
    /// </summary>
    internal static CrossProcessLaunchSignal? ShowWindowSignal { get; private set; }

    /// <summary>
    /// True when the launcher settings file is missing at process startup.
    /// Used by <see cref="App"/> to show the first-launch setup wizard before normal refresh.
    /// </summary>
    internal static bool FirstLaunch { get; private set; }

    /// <summary>
    /// The process-wide <see cref="LauncherDataRoot"/> resolved before DI exists.
    /// <see cref="App"/> passes this to <see cref="ServiceConfiguration.AddLauncherServices"/>
    /// so pre-DI diagnostics and DI services always share the exact same root.
    /// </summary>
    internal static LauncherDataRoot? PreDiDataRoot { get; private set; }

    /// <summary>
    /// The pre-DI <see cref="UnifiedLogger"/> created before the DI container
    /// exists. <see cref="App"/> consumes this so a single logger instance
    /// serves both crash handling and application logging.
    /// </summary>
    internal static UnifiedLogger? PreDiLogger { get; private set; }

    /// <summary>The process-wide fatal crash coordinator shared with application DI.</summary>
    internal static FatalCrashService? PreDiFatalCrashService { get; private set; }

    /// <summary>
    /// Set by <see cref="App"/> when the in-process crash window is shown. The desktop
    /// lifetime reports its own (zero) exit code for that shutdown, so the terminal
    /// result is applied by <see cref="ResolveSessionExitCode"/> after it returns.
    /// </summary>
    internal static bool FatalCrashExitRequested { get; set; }

    /// <summary>Snapshot opened by <see cref="CrashReportApp"/> in isolated reporter mode.</summary>
    internal static string? CrashReportPath { get; private set; }

    /// <summary>Set by <see cref="App"/> once the DI container is built.</summary>
    internal static ServiceProvider? ServiceProvider { get; set; }

    [STAThread]
    public static void Main(string[] args)
    {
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

        // 进程根在此解析一次：随后所有 pre-DI 落点（崩溃快照、日志器、首启探测、
        // 单实例信号）与 DI 容器共用同一个实例。解析与快照存储构造纳入同一兜底，
        // 失败时退化到临时根，保证 ADR-019 的报告路径仍可启动（AUD-ARCH-020）。
        var (dataRoot, reportStore) = ResolveDataRootAndReportStore(
            () => LauncherDataRoot.ForCurrentProcess(LauncherProfiles.Cafe.ProductName));
        PreDiDataRoot = dataRoot;
        UnifiedLogger crashLogger;
        try
        {
            crashLogger = new UnifiedLogger(dataRoot.LogDirectory, BuildInfo.Identity);
        }
        catch (Exception exception)
        {
            // Diagnostics initialization itself failed. The snapshot store still has a
            // temp-directory fallback and can start the isolated reporter without DI.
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
        PreDiFatalCrashService = fatalCrashService;
        SetupCrashHandling(crashLogger, fatalCrashService);

        var sessionFailureCaptured = false;
        try
        {
            // The isolated reporter bypasses this handshake above. Normal launches still
            // forward to the first instance instead of starting a duplicate process.
            var instanceSuffix = "";
#if DEBUG
            // The opt-in renderer prototype runs alongside the installed launcher.
            if (Environment.GetEnvironmentVariable("CAFE_VIDEO_PROTOTYPE") == "1")
            {
                instanceSuffix = "_VideoPrototype";
            }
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
            ShowHiddenSettings = HasShowHiddenSettingsArgument(args);
            FirstLaunch = DetectFirstLaunch(dataRoot);

            RunSession(
                crashLogger,
                () => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args),
                exception =>
                {
                    sessionFailureCaptured = true;
                    fatalCrashService.HandleUnhandledCrash(CrashOrigin.Main, exception);
                });

            Environment.ExitCode = ResolveSessionExitCode();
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
    /// Resolves a data root with the same temp-directory fallback used by <see cref="Main"/>,
    /// so the isolated crash reporter cannot crash on root-resolution failures either.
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

    private static LauncherDataRoot CreateFallbackDataRoot() =>
        new(Path.Combine(Path.GetTempPath(), "Cafe.Launcher"));

    /// <summary>
    /// Resolves the process data root and constructs the crash snapshot store inside a
    /// single fallback. A failure in either — environment quirks, an unwritable or
    /// unparsable root — must not escape <see cref="Main"/> before crash handling
    /// exists, because ADR-019 requires every unrecoverable crash to have a surface.
    /// The degraded root lives under the temp directory, where the store's own
    /// fallback directory already points.
    /// </summary>
    internal static (LauncherDataRoot Root, CrashReportStore Store) ResolveDataRootAndReportStore(
        Func<LauncherDataRoot> resolveRoot)
    {
        try
        {
            var root = resolveRoot();
            return (root, new CrashReportStore(
                root,
                CrashReportStore.DefaultFallbackDirectory,
                BuildInfo.Identity));
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Falling back to the temp data root: {exception}");
            var fallback = CreateFallbackDataRoot();
            return (fallback, new CrashReportStore(
                fallback,
                CrashReportStore.DefaultFallbackDirectory,
                BuildInfo.Identity));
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

    /// <summary>Matches <see cref="LaunchGameArgument"/> exactly; no prefixes, no casing tricks.</summary>
    internal static bool HasLaunchGameArgument(string[] args) =>
        args.Any(argument => string.Equals(argument, LaunchGameArgument, StringComparison.Ordinal));

    /// <summary>Matches <see cref="ShowHiddenSettingsArgument"/> exactly.</summary>
    internal static bool HasShowHiddenSettingsArgument(string[] args) =>
        args.Any(argument => string.Equals(argument, ShowHiddenSettingsArgument, StringComparison.Ordinal));

    internal static bool TryGetCrashReportPath(string[] args, out string? path)
    {
        path = null;
        if (args.Length == 0 || !string.Equals(args[0], CrashReportArgument, StringComparison.Ordinal))
        {
            return false;
        }

        if (args.Length == 1)
        {
            // Bare flag: the crashing process could not persist a snapshot anywhere, so the
            // reporter opens with its "snapshot unavailable" report rather than no surface.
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
    /// Runs the isolated reporter and returns the process exit code. The reporter is a
    /// terminal diagnostic surface, so it must never report success: the desktop lifetime
    /// resets <see cref="Environment.ExitCode"/> to its own (zero) value when the window
    /// closes cleanly, which would otherwise turn a fatal launch into a success code.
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

    /// <summary>
    /// Resolves the process exit code once the desktop lifetime has returned. A fatal
    /// crash is a terminal diagnostic outcome, so it must never surface as success —
    /// the lifetime's own exit code is zero for that shutdown.
    /// </summary>
    internal static int ResolveSessionExitCode() => FatalCrashExitRequested ? 1 : 0;

    private static bool DetectFirstLaunch(LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        return !File.Exists(dataRoot.SettingsPath);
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
                LogCrash(logger, "Main", ex);
            }
            else
            {
                handleCrash(ex);
            }

            throw;
        }
        finally
        {
            // Dispose the DI container last, after all log writes complete.
            // MS.DI does not dispose externally-provided singleton instances,
            // so the shared UnifiedLogger must be disposed explicitly to flush
            // the async sink buffer.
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
            try
            {
                logger.LogAsync(
                        LogEntrySeverity.Warn,
                        "TaskScheduler.UnobservedTaskException",
                        exception: e.Exception,
                        cancellationToken: CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch
            {
                // Unobserved task diagnostics are best-effort and are not fatal.
            }

            e.SetObserved();
        };

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (!DispatcherExceptionPolicy.IsFatal(e.Exception))
            {
                // Cancellation is teardown control flow, not a crash: the FreeDesktop tray
                // watcher (Avalonia's async void DBusTrayIconImpl.WatchAsync) rethrows its
                // OperationCanceledException onto the dispatcher when the icon is disposed at
                // exit. Log it and let shutdown finish instead of reporting a crash.
                LogNonFatalDispatcherCancellation(logger, e.Exception);
                e.Handled = true;
                return;
            }

            fatalCrashService.HandleUnhandledCrash(CrashOrigin.DispatcherUnhandledException, e.Exception);
            e.Handled = false;
        };
    }

    private static void LogNonFatalDispatcherCancellation(UnifiedLogger logger, Exception exception)
    {
        try
        {
            logger.LogAsync(
                    LogEntrySeverity.Warn,
                    "Dispatcher.OperationCanceled",
                    message: "Cancellation surfaced on the UI dispatcher; treated as shutdown teardown.",
                    exception: exception,
                    cancellationToken: CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // Best-effort diagnostics; the process is already shutting down.
        }
    }

    private static void LogCrash(UnifiedLogger logger, string source, Exception? exception)
    {
        try
        {
            logger.LogAsync(LogEntrySeverity.Fatal, source,
                exception: exception,
                cancellationToken: CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch
        {
            // Last resort — the process is already failing and no additional sink exists.
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
#if DEBUG
        if (Environment.GetEnvironmentVariable("CAFE_VIDEO_PROTOTYPE") == "1"
            && Environment.GetEnvironmentVariable("CAFE_VIDEO_PROTOTYPE_COMPOSITION") == "DirectComposition")
        {
            builder.With(new Win32PlatformOptions
            {
                CompositionMode = [Win32CompositionMode.DirectComposition, Win32CompositionMode.RedirectionSurface],
            });
        }
#endif
        return builder;
    }

    internal static AppBuilder BuildCrashReportApp()
        => AppBuilder.Configure<CrashReportApp>()
            .UsePlatformDetect()
            .LogToTrace();
}
