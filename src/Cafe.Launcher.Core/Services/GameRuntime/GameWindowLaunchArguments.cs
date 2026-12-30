using System;
using System.Collections.Generic;
using System.Globalization;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 启动器拉起游戏时在内存中附加的 Unity 独立窗口模式参数。
/// 游戏自身的启动配置文件不会被改写（官方兼容哈希覆盖配置参数），
/// 附加参数仅作用于本次启动的进程命令行。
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
    /// 在已配置的启动参数后附加内存中的窗口模式开关。
    /// 全屏模式附加 <c>-screen-fullscreen 1</c> 与 <c>-window-mode borderless</c>，以覆盖游戏自带窗口状态
    /// 并避免独占全屏（可能拦截 Windows 键）；窗口模式附加 <c>-screen-fullscreen 0</c> 与宽高；
    /// 最大化与最小化模式（仅 Windows）附加 <c>-screen-fullscreen 0</c>。
    /// 跟随游戏、未知模式或非 Windows 下的启动后窗口状态模式均原样返回配置参数。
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
            // Unity 文档标注 -window-mode 仅支持 Windows；Windows 游戏构建在 Wine/UMU 下同样生效，
            // 其他平台会直接忽略未知参数。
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
    /// 解析窗口模式尺寸：若选择跟随启动器且已采集到有效客户区尺寸则使用采集值（按范围裁剪），
    /// 否则解析持久化的自定义尺寸（无效值回退并按范围裁剪）。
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

    /// <summary>解析持久化的尺寸文本并裁剪到允许范围；无法解析时回退为默认值。</summary>
    internal static int ParseDimension(string? value, int minimum, int maximum, int fallback)
    {
        if (!int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return fallback;
        }

        return Math.Clamp(parsed, minimum, maximum);
    }

    /// <summary>将持久化的尺寸文本归一化为写回 settings.json 的标准字符串。</summary>
    internal static string NormalizeDimension(string? value, int minimum, int maximum, int fallback) =>
        ParseDimension(value, minimum, maximum, fallback).ToString(CultureInfo.InvariantCulture);
}
