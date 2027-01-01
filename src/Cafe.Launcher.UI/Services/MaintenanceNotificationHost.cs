using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.UI.Services;

internal sealed record MaintenanceNotificationPayload(string Title, string Message, string? Icon = null,
    string? CleanupPath = null, string? CleanupKind = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MaintenanceNotificationPayload))]
internal sealed partial class MaintenanceNotificationJsonContext : JsonSerializerContext;

/// <summary>
/// Headless notification entry point used by OS schedulers. The host process invokes it
/// before Avalonia starts; it shows one native notification and exits, so the main launcher
/// window is never created.
/// </summary>
public static class MaintenanceNotificationHost
{
    internal const string CleanupLaunchAgent = "launchagent";

    private const string WindowsScript = """
        Add-Type -AssemblyName System.Windows.Forms
        Add-Type -AssemblyName System.Drawing
        $n = New-Object System.Windows.Forms.NotifyIcon
        $n.Icon = [System.Drawing.SystemIcons]::Information
        try {
          if ($env:CAFE_MAINT_ICON -and (Test-Path -LiteralPath $env:CAFE_MAINT_ICON)) {
            $icon = [System.Drawing.Icon]::ExtractAssociatedIcon($env:CAFE_MAINT_ICON)
            if ($icon) { $n.Icon = $icon }
          }
        } catch { }
        $n.BalloonTipTitle = $env:CAFE_MAINT_TITLE
        $n.BalloonTipText = $env:CAFE_MAINT_MESSAGE
        $n.BalloonTipIcon = [System.Windows.Forms.ToolTipIcon]::Info
        $n.Visible = $true
        $n.ShowBalloonTip(10000)
        Start-Sleep -Seconds 10
        $n.Dispose()
        """;

    /// <summary>Handles <c>--maintenance-notify &lt;payload.json&gt;</c> before normal startup.</summary>
    /// <param name="args">Process arguments.</param>
    /// <returns><see langword="true"/> when the arguments requested notification mode.</returns>
    public static bool TryRun(string[] args)
    {
        if (args.Length == 0 || !string.Equals(args[0], LauncherConstants.MaintenanceNotifyArgument, StringComparison.Ordinal))
            return false;
        Environment.ExitCode = args.Length >= 2 ? Run(args[1]) : 1;
        return true;
    }

    internal static int Run(string payloadPath)
    {
        try
        {
            if (!File.Exists(payloadPath)) return 1;
            var payload = JsonSerializer.Deserialize(File.ReadAllText(payloadPath),
                MaintenanceNotificationJsonContext.Default.MaintenanceNotificationPayload);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Title) || string.IsNullOrWhiteSpace(payload.Message))
                return 1;
            var shown = OperatingSystem.IsWindows() ? ShowWindows(payload)
                : OperatingSystem.IsMacOS() ? ShowMac(payload)
                : OperatingSystem.IsLinux() ? ShowLinux(payload)
                : false;
            Cleanup(payload);
            return shown ? 0 : 1;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Maintenance notification failed: {ex}");
            return 1;
        }
    }

    private static bool ShowWindows(MaintenanceNotificationPayload payload)
    {
        if (WindowsToastNotification.TryShow(payload)) return true;
        var icon = string.IsNullOrWhiteSpace(payload.Icon) ? Environment.ProcessPath : payload.Icon;
        foreach (var executable in new[] { "powershell.exe", "pwsh.exe" })
        {
            var start = CreateStartInfo(executable);
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-WindowStyle");
            start.ArgumentList.Add("Hidden");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add(WindowsScript);
            start.Environment["CAFE_MAINT_TITLE"] = payload.Title;
            start.Environment["CAFE_MAINT_MESSAGE"] = payload.Message;
            start.Environment["CAFE_MAINT_ICON"] = icon ?? "";
            if (TryRunProcess(start, 20000)) return true;
        }
        return false;
    }

    private static bool ShowMac(MaintenanceNotificationPayload payload)
    {
        var start = CreateStartInfo("/usr/bin/osascript");
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add("on run argv");
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add("display notification (item 1 of argv) with title (item 2 of argv)");
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add("end run");
        start.ArgumentList.Add(payload.Message);
        start.ArgumentList.Add(payload.Title);
        return TryRunProcess(start, 15000);
    }

    private static bool ShowLinux(MaintenanceNotificationPayload payload)
    {
        var notify = CreateStartInfo("notify-send");
        notify.ArgumentList.Add("--app-name=Cafe Launcher");
        notify.ArgumentList.Add("--icon=dialog-information");
        notify.ArgumentList.Add(payload.Title);
        notify.ArgumentList.Add(payload.Message);
        if (TryRunProcess(notify, 10000)) return true;

        var zenity = CreateStartInfo("zenity");
        zenity.ArgumentList.Add("--notification");
        zenity.ArgumentList.Add($"--text={payload.Title}{Environment.NewLine}{payload.Message}");
        if (TryRunProcess(zenity, 10000)) return true;

        var kdialog = CreateStartInfo("kdialog");
        kdialog.ArgumentList.Add("--title");
        kdialog.ArgumentList.Add(payload.Title);
        kdialog.ArgumentList.Add("--passivepopup");
        kdialog.ArgumentList.Add(payload.Message);
        kdialog.ArgumentList.Add("10");
        return TryRunProcess(kdialog, 15000);
    }

    private static void Cleanup(MaintenanceNotificationPayload payload)
    {
        if (!OperatingSystem.IsMacOS() || payload.CleanupKind != CleanupLaunchAgent
            || string.IsNullOrWhiteSpace(payload.CleanupPath))
            return;
        try
        {
            if (File.Exists(payload.CleanupPath)) File.Delete(payload.CleanupPath);
            var start = CreateStartInfo("/bin/launchctl");
            start.ArgumentList.Add("unload");
            start.ArgumentList.Add("-w");
            start.ArgumentList.Add(payload.CleanupPath);
            TryRunProcess(start, 10000);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Maintenance notification cleanup failed: {ex}");
        }
    }

    private static ProcessStartInfo CreateStartInfo(string fileName) => new()
    {
        FileName = fileName,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    internal static bool TryRunProcess(ProcessStartInfo start, int timeoutMilliseconds)
    {
        try
        {
            using var process = Process.Start(start);
            if (process is null) return false;
            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
