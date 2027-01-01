using System.Text.Json;
using System.Diagnostics;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Tests;

public sealed class MaintenanceNotificationSchedulerTests
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingRunner : IProcessCommandRunner
    {
        public List<(string FileName, string[] Arguments)> Commands { get; } = [];

        public Task<ProcessCommandResult> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            Commands.Add((startInfo.FileName, [.. startInfo.ArgumentList]));
            return Task.FromResult(new ProcessCommandResult(0, "", ""));
        }
    }

    private static readonly MaintenanceWindow Window = new(
        new DateTimeOffset(2027, 1, 6, 2, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2027, 1, 6, 10, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Windows_SchedulesAndRemovesOneShotTasksWithPayloads()
    {
        using var dir = TestDirectory.Create();
        var runner = new RecordingRunner();
        var scheduler = new MaintenanceNotificationScheduler(dir.DataRoot, new LocalizationService(),
            new Clock(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), runner,
            MaintenanceNotificationPlatform.Windows, @"C:\Cafe\Cafe.Launcher.exe", dir.Sub("home"));

        await scheduler.SyncAsync(Window, true, CancellationToken.None);

        var dayPayload = Path.Combine(dir.Path, "maintenance-notify-1d.json");
        var hourPayload = Path.Combine(dir.Path, "maintenance-notify-1h.json");
        Assert.True(File.Exists(dayPayload));
        Assert.True(File.Exists(hourPayload));
        var day = JsonSerializer.Deserialize(File.ReadAllText(dayPayload),
            MaintenanceNotificationJsonContext.Default.MaintenanceNotificationPayload)!;
        Assert.Contains("01/06 10:00", day.Message, StringComparison.Ordinal);
        Assert.Equal(@"C:\Cafe\Cafe.Launcher.exe", day.Icon);

        var creates = runner.Commands.Where(command => command.Arguments.Contains("/Create")).ToArray();
        Assert.Equal(2, creates.Length);
        Assert.All(creates, command => Assert.Equal("schtasks.exe", command.FileName));
        Assert.All(creates, command => Assert.Contains("/SC", command.Arguments));
        Assert.All(creates, command => Assert.Contains("ONCE", command.Arguments));
        Assert.Contains(creates, command => command.Arguments.Contains("CafeLauncher-Maintenance-1d"));
        Assert.Contains(creates, command => command.Arguments.Contains("CafeLauncher-Maintenance-1h"));
        var trigger = creates.Select(command => command.Arguments[Array.IndexOf(command.Arguments, "/TR") + 1]).ToArray();
        Assert.All(trigger, value => Assert.Contains("--maintenance-notify", value, StringComparison.Ordinal));
        Assert.All(trigger, value => Assert.Contains("maintenance-notify-", value, StringComparison.Ordinal));

        var expectedDay = Window.Start.AddDays(-1).ToLocalTime();
        var expectedHour = Window.Start.AddHours(-1).ToLocalTime();
        Assert.Contains(creates, command => command.Arguments.Contains(expectedDay.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture))
            && command.Arguments.Contains(expectedDay.ToString("HH:mm", CultureInfo.InvariantCulture)));
        Assert.Contains(creates, command => command.Arguments.Contains(expectedHour.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture))
            && command.Arguments.Contains(expectedHour.ToString("HH:mm", CultureInfo.InvariantCulture)));

        await scheduler.SyncAsync(Window, false, CancellationToken.None);

        Assert.False(File.Exists(dayPayload));
        Assert.False(File.Exists(hourPayload));
        var deletes = runner.Commands.Where(command => command.Arguments.Contains("/Delete")).ToArray();
        Assert.Equal(4, deletes.Length);
        Assert.Contains(deletes, command => command.Arguments.Contains("CafeLauncher-Maintenance-1d"));
        Assert.Contains(deletes, command => command.Arguments.Contains("CafeLauncher-Maintenance-1h"));
    }

    [Fact]
    public async Task MacOS_WritesLaunchAgentsAndUnloadsThem()
    {
        using var dir = TestDirectory.Create();
        var runner = new RecordingRunner();
        var scheduler = new MaintenanceNotificationScheduler(dir.DataRoot, new LocalizationService(),
            new Clock(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), runner,
            MaintenanceNotificationPlatform.MacOS, "/Applications/Cafe Launcher.app/Contents/MacOS/Cafe.Launcher",
            dir.Sub("home"), getUid: () => 501);

        await scheduler.SyncAsync(Window, true, CancellationToken.None);

        var dayPlist = Path.Combine(dir.Path, "home", "Library", "LaunchAgents",
            "com.cafe.launcher.maintenance.1d.plist");
        var hourPlist = Path.Combine(dir.Path, "home", "Library", "LaunchAgents",
            "com.cafe.launcher.maintenance.1h.plist");
        Assert.True(File.Exists(dayPlist));
        Assert.True(File.Exists(hourPlist));
        var plist = await File.ReadAllTextAsync(dayPlist);
        Assert.Contains("StartCalendarInterval", plist, StringComparison.Ordinal);
        Assert.Contains("--maintenance-notify", plist, StringComparison.Ordinal);
        Assert.Contains("maintenance-notify-1d.json", plist, StringComparison.Ordinal);
        var payload = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(dir.Path, "maintenance-notify-1d.json")),
            MaintenanceNotificationJsonContext.Default.MaintenanceNotificationPayload)!;
        Assert.Equal(dayPlist, payload.CleanupPath);
        Assert.Equal(MaintenanceNotificationHost.CleanupLaunchAgent, payload.CleanupKind);
        Assert.Contains(runner.Commands, command => command.FileName == "/bin/launchctl"
            && command.Arguments.Contains("bootstrap") && command.Arguments.Contains("gui/501")
            && command.Arguments.Contains(dayPlist));

        await scheduler.SyncAsync(Window, false, CancellationToken.None);

        Assert.False(File.Exists(dayPlist));
        Assert.False(File.Exists(hourPlist));
        Assert.Contains(runner.Commands, command => command.FileName == "/bin/launchctl"
            && command.Arguments.Contains("bootout") && command.Arguments.Contains(dayPlist));
    }

    [Fact]
    public async Task Linux_WritesSystemdUserTimerAndDisablesIt()
    {
        using var dir = TestDirectory.Create();
        var runner = new RecordingRunner();
        var systemd = dir.Sub("systemd");
        var scheduler = new MaintenanceNotificationScheduler(dir.DataRoot, new LocalizationService(),
            new Clock(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), runner,
            MaintenanceNotificationPlatform.Linux, "/opt/cafe/Cafe.Launcher", dir.Sub("home"), systemd);

        await scheduler.SyncAsync(Window, true, CancellationToken.None);

        var service = Path.Combine(systemd, "cafe-launcher-maintenance-1d.service");
        var timer = Path.Combine(systemd, "cafe-launcher-maintenance-1d.timer");
        Assert.True(File.Exists(service));
        Assert.True(File.Exists(timer));
        Assert.Contains("--maintenance-notify", await File.ReadAllTextAsync(service), StringComparison.Ordinal);
        var expectedDate = Window.Start.AddDays(-1).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Contains($"OnCalendar={expectedDate}", await File.ReadAllTextAsync(timer), StringComparison.Ordinal);
        Assert.Contains(runner.Commands, command => command.FileName == "systemctl"
            && command.Arguments.Contains("daemon-reload"));
        Assert.Contains(runner.Commands, command => command.FileName == "systemctl"
            && command.Arguments.Contains("enable") && command.Arguments.Contains("--now")
            && command.Arguments.Contains("cafe-launcher-maintenance-1d.timer"));

        await scheduler.SyncAsync(Window, false, CancellationToken.None);

        Assert.False(File.Exists(service));
        Assert.False(File.Exists(timer));
        Assert.Contains(runner.Commands, command => command.FileName == "systemctl"
            && command.Arguments.Contains("disable") && command.Arguments.Contains("--now")
            && command.Arguments.Contains("cafe-launcher-maintenance-1d.timer"));
    }

    [Fact]
    public async Task Windows_SkipsThresholdsAlreadyInThePast()
    {
        using var dir = TestDirectory.Create();
        var runner = new RecordingRunner();
        var scheduler = new MaintenanceNotificationScheduler(dir.DataRoot, new LocalizationService(),
            new Clock(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)), runner,
            MaintenanceNotificationPlatform.Windows, @"C:\Cafe\Cafe.Launcher.exe", dir.Sub("home"));
        var soon = new MaintenanceWindow(new DateTimeOffset(2027, 1, 1, 6, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 8, 0, 0, TimeSpan.Zero));

        await scheduler.SyncAsync(soon, true, CancellationToken.None);

        Assert.False(File.Exists(Path.Combine(dir.Path, "maintenance-notify-1d.json")));
        Assert.True(File.Exists(Path.Combine(dir.Path, "maintenance-notify-1h.json")));
        Assert.Single(runner.Commands, command => command.Arguments.Contains("/Create"));
    }
}
