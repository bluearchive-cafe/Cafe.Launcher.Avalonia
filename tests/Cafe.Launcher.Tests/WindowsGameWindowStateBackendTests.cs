using System.Runtime.InteropServices;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class WindowsGameWindowStateBackendTests
{
    [Fact]
    public void ZeroHandleOperations_AreSafeNoOpsAndReturnExpectedDefaults()
    {
        var backend = new WindowsGameWindowStateBackend();

        backend.Maximize(0);
        backend.Minimize(0);

        Assert.False(backend.IsMaximized(0));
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

    [DllImport("user32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetDesktopWindow();
}
