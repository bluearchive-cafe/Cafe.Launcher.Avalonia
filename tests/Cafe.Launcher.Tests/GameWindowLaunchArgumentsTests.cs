using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameWindowLaunchArgumentsTests
{
    [Fact]
    public void Build_WhenFullscreen_AppendsBorderlessFullscreenSwitchToOverrideConfiguredWindowArguments()
    {
        var configured = new[] { "BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0" };

        var arguments = GameWindowLaunchArguments.Build(
            configured,
            new LauncherSettings { GameWindowMode = GameWindowModes.Fullscreen });

        Assert.Equal(
            ["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0", "-screen-fullscreen", "1", "-window-mode", "borderless"],
            arguments);
        Assert.Equal(["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0"], configured);
    }

    [Fact]
    public void Build_WhenModeUnknown_ReturnsConfiguredArgumentsUnchanged()
    {
        var configured = new[] { "BlueArchive.exe", "-op", "full" };

        var arguments = GameWindowLaunchArguments.Build(configured, new LauncherSettings { GameWindowMode = "unknown" });

        Assert.Same(configured, arguments);
    }

    [Theory]
    [InlineData(GameWindowModes.Default, true)]
    [InlineData(GameWindowModes.Default, false)]
    [InlineData(GameWindowModes.Maximized, false)]
    [InlineData(GameWindowModes.Minimized, false)]
    public void Build_ForDefaultOrNonWindowsPostLaunchMode_ReturnsConfiguredArgumentsUnchanged(string mode, bool isWindows)
    {
        var configured = new[] { "BlueArchive.exe", "-op", "full" };

        Assert.Same(configured, GameWindowLaunchArguments.Build(configured, new LauncherSettings { GameWindowMode = mode }, isWindowsPlatform: isWindows));
    }

    [Theory]
    [InlineData(GameWindowModes.Maximized)]
    [InlineData(GameWindowModes.Minimized)]
    public void Build_ForWindowsPostLaunchMode_AppendsWindowedSwitchOnly(string mode)
    {
        var arguments = GameWindowLaunchArguments.Build(
            ["BlueArchive.exe"],
            new LauncherSettings { GameWindowMode = mode },
            isWindowsPlatform: true);

        Assert.Equal(["BlueArchive.exe", "-screen-fullscreen", "0"], arguments);
    }

    [Fact]
    public void Build_WhenWindowedWithCustomSize_AppendsSwitchAndConfiguredDimensions()
    {
        var configured = new[] { "BlueArchive.exe", "-op", "full" };
        var settings = new LauncherSettings
        {
            GameWindowMode = GameWindowModes.Windowed,
            GameWindowSizeMode = GameWindowSizeModes.Custom,
            GameWindowWidth = "1600",
            GameWindowHeight = "900"
        };

        var arguments = GameWindowLaunchArguments.Build(configured, settings, 1920, 1080);

        Assert.Equal(
            ["BlueArchive.exe", "-op", "full", "-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900"],
            arguments);
        Assert.Equal(["BlueArchive.exe", "-op", "full"], configured);
    }

    [Fact]
    public void Build_WhenWindowedFollowsLauncher_UsesCapturedLauncherClientSize()
    {
        var settings = new LauncherSettings
        {
            GameWindowMode = GameWindowModes.Windowed,
            GameWindowSizeMode = GameWindowSizeModes.FollowLauncher,
            GameWindowWidth = "1600",
            GameWindowHeight = "900"
        };

        var arguments = GameWindowLaunchArguments.Build(["BlueArchive.exe"], settings, 1366, 768);

        Assert.Equal(
            ["BlueArchive.exe", "-screen-fullscreen", "0", "-screen-width", "1366", "-screen-height", "768"],
            arguments);
    }

    [Theory]
    [InlineData(null, null, "1600", "900")]
    [InlineData(0, 0, "1600", "900")]
    [InlineData(1366, 768, "1366", "768")]
    [InlineData(100, 100, "640", "360")]
    [InlineData(99999, 99999, "7680", "4320")]
    public void Build_WhenWindowedFollowsLauncher_ClampsOrFallsBackToConfiguredDimensions(
        int? launcherWidth, int? launcherHeight, string expectedWidth, string expectedHeight)
    {
        var settings = new LauncherSettings
        {
            GameWindowMode = GameWindowModes.Windowed,
            GameWindowSizeMode = GameWindowSizeModes.FollowLauncher,
            GameWindowWidth = "1600",
            GameWindowHeight = "900"
        };

        var arguments = GameWindowLaunchArguments.Build(["BlueArchive.exe"], settings, launcherWidth, launcherHeight);

        Assert.Equal(
            ["BlueArchive.exe", "-screen-fullscreen", "0", "-screen-width", expectedWidth, "-screen-height", expectedHeight],
            arguments);
    }

    [Theory]
    [InlineData(GameWindowModes.Maximized)]
    [InlineData(GameWindowModes.Minimized)]
    public void Build_WhenMaximizedOrMinimized_AppendsWindowedSwitchForPostLaunchWindowAction(string mode)
    {
        var settings = new LauncherSettings
        {
            GameWindowMode = mode,
            GameWindowWidth = "1600",
            GameWindowHeight = "900"
        };

        var windowsArguments = GameWindowLaunchArguments.Build(
            ["BlueArchive.exe"], settings, 1920, 1080, isWindowsPlatform: true);
        var nonWindowsArguments = GameWindowLaunchArguments.Build(
            ["BlueArchive.exe"], settings, 1920, 1080, isWindowsPlatform: false);

        Assert.Equal(["BlueArchive.exe", "-screen-fullscreen", "0"], windowsArguments);
        Assert.Equal(["BlueArchive.exe"], nonWindowsArguments);
    }

    [Theory]
    [InlineData(null, 1280)]
    [InlineData("", 1280)]
    [InlineData("abc", 1280)]
    [InlineData("-5", 640)]
    [InlineData("100", 640)]
    [InlineData("640", 640)]
    [InlineData("1280", 1280)]
    [InlineData("7680", 7680)]
    [InlineData("99999", 7680)]
    public void ParseDimension_Width_UsesFallbackAndClampsToSupportedRange(string? raw, int expected) =>
        Assert.Equal(expected, GameWindowLaunchArguments.ParseDimension(
            raw, GameWindowLaunchArguments.MinWidth, GameWindowLaunchArguments.MaxWidth, GameWindowLaunchArguments.DefaultWidth));

    [Theory]
    [InlineData(null, 720)]
    [InlineData("abc", 720)]
    [InlineData("100", 360)]
    [InlineData("720", 720)]
    [InlineData("99999", 4320)]
    public void ParseDimension_Height_UsesFallbackAndClampsToSupportedRange(string? raw, int expected) =>
        Assert.Equal(expected, GameWindowLaunchArguments.ParseDimension(
            raw, GameWindowLaunchArguments.MinHeight, GameWindowLaunchArguments.MaxHeight, GameWindowLaunchArguments.DefaultHeight));

    [Fact]
    public void NormalizeDimension_TrimsParsesInvariantlyAndWritesCanonicalText()
    {
        Assert.Equal("1920", GameWindowLaunchArguments.NormalizeDimension(
            " 1920 ", GameWindowLaunchArguments.MinWidth, GameWindowLaunchArguments.MaxWidth, GameWindowLaunchArguments.DefaultWidth));
        Assert.Equal("640", GameWindowLaunchArguments.NormalizeDimension(
            "10", GameWindowLaunchArguments.MinWidth, GameWindowLaunchArguments.MaxWidth, GameWindowLaunchArguments.DefaultWidth));
        Assert.Equal("1280", GameWindowLaunchArguments.NormalizeDimension(
            "bad", GameWindowLaunchArguments.MinWidth, GameWindowLaunchArguments.MaxWidth, GameWindowLaunchArguments.DefaultWidth));
    }
}
