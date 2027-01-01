using System;
using System.Runtime.InteropServices;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class WindowsGameWindowStateBackendTests
{
    [Fact]
    public void ZeroHandleOperations_AreSafeNoOpsAndReturnExpectedDefaults()
    {
        var backend = new WindowsGameWindowStateBackend();

        backend.Minimize(0);

        Assert.False(backend.IsMinimized(0));
        Assert.Equal("none", backend.DescribeWindow(0));
    }

    [Fact]
    public void FindGameWindow_WhenQueryHasNoExeNames_ReturnsZero()
    {
        var backend = new WindowsGameWindowStateBackend();
        var query = new RunningGameQuery([], null);

        Assert.Equal(0, backend.FindGameWindow(query));
    }

    [Fact]
    public void FindGameWindow_WhenNoProcessMatches_ReturnsZero()
    {
        var backend = new WindowsGameWindowStateBackend();
        var query = new RunningGameQuery([$"cafe-no-such-game-{Guid.NewGuid():N}"], null);

        Assert.Equal(0, backend.FindGameWindow(query));
    }

    [Fact]
    public void DescribeWindow_OnWindows_ReturnsUnknownForInvalidHandleAndMetadataForDesktopWindow()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Win32 window handles are Windows-only.");
        var backend = new WindowsGameWindowStateBackend();

        Assert.Equal("unknown", backend.DescribeWindow(new nint(1)));

        var desktop = GetDesktopWindow();
        Assert.NotEqual(0, desktop);
        var description = backend.DescribeWindow(desktop);
        Assert.Contains("class=", description, StringComparison.Ordinal);
        Assert.Contains("title=", description, StringComparison.Ordinal);
    }

    [Fact]
    public void Minimize_WhenFramedWindow_Minimizes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

        var hwnd = CreateWindow(WsOverlappedWindow | WsVisible);
        try
        {
            var backend = new WindowsGameWindowStateBackend();

            backend.Minimize(hwnd);
            Assert.True(backend.IsMinimized(hwnd));
        }
        finally
        {
            DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void DescribeWindow_WithCreatedWindow_ReportsClassAndProcess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

        var hwnd = CreateWindow(WsOverlappedWindow | WsVisible);
        try
        {
            var text = new WindowsGameWindowStateBackend().DescribeWindow(hwnd);

            Assert.Contains("class=", text);
            Assert.Contains("pid=", text);
            Assert.NotEqual("unknown", text);
        }
        finally
        {
            DestroyWindow(hwnd);
        }
    }

    [Fact]
    public void Backend_WithZeroWindow_ReportsNoWindowState()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");

        var backend = new WindowsGameWindowStateBackend();

        Assert.False(backend.IsMinimized(0));
        Assert.Equal("none", backend.DescribeWindow(0));
        backend.Minimize(0);
    }

    private const uint WsOverlappedWindow = 0x00CF0000;
    private const uint WsVisible = 0x10000000;

    private static nint CreateWindow(uint style)
    {
        var hwnd = CreateWindowExW(
            0,
            "STATIC",
            "CafeWindowStateTest",
            style,
            100,
            100,
            400,
            300,
            0,
            0,
            0,
            0);
        Assert.NotEqual(0, hwnd);
        return hwnd;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetDesktopWindow();

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
