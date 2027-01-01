using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;

namespace Cafe.Launcher.UI.Services;

internal enum MaintenanceNotificationPlatform
{
    Windows,
    MacOS,
    Linux,
}

internal sealed record ProcessCommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;
}

internal interface IProcessCommandRunner
{
    Task<ProcessCommandResult> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken);
}

internal sealed class ProcessCommandRunner : IProcessCommandRunner
{
    public async Task<ProcessCommandResult> RunAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start()) return new(-1, "", "Could not start process.");
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return new(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (Win32Exception ex)
        {
            return new(-1, "", ex.Message);
        }
    }
}

/// <summary>
/// Registers and removes one-shot OS schedules for the 1-day and 1-hour maintenance
/// notifications. The scheduled command runs the launcher in headless notification mode,
/// so no launcher process needs to stay alive.
/// </summary>
internal sealed class MaintenanceNotificationScheduler
{
    private static readonly TimeSpan BeijingOffset = TimeSpan.FromHours(8);
    private static readonly (TimeSpan Threshold, string Suffix, LocalizationKeys MessageKey)[] Thresholds =
    [
        (TimeSpan.FromDays(1), "1d", LocalizationKeys.MaintenanceNotificationDay),
        (TimeSpan.FromHours(1), "1h", LocalizationKeys.MaintenanceNotificationHour),
    ];

    private readonly LauncherDataRoot root;
    private readonly LocalizationService text;
    private readonly TimeProvider clock;
    private readonly IProcessCommandRunner runner;
    private readonly MaintenanceNotificationPlatform platform;
    private readonly string executablePath;
    private readonly string homeDirectory;
    private readonly string systemdUserDirectory;
    private readonly Func<uint> getUid;
    private readonly SemaphoreSlim gate = new(1, 1);

    public MaintenanceNotificationScheduler(LauncherDataRoot root, LocalizationService text, TimeProvider clock,
        IProcessCommandRunner? runner = null, MaintenanceNotificationPlatform? platform = null,
        string? executablePath = null, string? homeDirectory = null, string? systemdUserDirectory = null,
        Func<uint>? getUid = null)
    {
        this.root = root;
        this.text = text;
        this.clock = clock;
        this.runner = runner ?? new ProcessCommandRunner();
        this.platform = platform ?? DetectPlatform();
        this.executablePath = executablePath ?? Environment.ProcessPath ?? "";
        this.homeDirectory = homeDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        this.systemdUserDirectory = systemdUserDirectory ?? ResolveSystemdUserDirectory(this.homeDirectory);
        this.getUid = getUid ?? NativeGetUid;
    }

    internal static MaintenanceNotificationPlatform DetectPlatform() =>
        OperatingSystem.IsWindows() ? MaintenanceNotificationPlatform.Windows
        : OperatingSystem.IsMacOS() ? MaintenanceNotificationPlatform.MacOS
        : MaintenanceNotificationPlatform.Linux;

