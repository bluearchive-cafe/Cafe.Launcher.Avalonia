using System;
using System.Threading;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Services.Diagnostics;

/// <summary>Coordinates first-failure capture, deduplication, logging, and reporter presentation.</summary>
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

    /// <summary>Captures a process-boundary failure and starts the isolated reporter once.</summary>
    public void HandleUnhandledCrash(CrashOrigin origin, Exception exception)
    {
        var (report, isPrimary) = Capture(origin, exception);
        if (isPrimary)
        {
            // An empty path means no snapshot could be written anywhere; the reporter then
            // opens in its "snapshot unavailable" mode instead of leaving no surface at all.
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
            // The build identity is logged with the failure so a log handed over on its own
            // still says which build crashed (session start carries it too, but a log may be
            // trimmed to the failing entry).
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
            // The synchronous snapshot is the authoritative fallback when logging is unavailable.
        }
    }

    private CrashReport CreateTransientReport(CrashOrigin origin, Exception exception)
    {
        var now = DateTimeOffset.Now;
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
