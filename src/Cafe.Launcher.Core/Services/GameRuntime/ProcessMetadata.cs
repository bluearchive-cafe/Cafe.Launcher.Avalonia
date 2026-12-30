using System;
using System.ComponentModel;
using System.Diagnostics;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>读取进程元数据，容忍进程在枚举与检查之间退出或消失。</summary>
internal static class ProcessMetadata
{
    /// <summary>将已脱离关联的进程视为已退出；状态查询不可用（如权限受限）时返回 false。</summary>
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

    /// <summary>当进程快照条目仍可读取时返回进程 ID，否则返回 null。</summary>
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
