using System;
using Avalonia;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 平滑滚轮滚动的纯数学与判定逻辑，供 <see cref="Controls.SmoothScrollBehavior"/> 与单元测试共用。
/// </summary>
internal static class SmoothScrollMath
{
    /// <summary>每格离散鼠标滚轮的滚动步长（DIP），对齐桌面浏览器与 WinUI 约 3 行体感。</summary>
    public const double WheelStepDip = 90.0;

    /// <summary>帧率无关指数衰减速率（1/s）；95% 位移约在 150ms 内完成。</summary>
    public const double DecayRatePerSecond = 20.0;

    /// <summary>小于该残差（DIP）时直接对齐目标值并结束帧回调。</summary>
    public const double SnapThresholdDip = 0.5;

    /// <summary>单帧最大时间步长（秒），避免窗口暂停或卡顿后的大跨度跳变。</summary>
    public const double MaxDeltaSeconds = 0.05;

    private const double ZeroEpsilon = 1e-6;
    private const double IntegerTolerance = 1e-3;

    /// <summary>
    /// 判断滚轮增量是否为离散整数格（传统鼠标滚轮）；
    /// 高精度触控板或无级高分辨率滚轮会产生小数增量，返回 <c>false</c> 以直通原生即时跟随。
    /// </summary>
    public static bool IsDiscreteWheelDelta(Vector delta)
    {
        var hasMovement = Math.Abs(delta.X) > ZeroEpsilon || Math.Abs(delta.Y) > ZeroEpsilon;
        if (!hasMovement)
        {
            return false;
        }

        return IsZeroOrInteger(delta.X) && IsZeroOrInteger(delta.Y);
    }

    /// <summary>
    /// 根据滚轮增量、Shift 修饰键和各轴可滚动上限，计算新的平滑目标偏移。
    /// </summary>
    public static Vector ComputeTargetOffset(
        Vector currentOffset,
        Vector activeTarget,
        bool isAnimating,
        Vector maxOffset,
        Vector wheelDelta,
        bool isShiftPressed,
        bool canHorizontallyScroll,
        bool canVerticallyScroll,
        double stepDip = WheelStepDip)
    {
        var effectiveDeltaX = wheelDelta.X;
        var effectiveDeltaY = wheelDelta.Y;

        // Shift + 纵向滚轮映射为横向滚动，与 Avalonia 原生 ScrollContentPresenter 习惯一致。
        if (isShiftPressed && Math.Abs(effectiveDeltaX) <= ZeroEpsilon && Math.Abs(effectiveDeltaY) > ZeroEpsilon)
        {
            effectiveDeltaX = effectiveDeltaY;
            effectiveDeltaY = 0;
        }

        var deltaOffsetX = canHorizontallyScroll && maxOffset.X > ZeroEpsilon
            ? -effectiveDeltaX * stepDip
            : 0;
        var deltaOffsetY = canVerticallyScroll && maxOffset.Y > ZeroEpsilon
            ? -effectiveDeltaY * stepDip
            : 0;

        var nextX = ComputeAxisTarget(currentOffset.X, activeTarget.X, isAnimating, maxOffset.X, deltaOffsetX);
        var nextY = ComputeAxisTarget(currentOffset.Y, activeTarget.Y, isAnimating, maxOffset.Y, deltaOffsetY);

        return new Vector(nextX, nextY);
    }

    /// <summary>
    /// 将任意偏移钳制到当前合法滚动范围 <c>[0, maxOffset]</c>。
    /// </summary>
    public static Vector ClampOffset(Vector offset, Vector maxOffset) =>
        new(
            Math.Clamp(offset.X, 0, Math.Max(0, maxOffset.X)),
            Math.Clamp(offset.Y, 0, Math.Max(0, maxOffset.Y)));

    /// <summary>
    /// 推进一帧帧率无关的指数衰减插值；当两轴残差均小于 <see cref="SnapThresholdDip"/> 时对齐终点并返回 <c>isSettled = true</c>。
    /// </summary>
    public static (Vector NextOffset, bool IsSettled) Step(
        Vector currentOffset,
        Vector targetOffset,
        double deltaSeconds,
        double decayRatePerSecond = DecayRatePerSecond,
        double snapThresholdDip = SnapThresholdDip)
    {
        var remainingX = targetOffset.X - currentOffset.X;
        var remainingY = targetOffset.Y - currentOffset.Y;
        if (Math.Abs(remainingX) <= snapThresholdDip && Math.Abs(remainingY) <= snapThresholdDip)
        {
            return (targetOffset, true);
        }

        var clampedDt = Math.Clamp(deltaSeconds, 0, MaxDeltaSeconds);
        if (clampedDt <= ZeroEpsilon)
        {
            return (currentOffset, false);
        }

        var factor = 1.0 - Math.Exp(-decayRatePerSecond * clampedDt);
        var nextX = currentOffset.X + remainingX * factor;
        var nextY = currentOffset.Y + remainingY * factor;

        if (Math.Abs(targetOffset.X - nextX) <= snapThresholdDip
            && Math.Abs(targetOffset.Y - nextY) <= snapThresholdDip)
        {
            return (targetOffset, true);
        }

        return (new Vector(nextX, nextY), false);
    }

    /// <summary>判断两个偏移在给定阈值下是否发生了有效位移。</summary>
    public static bool HasEffectiveDelta(Vector from, Vector to) =>
        Math.Abs(to.X - from.X) > ZeroEpsilon || Math.Abs(to.Y - from.Y) > ZeroEpsilon;

    private static double ComputeAxisTarget(
        double current,
        double activeTarget,
        bool isAnimating,
        double max,
        double deltaOffset)
    {
        var clampedMax = Math.Max(0, max);
        if (Math.Abs(deltaOffset) <= ZeroEpsilon)
        {
            return isAnimating
                ? Math.Clamp(activeTarget, 0, clampedMax)
                : Math.Clamp(current, 0, clampedMax);
        }

        double origin;
        if (!isAnimating)
        {
            origin = current;
        }
        else
        {
            var remaining = activeTarget - current;
            // 反向滚动时从当前位置立即掉头，不与旧惯性对抗；同向连滚时在原目标上平滑累加。
            origin = (remaining > ZeroEpsilon && deltaOffset < 0)
                || (remaining < -ZeroEpsilon && deltaOffset > 0)
                ? current
                : activeTarget;
        }

        return Math.Clamp(origin + deltaOffset, 0, clampedMax);
    }

    private static bool IsZeroOrInteger(double value) =>
        Math.Abs(value) <= ZeroEpsilon || Math.Abs(value - Math.Round(value)) <= IntegerTolerance;
}
