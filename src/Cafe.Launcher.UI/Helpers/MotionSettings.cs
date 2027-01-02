using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>定义启动器统一的 Material 3 动效时长阶梯。</summary>
internal static class MotionTokens
{
    /// <summary>获取 M3 short2 时长（100ms），用于交互组件状态层过渡。</summary>
    public static readonly TimeSpan Short2Duration = TimeSpan.FromMilliseconds(100);

    /// <summary>获取 M3 short3 时长（150ms），用于快速控件、退场与内容切换。</summary>
    public static readonly TimeSpan Short3Duration = TimeSpan.FromMilliseconds(150);

    /// <summary>获取 M3 short4 时长（200ms），用于标准组件状态及形状/位置过渡。</summary>
    public static readonly TimeSpan Short4Duration = TimeSpan.FromMilliseconds(200);

    /// <summary>获取 M3 medium1 时长（250ms），用于对话框表面与壁纸淡出等标准动效。</summary>
    public static readonly TimeSpan Medium1Duration = TimeSpan.FromMilliseconds(250);

    /// <summary>获取 M3 medium3 时长（350ms），用于较大范围连续空间变化（如初始化向导步骤切换）。</summary>
    public static readonly TimeSpan Medium3Duration = TimeSpan.FromMilliseconds(350);
}

internal static class AnimationTimings
{
    /// <summary>
    /// 退场动画窗口，默认对齐 M3 short3 档（<see cref="MotionTokens.Short3Duration"/>）。可写属性是测试接缝，
    /// headless/单元测试以此冻结或拉长退场窗口（见 TestAnimationSetup、MotionVisibilityTests），
    /// 生产代码不得改写。
    /// </summary>
    public static TimeSpan ExitAnimationDuration { get; set; } = MotionTokens.Short3Duration;
}

internal static class MotionSettingsResolver
{
    public static bool ShouldReduceMotion(string mode, bool? systemAnimationsEnabled) => mode switch
    {
        MotionModes.Full => false,
        MotionModes.Reduced => true,
        MotionModes.System => systemAnimationsEnabled != true,
        _ => true
    };
}