    internal async Task SyncAsync(MaintenanceWindow? window, bool enabled, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = clock.GetUtcNow();
            await RemoveAllAsync(cancellationToken).ConfigureAwait(false);
            DeletePayloads();
            if (!enabled || window is null || window.Start <= now || string.IsNullOrWhiteSpace(executablePath))
                return;

            foreach (var (threshold, suffix, messageKey) in Thresholds)
            {
                var at = window.Start - threshold;
                if (at <= now) continue;
                var payloadPath = PayloadPath(suffix);
                var payload = new MaintenanceNotificationPayload(
                    text.T(LocalizationKeys.MaintenanceNotificationTitle),
                    text.F(messageKey, window.Start.ToOffset(BeijingOffset).ToString("MM/dd HH:mm", CultureInfo.CurrentCulture)),
                    executablePath,
                    platform == MaintenanceNotificationPlatform.MacOS ? LaunchAgentPath(suffix) : null,
                    platform == MaintenanceNotificationPlatform.MacOS ? MaintenanceNotificationHost.CleanupLaunchAgent : null);
                await File.WriteAllTextAsync(payloadPath,
                    JsonSerializer.Serialize(payload, MaintenanceNotificationJsonContext.Default.MaintenanceNotificationPayload),
                    cancellationToken).ConfigureAwait(false);
                await RegisterAsync(at, payloadPath, suffix, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task RemoveAllAsync(CancellationToken cancellationToken)
    {
        foreach (var (_, suffix, _) in Thresholds)
        {
            switch (platform)
            {
                case MaintenanceNotificationPlatform.Windows:
                    await RemoveWindowsTaskAsync(suffix, cancellationToken).ConfigureAwait(false);
                    break;
                case MaintenanceNotificationPlatform.MacOS:
                    await RemoveMacAgentAsync(suffix, cancellationToken).ConfigureAwait(false);
                    break;
                case MaintenanceNotificationPlatform.Linux:
                    await RemoveLinuxTimerAsync(suffix, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        if (platform == MaintenanceNotificationPlatform.Linux)
            await RunSystemctlAsync(cancellationToken, "daemon-reload").ConfigureAwait(false);
    }

    private async Task RegisterAsync(DateTimeOffset at, string payloadPath, string suffix, CancellationToken cancellationToken)
    {
        switch (platform)
        {
            case MaintenanceNotificationPlatform.Windows:
                await RegisterWindowsTaskAsync(at, payloadPath, suffix, cancellationToken).ConfigureAwait(false);
                break;
            case MaintenanceNotificationPlatform.MacOS:
                await RegisterMacAgentAsync(at, payloadPath, suffix, cancellationToken).ConfigureAwait(false);
                break;
            case MaintenanceNotificationPlatform.Linux:
                await RegisterLinuxTimerAsync(at, payloadPath, suffix, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async Task RegisterWindowsTaskAsync(DateTimeOffset at, string payloadPath, string suffix, CancellationToken cancellationToken)
    {
        var local = at.ToLocalTime();
        var start = NewProcess("schtasks.exe");
        start.ArgumentList.Add("/Create");
        start.ArgumentList.Add("/TN");
        start.ArgumentList.Add(WindowsTaskName(suffix));
        start.ArgumentList.Add("/TR");
        start.ArgumentList.Add($"\"{executablePath}\" {LauncherConstants.MaintenanceNotifyArgument} \"{payloadPath}\"");
        start.ArgumentList.Add("/SC");
        start.ArgumentList.Add("ONCE");
        start.ArgumentList.Add("/SD");
        start.ArgumentList.Add(local.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
        start.ArgumentList.Add("/ST");
        start.ArgumentList.Add(local.ToString("HH:mm", CultureInfo.InvariantCulture));
        start.ArgumentList.Add("/F");
        var result = await runner.RunAsync(start, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            LauncherLog.LogSync("MaintenanceNotify", $"schtasks create failed ({result.ExitCode}).");
    }

    private async Task RemoveWindowsTaskAsync(string suffix, CancellationToken cancellationToken)
    {
        var start = NewProcess("schtasks.exe");
        start.ArgumentList.Add("/Delete");
        start.ArgumentList.Add("/TN");
        start.ArgumentList.Add(WindowsTaskName(suffix));
        start.ArgumentList.Add("/F");
        await runner.RunAsync(start, cancellationToken).ConfigureAwait(false);
    }

    private async Task RegisterMacAgentAsync(DateTimeOffset at, string payloadPath, string suffix, CancellationToken cancellationToken)
    {
        var plistPath = LaunchAgentPath(suffix);
        Directory.CreateDirectory(Path.GetDirectoryName(plistPath)!);
        var label = LaunchAgentLabel(suffix);
        await File.WriteAllTextAsync(plistPath, BuildPlist(at, payloadPath, label), cancellationToken).ConfigureAwait(false);
        var result = await RunLaunchctlAsync(cancellationToken, "bootstrap", $"gui/{getUid()}", plistPath).ConfigureAwait(false);
        if (!result.Succeeded)
            result = await RunLaunchctlAsync(cancellationToken, "load", "-w", plistPath).ConfigureAwait(false);
        if (!result.Succeeded)
            LauncherLog.LogSync("MaintenanceNotify", $"launchctl load failed ({result.ExitCode}).");
    }

    private async Task RemoveMacAgentAsync(string suffix, CancellationToken cancellationToken)
    {
        var plistPath = LaunchAgentPath(suffix);
        await RunLaunchctlAsync(cancellationToken, "bootout", $"gui/{getUid()}", plistPath).ConfigureAwait(false);
        await RunLaunchctlAsync(cancellationToken, "unload", "-w", plistPath).ConfigureAwait(false);
        try
        {
            if (File.Exists(plistPath)) File.Delete(plistPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task RegisterLinuxTimerAsync(DateTimeOffset at, string payloadPath, string suffix, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(systemdUserDirectory);
        var name = SystemdUnitName(suffix);
        var servicePath = Path.Combine(systemdUserDirectory, $"{name}.service");
        var timerPath = Path.Combine(systemdUserDirectory, $"{name}.timer");
        await File.WriteAllTextAsync(servicePath, BuildSystemdService(payloadPath, suffix), cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(timerPath, BuildSystemdTimer(at, suffix), cancellationToken).ConfigureAwait(false);
        await RunSystemctlAsync(cancellationToken, "daemon-reload").ConfigureAwait(false);
        var result = await RunSystemctlAsync(cancellationToken, "enable", "--now", $"{name}.timer").ConfigureAwait(false);
        if (!result.Succeeded)
            LauncherLog.LogSync("MaintenanceNotify", $"systemctl enable failed ({result.ExitCode}).");
    }

    private async Task RemoveLinuxTimerAsync(string suffix, CancellationToken cancellationToken)
    {
        var name = SystemdUnitName(suffix);
        await RunSystemctlAsync(cancellationToken, "disable", "--now", $"{name}.timer").ConfigureAwait(false);
        var servicePath = Path.Combine(systemdUserDirectory, $"{name}.service");
        var timerPath = Path.Combine(systemdUserDirectory, $"{name}.timer");
        try
        {
            if (File.Exists(timerPath)) File.Delete(timerPath);
            if (File.Exists(servicePath)) File.Delete(servicePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task<ProcessCommandResult> RunSystemctlAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var start = NewProcess("systemctl");
        start.ArgumentList.Add("--user");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return await runner.RunAsync(start, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProcessCommandResult> RunLaunchctlAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var start = NewProcess("/bin/launchctl");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return await runner.RunAsync(start, cancellationToken).ConfigureAwait(false);
    }

    private string BuildPlist(DateTimeOffset at, string payloadPath, string label)
    {
        var local = at.ToLocalTime();
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key>
              <string>{EscapeXml(label)}</string>
              <key>ProgramArguments</key>
              <array>
                <string>{EscapeXml(executablePath)}</string>
                <string>{EscapeXml(LauncherConstants.MaintenanceNotifyArgument)}</string>
                <string>{EscapeXml(payloadPath)}</string>
              </array>
              <key>StartCalendarInterval</key>
              <dict>
                <key>Month</key><integer>{local.Month}</integer>
                <key>Day</key><integer>{local.Day}</integer>
                <key>Hour</key><integer>{local.Hour}</integer>
                <key>Minute</key><integer>{local.Minute}</integer>
              </dict>
              <key>RunAtLoad</key><false/>
            </dict>
            </plist>
            """;
    }

    private string BuildSystemdService(string payloadPath, string suffix)
    {
        var name = SystemdUnitName(suffix);
        return $"""
            [Unit]
            Description=Cafe Launcher maintenance notification ({suffix})
            [Service]
            Type=oneshot
            ExecStart={QuoteSystemd(executablePath)} {LauncherConstants.MaintenanceNotifyArgument} {QuoteSystemd(payloadPath)}
            """;
    }

    private string BuildSystemdTimer(DateTimeOffset at, string suffix)
    {
        var local = at.ToLocalTime();
        return $"""
            [Unit]
            Description=Cafe Launcher maintenance notification ({suffix})
            [Timer]
            OnCalendar={local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}
            AccuracySec=1s
            Persistent=false
            [Install]
            WantedBy=timers.target
            """;
    }

    private string WindowsTaskName(string suffix) => $"CafeLauncher-Maintenance-{suffix}";
    private string LaunchAgentLabel(string suffix) => $"com.cafe.launcher.maintenance.{suffix}";
    private string LaunchAgentPath(string suffix) => Path.Combine(homeDirectory, "Library", "LaunchAgents", $"{LaunchAgentLabel(suffix)}.plist");
    private string SystemdUnitName(string suffix) => $"cafe-launcher-maintenance-{suffix}";
    private string PayloadPath(string suffix) => Path.Combine(root.Root, $"maintenance-notify-{suffix}.json");

    private void DeletePayloads()
    {
        foreach (var (_, suffix, _) in Thresholds)
        {
            try
            {
                var path = PayloadPath(suffix);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static ProcessStartInfo NewProcess(string fileName) => new()
    {
        FileName = fileName,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };

    private static string ResolveSystemdUserDirectory(string home)
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        return !string.IsNullOrWhiteSpace(xdg) && Path.IsPathRooted(xdg)
            ? Path.Combine(xdg, "systemd", "user")
            : Path.Combine(home, ".config", "systemd", "user");
    }

    private static string QuoteSystemd(string value)
    {
        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("%", "%%");
        return $"\"{escaped}\"";
    }

    private static string EscapeXml(string value) => SecurityElement.Escape(value) ?? "";

    // Classic DllImport keeps AllowUnsafeBlocks=false; getuid is only called on Unix.
    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint NativeGetUid();
}
