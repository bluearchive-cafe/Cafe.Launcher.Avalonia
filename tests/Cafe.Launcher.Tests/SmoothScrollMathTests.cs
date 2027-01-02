using Avalonia;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class SmoothScrollMathTests
{
    [Theory]
    [InlineData(0, -1, true)]
    [InlineData(0, 2, true)]
    [InlineData(1, 0, true)]
    [InlineData(-1, 1, true)]
    [InlineData(0, 0, false)]
    [InlineData(0, -0.25, false)]
    [InlineData(0.15, 0, false)]
    [InlineData(1, -0.5, false)]
    public void IsDiscreteWheelDelta_DistinguishesMouseWheelFromPrecisionTouchpad(
        double dx,
        double dy,
        bool expected)
    {
        var actual = SmoothScrollMath.IsDiscreteWheelDelta(new Vector(dx, dy));

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ComputeTargetOffset_AccumulatesSameDirectionAndPivotsOnReverse()
    {
        var max = new Vector(0, 1000);

        var firstTarget = SmoothScrollMath.ComputeTargetOffset(
            currentOffset: new Vector(0, 0),
            activeTarget: new Vector(0, 0),
            isAnimating: false,
            maxOffset: max,
            wheelDelta: new Vector(0, -1),
            isShiftPressed: false,
            canHorizontallyScroll: false,
            canVerticallyScroll: true);

        Assert.Equal(new Vector(0, SmoothScrollMath.WheelStepDip), firstTarget);

        var accumulatedTarget = SmoothScrollMath.ComputeTargetOffset(
            currentOffset: new Vector(0, 25),
            activeTarget: firstTarget,
            isAnimating: true,
            maxOffset: max,
            wheelDelta: new Vector(0, -1),
            isShiftPressed: false,
            canHorizontallyScroll: false,
            canVerticallyScroll: true);

        Assert.Equal(new Vector(0, SmoothScrollMath.WheelStepDip * 2), accumulatedTarget);

        var reversedTarget = SmoothScrollMath.ComputeTargetOffset(
            currentOffset: new Vector(0, 120),
            activeTarget: accumulatedTarget,
            isAnimating: true,
            maxOffset: max,
            wheelDelta: new Vector(0, 1),
            isShiftPressed: false,
            canHorizontallyScroll: false,
            canVerticallyScroll: true);

        Assert.Equal(new Vector(0, 120 - SmoothScrollMath.WheelStepDip), reversedTarget);
    }

    [Fact]
    public void ComputeTargetOffset_MapsShiftVerticalWheelToHorizontalAxisAndClampsToMax()
    {
        var target = SmoothScrollMath.ComputeTargetOffset(
            currentOffset: new Vector(50, 100),
            activeTarget: new Vector(50, 100),
            isAnimating: false,
            maxOffset: new Vector(120, 500),
            wheelDelta: new Vector(0, -1),
            isShiftPressed: true,
            canHorizontallyScroll: true,
            canVerticallyScroll: true);

        Assert.Equal(new Vector(120, 100), target);
    }

    [Fact]
    public void Step_IsFrameRateIndependentAndSnapsWithinThreshold()
    {
        var start = new Vector(0, 0);
        var target = new Vector(0, 90);

        var (singleStep, singleSettled) = SmoothScrollMath.Step(start, target, deltaSeconds: 0.032);
        var (half1, _) = SmoothScrollMath.Step(start, target, deltaSeconds: 0.016);
        var (half2, _) = SmoothScrollMath.Step(half1, target, deltaSeconds: 0.016);

        Assert.False(singleSettled);
        Assert.InRange(Math.Abs(singleStep.Y - half2.Y), 0, 1e-9);

        var (snapped, settled) = SmoothScrollMath.Step(
            new Vector(0, 89.6),
            target,
            deltaSeconds: 0.016);

        Assert.True(settled);
        Assert.Equal(target, snapped);
    }
}
