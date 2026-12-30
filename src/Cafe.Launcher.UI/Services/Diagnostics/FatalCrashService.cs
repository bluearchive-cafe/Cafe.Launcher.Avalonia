using System;
using System.Threading;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Services.Diagnostics;

/// <summary>协调首次崩溃捕获、重复异常去重、致命日志记录与独立崩溃报告进程拉起。</summary>
public sealed class FatalCrashService
{
    private readonly object gate = new();
    private readonly UnifiedLogger? logger;
    private readonly CrashReportStore reportStore;
    private readonly ICrashReporterLauncher reporterLauncher;
    private readonly LauncherBuildIdentity? buildIdentity;
    private CrashReport? primaryReport;

    public FatalCrashService(
        UnifiedLogger? logger,
        CrashReportStore reportStore,
        ICrashReporterLauncher reporterLauncher,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.logger = logger;
        this.reportStore = reportStore;
        this.reporterLauncher = reporterLauncher;
        this.buildIdentity = buildIdentity;
    }

    /// <summary>捕获进程边界处的未处理崩溃，并仅在首次崩溃时拉起独立崩溃报告进程。</summary>
    public void HandleUnhandledCrash(CrashOrigin origin, Exception exception)
    {
        var (report, isPrimary) = Capture(origin, exception);
        if (isPrimary)
        {
            // 路径为空表示所有目录均未能写入快照；崩溃报告进程将以「快照不可用」模式打开，避免毫无界面反馈。
            _ = reporterLauncher.TryLaunch(report.SnapshotPath);
        }
    }

    private (CrashReport Report, bool IsPrimary) Capture(CrashOrigin origin, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        CrashReport report;
        lock (gate)
        {
            if (primaryReport is not null)
            {
                reportStore.AppendAdditionalFailure(primaryReport, origin, exception);
                LogFatal(origin, exception);
                return (primaryReport, false);
            }

            try
            {
                primaryReport = reportStore.Create(origin, exception);
            }
            catch
            {
                primaryReport = reportStore.TryPersistTransient(CreateTransientReport(origin, exception));
            }

            report = primaryReport;
        }

        LogFatal(origin, exception);
        return (report, true);
    }

    private void LogFatal(CrashOrigin origin, Exception exception)
    {
        try
        {
            // 随致命异常一并记录构建标识，确保即便日志被裁剪到仅剩崩溃条目，仍能定位发生崩溃的具体构建。
            logger?.LogAsync(
                    LogEntrySeverity.Fatal,
                    origin.ToSourceLabel(),
                    message: $"Commit: {buildIdentity?.CommitSha ?? ""}",
                    exception: exception,
                    cancellationToken: CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // 当日志系统不可用时，同步写入的崩溃快照就是权威兜底记录。
        }
    }

    private CrashReport CreateTransientReport(CrashOrigin origin, Exception exception)
    {
        var now = DateTimeOffset.UtcNow;
        return CrashReport.Build(
            $"CR-{now:yyyyMMdd-HHmmss}-LOCAL",
            now,
            origin.ToSourceLabel(),
            Environment.OSVersion.ToString(),
            exception.GetType().FullName ?? exception.GetType().Name,
            CrashReportStore.Sanitize(exception.ToString()),
            buildIdentity);
    }
}
