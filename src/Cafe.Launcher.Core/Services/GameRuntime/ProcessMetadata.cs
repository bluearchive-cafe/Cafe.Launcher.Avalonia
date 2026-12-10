using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Reads process metadata even when an entry can disappear between enumeration and inspection.</summary>
internal static class ProcessMetadata
{
    /// <summary>Treats a detached process as exited and returns false when the status query is unavailable.</summary>
    internal static bool TryHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Returns the process ID when the snapshot entry still exposes it.</summary>
    internal static int? TryReadId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
