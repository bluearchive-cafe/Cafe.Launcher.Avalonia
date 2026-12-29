using System;
using System.Diagnostics;
using Cafe.Launcher.UI.Services.Diagnostics;

namespace Cafe.Launcher.Services.Diagnostics;

/// <summary>Starts the current executable in its isolated crash-report mode.</summary>
public sealed class CrashReporterLauncher : ICrashReporterLauncher
{
    private readonly Func<string?> processPathProvider;
    private readonly Func<ProcessStartInfo, Process?> processStarter;

    public CrashReporterLauncher()
        : this(() => Environment.ProcessPath, Process.Start)
    {
    }

    internal CrashReporterLauncher(
        Func<string?> processPathProvider,
        Func<ProcessStartInfo, Process?> processStarter)
    {
        this.processPathProvider = processPathProvider ?? throw new ArgumentNullException(nameof(processPathProvider));
        this.processStarter = processStarter ?? throw new ArgumentNullException(nameof(processStarter));
    }

    public bool TryLaunch(string snapshotPath)
    {
        var processPath = processPathProvider();
        if (string.IsNullOrWhiteSpace(processPath))
        {
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = processPath,
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(Program.CrashReportArgument);
            if (!string.IsNullOrWhiteSpace(snapshotPath))
            {
                startInfo.ArgumentList.Add(snapshotPath);
            }

            using var process = processStarter(startInfo);
            return process is not null;
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                           or System.ComponentModel.Win32Exception
                                           or NotSupportedException)
        {
            return false;
        }
    }
}
