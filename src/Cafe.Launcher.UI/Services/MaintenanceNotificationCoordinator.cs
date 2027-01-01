using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// Owns the background synchronization of maintenance notification schedules. The
/// launcher calls it after settings load/save and after the calendar refreshes the
/// official maintenance announcement; it never blocks the UI thread.
/// </summary>
internal interface IMaintenanceNotificationCoordinator
{
    void RequestSync(LauncherSettings settings);
    void RequestSync(MaintenanceWindow? window, bool enabled);
}

internal sealed class MaintenanceNotificationCoordinator : IMaintenanceNotificationCoordinator
{
    private readonly EventCalendarService calendar;
    private readonly MaintenanceNotificationScheduler scheduler;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim gate = new(1, 1);

    public MaintenanceNotificationCoordinator(EventCalendarService calendar,
        MaintenanceNotificationScheduler scheduler, TimeProvider clock)
    {
        this.calendar = calendar;
        this.scheduler = scheduler;
        this.clock = clock;
    }

    public void RequestSync(LauncherSettings settings)
    {
        if (!IsSupported()) return;
        _ = SyncFromSettingsAsync(settings.MaintenanceNotifications);
    }

    public void RequestSync(MaintenanceWindow? window, bool enabled)
    {
        if (!IsSupported()) return;
        _ = SyncWindowAsync(window, enabled);
    }

    private async Task SyncFromSettingsAsync(bool enabled)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            MaintenanceWindow? window = null;
            if (enabled)
            {
                var now = clock.GetUtcNow();
                var cached = await calendar.ReadMaintenanceCacheAsync(CancellationToken.None).ConfigureAwait(false);
                if (cached is not null && cached.Updated <= now
                    && now - cached.Updated < EventCalendarService.Lifetime)
                {
                    window = cached.Window;
                }
                else
                {
                    try
                    {
                        window = (await calendar.FetchMaintenanceAsync(now, CancellationToken.None).ConfigureAwait(false)).Window;
                    }
                    catch (Exception)
                    {
                        window = cached?.Window;
                    }
                }
            }
            await scheduler.SyncAsync(window, enabled, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LauncherLog.LogSync("MaintenanceNotify", $"Failed to synchronize notifications: {ex.GetType().Name}");
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task SyncWindowAsync(MaintenanceWindow? window, bool enabled)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await scheduler.SyncAsync(window, enabled, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LauncherLog.LogSync("MaintenanceNotify", $"Failed to synchronize notifications: {ex.GetType().Name}");
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool IsSupported() =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();
}
