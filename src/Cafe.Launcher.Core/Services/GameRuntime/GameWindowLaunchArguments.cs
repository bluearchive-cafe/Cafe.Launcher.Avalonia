using System;
using System.Collections.Generic;
using System.Globalization;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// Unity standalone window-mode arguments appended in memory when the launcher starts the game.
/// The game's own launch configuration is never rewritten: the official compatibility hash covers
/// its configured parameters, so the extra arguments exist only on the spawned process.
/// </summary>
internal static class GameWindowLaunchArguments
{
    internal const int DefaultWidth = 1280;
    internal const int DefaultHeight = 720;
    internal const int MinWidth = 640;
    internal const int MinHeight = 360;
    internal const int MaxWidth = 7680;
    internal const int MaxHeight = 4320;
    internal const string ScreenFullscreenArgument = "-screen-fullscreen";
    internal const string ScreenWidthArgument = "-screen-width";
    internal const string ScreenHeightArgument = "-screen-height";
    internal const string WindowModeArgument = "-window-mode";
    internal const string BorderlessWindowMode = "borderless";

    /// <summary>
    /// Returns the configured launch arguments with an in-memory screen-mode switch appended.
    /// Fullscreen forces <c>-screen-fullscreen 1</c> with <c>-window-mode borderless</c> to override
    /// the game's own window state without exclusive fullscreen (which can capture the Windows key);
    /// windowed appends <c>-screen-fullscreen 0</c> plus dimensions; maximized and minimized (Windows only)
    /// append <c>-screen-fullscreen 0</c>. Follow-game, unknown, or non-Windows post-launch modes
    /// return the configured arguments unchanged.
    /// </summary>
    internal static IReadOnlyList<string> Build(
        IReadOnlyList<string> configuredArguments,
        LauncherSettings settings,
        int? launcherClientWidth = null,
        int? launcherClientHeight = null,
        bool? isWindowsPlatform = null)
    {
        var onWindows = isWindowsPlatform ?? OperatingSystem.IsWindows();
        var mode = settings.GameWindowMode;
        var appendsArguments = mode switch
        {
            GameWindowModes.Fullscreen or GameWindowModes.Windowed => true,
            GameWindowModes.Maximized or GameWindowModes.Minimized => onWindows,
            _ => false
        };
        if (!appendsArguments)
        {
            return configuredArguments;
        }

        var arguments = new List<string>(configuredArguments.Count + 8);
        arguments.AddRange(configuredArguments);
        arguments.Add(ScreenFullscreenArgument);
        arguments.Add(settings.GameWindowMode == GameWindowModes.Fullscreen ? "1" : "0");
        if (settings.GameWindowMode == GameWindowModes.Fullscreen)
        {
            // Unity documents -window-mode as Windows-only; the Windows game build also runs
            // under Wine/UMU, while other platforms simply ignore the unknown switch.
            arguments.Add(WindowModeArgument);
            arguments.Add(BorderlessWindowMode);
        }
        if (settings.GameWindowMode == GameWindowModes.Windowed)
        {
            var (width, height) = ResolveWindowedSize(settings, launcherClientWidth, launcherClientHeight);
            arguments.Add(ScreenWidthArgument);
            arguments.Add(width.ToString(CultureInfo.InvariantCulture));
            arguments.Add(ScreenHeightArgument);
            arguments.Add(height.ToString(CultureInfo.InvariantCulture));
        }

        return arguments;
    }

    /// <summary>
    /// Resolves the windowed dimensions: the launcher client area captured at launch when chosen
    /// and available, otherwise the persisted custom dimensions (invalid values fall back/clamp).
    /// </summary>
    internal static (int Width, int Height) ResolveWindowedSize(
        LauncherSettings settings,
        int? launcherClientWidth,
        int? launcherClientHeight)
    {
        if (settings.GameWindowSizeMode == GameWindowSizeModes.FollowLauncher
            && launcherClientWidth is int capturedWidth && capturedWidth > 0
            && launcherClientHeight is int capturedHeight && capturedHeight > 0)
        {
            return (Math.Clamp(capturedWidth, MinWidth, MaxWidth), Math.Clamp(capturedHeight, MinHeight, MaxHeight));
        }

        return (ParseDimension(settings.GameWindowWidth, MinWidth, MaxWidth, DefaultWidth),
                ParseDimension(settings.GameWindowHeight, MinHeight, MaxHeight, DefaultHeight));
    }

    /// <summary>Parses a persisted dimension and clamps it to the supported range; invalid text falls back.</summary>
    internal static int ParseDimension(string? value, int minimum, int maximum, int fallback)
    {
        if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return fallback;
        }

        return Math.Clamp(parsed, minimum, maximum);
    }

    /// <summary>Normalizes a persisted dimension to the exact string written back to settings.json.</summary>
    internal static string NormalizeDimension(string? value, int minimum, int maximum, int fallback) =>
        ParseDimension(value, minimum, maximum, fallback).ToString(CultureInfo.InvariantCulture);
}
