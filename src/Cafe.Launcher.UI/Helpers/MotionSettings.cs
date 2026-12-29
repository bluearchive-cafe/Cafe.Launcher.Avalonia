using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>Defines shared durations for launcher motion and overlay transitions (ADR-016 ladder).</summary>
internal static class MotionTokens
{
    /// <summary>Gets the shortest duration used for immediate feedback transitions.</summary>
    public static readonly TimeSpan FasterDuration = TimeSpan.FromMilliseconds(83);

    /// <summary>Gets the duration used for quick control and content transitions.</summary>
    public static readonly TimeSpan FastDuration = TimeSpan.FromMilliseconds(167);

    /// <summary>Gets the default duration used for standard motion such as dialog surfaces.</summary>
    public static readonly TimeSpan NormalDuration = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the cap for larger continuous spatial changes, such as the setup wizard step page transition.</summary>
    public static readonly TimeSpan SpatialDuration = TimeSpan.FromMilliseconds(333);

    /// <summary>Gets the Material 3 short2 duration (100ms) for interactive component state-layer transitions.</summary>
    public static readonly TimeSpan Short2Duration = TimeSpan.FromMilliseconds(100);

    /// <summary>Gets the Material 3 short4 duration (200ms) for standard component state and shape/position transitions.</summary>
    public static readonly TimeSpan Short4Duration = TimeSpan.FromMilliseconds(200);
}

internal static class AnimationTimings
{
    /// <summary>
    /// 退场动画窗口，默认对齐 ADR-016 快速档。可写属性是测试接缝，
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
