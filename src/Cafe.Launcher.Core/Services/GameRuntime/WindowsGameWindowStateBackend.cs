using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Windows top-level window lookup and show-state calls for the game process family.</summary>
internal sealed class WindowsGameWindowStateBackend : IGameWindowStateBackend
{
    private const int SwMaximize = 3;
    private const int SwShowMinNoActive = 7;
    private const string UnityWindowClass = "UnityWndClass";

    public nint FindGameWindow(RunningGameQuery query)
    {
        if (!OperatingSystem.IsWindows() || query.KnownExeNames is null || query.KnownExeNames.Count == 0)
        {
            return 0;
        }

        var processIds = FindCandidateProcessIds(query);
        if (processIds.Count == 0)
        {
            return 0;
        }

        // The Unity main window is the only window the OS state should change. The game
        // process also owns small helper windows with generated class names; acting on one
        // of those would look like the configured state did nothing.
        nint bestWindow = 0;
        long bestArea = 0;
        EnumWindows((window, parameter) =>
        {
            if (!IsWindowVisible(window))
            {
                return true;
            }

            if (GetWindowThreadProcessId(window, out var processId) == 0
                || !processIds.Contains((int)processId))
            {
                return true;
            }

            if (!string.Equals(ReadClassName(window), UnityWindowClass, StringComparison.Ordinal)
                || !GetClientRect(window, out var client))
            {
                return true;
            }

            var area = (long)(client.Right - client.Left) * (client.Bottom - client.Top);
            if (area > bestArea)
            {
                bestArea = area;
                bestWindow = window;
            }

            return true;
        }, 0);
        return bestWindow;
    }

    public void Maximize(nint window)
    {
        if (window != 0 && !IsZoomed(window))
        {
            ShowWindow(window, SwMaximize);
        }
    }

    public void Minimize(nint window)
    {
        if (window != 0 && !IsIconic(window))
        {
            ShowWindow(window, SwShowMinNoActive);
        }
    }

    public bool IsMaximized(nint window) => window != 0 && IsZoomed(window);

    public bool IsMinimized(nint window) => window != 0 && IsIconic(window);

    public string DescribeWindow(nint window)
    {
        if (window == 0)
        {
            return "none";
        }

        var className = ReadClassName(window);
        if (className.Length == 0)
        {
            return "unknown";
        }
        var title = ReadWindowTitle(window);

        if (GetWindowThreadProcessId(window, out var processId) == 0)
        {
            return $"class={className} title=\"{title}\"";
        }

        var processName = "";
        try
        {
            using var process = Process.GetProcessById((int)processId);
            processName = process.ProcessName;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // The process exited between enumeration and description; diagnostics only.
        }

        return $"pid={processId} process={processName} class={className} title=\"{title}\"";
    }

    private static string ReadClassName(nint window)
    {
        var buffer = new char[128];
        var length = GetClassName(window, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "";
    }

    private static string ReadWindowTitle(nint window)
    {
        var buffer = new char[256];
        var length = GetWindowText(window, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : "";
    }

    private static HashSet<int> FindCandidateProcessIds(RunningGameQuery query)
    {
        try
        {
            // 复用运行中门禁的同一份家族归属规则（排除僵尸进程与安装目录外的同名进程），
            // 避免把最大化/最小化施加到 Steam 国际服等其他同名游戏窗口上。
            return ProcessService.FindMatchingProcessIds(query);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or System.Security.SecurityException)
        {
            // 整体枚举失败时宁可本次不调整窗口，也不能冒然对未核实的同名进程窗口动手。
            return [];
        }
    }

    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetClassName(nint window, [Out] char[] className, int maxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetWindowText(nint window, [Out] char[] text, int maxCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out Rect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);
}
