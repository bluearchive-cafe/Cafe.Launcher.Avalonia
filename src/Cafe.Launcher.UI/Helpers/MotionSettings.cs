using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>定义启动器动效与浮层过渡共用的时长阶梯。</summary>
internal static class MotionTokens
{
    /// <summary>获取用于即时反馈过渡的最短时长。</summary>
    public static readonly TimeSpan FasterDuration = TimeSpan.FromMilliseconds(83);

    /// <summary>获取用于快速控件与内容切换的时长。</summary>
    public static readonly TimeSpan FastDuration = TimeSpan.FromMilliseconds(167);

    /// <summary>获取用于对话框表面等标准动效的默认时长。</summary>
    public static readonly TimeSpan NormalDuration = TimeSpan.FromMilliseconds(250);

    /// <summary>获取较大范围连续空间变化（如初始化向导步骤切换）的时长上限。</summary>
    public static readonly TimeSpan SpatialDuration = TimeSpan.FromMilliseconds(333);

    /// <summary>获取 M3 short2 时长（100ms），用于交互组件状态层过渡。</summary>
    public static readonly TimeSpan Short2Duration = TimeSpan.FromMilliseconds(100);

    /// <summary>获取 M3 short4 时长（200ms），用于标准组件状态及形状/位置过渡。</summary>
    public static readonly TimeSpan Short4Duration = TimeSpan.FromMilliseconds(200);
}

internal static class AnimationTimings
{
    /// <summary>
    /// 退场动画窗口，默认对齐快速档（<see cref="MotionTokens.FastDuration"/>）。可写属性是测试接缝，
    /// headless/单元测试以此冻结或拉长退场窗口（见 TestAnimationSetup、MotionVisibilityTests），
    /// 生产代码不得改写。
    /// </summary>
    public static TimeSpan ExitAnimationDuration { get; set; } = MotionTokens.FastDuration;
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
