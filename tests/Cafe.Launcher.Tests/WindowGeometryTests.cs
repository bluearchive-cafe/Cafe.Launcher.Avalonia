using Avalonia;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Features.Shell;

namespace Cafe.Launcher.Tests;

public sealed class WindowGeometryTests
{
    [Fact]
    public void Restore_WhenMemoryDisabled_ReturnsNothing()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = false,
            WindowPositionX = 120,
            WindowPositionY = 240,
            WindowWidth = 1200,
            WindowHeight = 700
        };

        var restore = WindowGeometryPolicy.Restore(settings, minWidth: 1024, minHeight: 640);

        Assert.Null(restore.Width);
        Assert.Null(restore.Height);
        Assert.Null(restore.Position);
    }

    [Fact]
    public void Restore_ClampsSavedSizeToMinimumAndKeepsPosition()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = true,
            WindowPositionX = 120,
            WindowPositionY = 240,
            WindowWidth = 800,
            WindowHeight = 500
        };

        var restore = WindowGeometryPolicy.Restore(settings, minWidth: 1024, minHeight: 640);

        Assert.Equal(1024d, restore.Width);
        Assert.Equal(640d, restore.Height);
        Assert.Equal(new PixelPoint(120, 240), restore.Position);
    }

    [Fact]
    public void Restore_DropsNonFiniteAndNonPositiveDimensions()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = true,
            WindowWidth = double.NaN,
            WindowHeight = -1
        };

        var restore = WindowGeometryPolicy.Restore(settings, minWidth: 1024, minHeight: 640);

        Assert.Null(restore.Width);
        Assert.Null(restore.Height);
        Assert.Null(restore.Position);
    }

    [Fact]
    public void TryCapture_OnlyCapturesTheNormalState()
    {
        var position = new PixelPoint(10, 20);

        Assert.Null(WindowGeometry.TryCapture(isNormalState: false, position, 1200, 700));

        var captured = WindowGeometry.TryCapture(isNormalState: true, position, 1200, 700);
        Assert.True(captured.HasValue);
        Assert.Equal(position, captured.Value.Position);
        Assert.Equal(1200d, captured.Value.Width);
        Assert.Equal(700d, captured.Value.Height);
    }

    [Fact]
    public void Restore_WhenPositionOutsideWorkingAreas_DropsPositionButKeepsSize()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = true,
            WindowPositionX = 9000,
            WindowPositionY = 9000,
            WindowWidth = 1200,
            WindowHeight = 700
        };
        var current = new WindowGeometry(new PixelPoint(10, 20), 1300, 754);
        var restore = WindowGeometryPolicy.Restore(settings, 1024, 640);
        Assert.Equal(new WindowGeometry(current.Position, 1200, 700), restore.Resolve(current, savedScreenAvailable: false));
    }

    [Theory]
    [InlineData(1, 1300, 754, 1024, 640)]
    [InlineData(1.25, 1300, 754, 1024, 640)]
    [InlineData(1.5, 1280, 666, 1024, 640)]
    [InlineData(1.75, 1097, 571, 1024, 571)]
    [InlineData(2, 960, 500, 960, 500)]
    public void Fit_ConstrainsDefaultSizeAndMinimumToLogicalWorkArea(
        double scale, double width, double height, double minWidth, double minHeight)
    {
        var area = new WindowWorkArea(new PixelRect(0, 40, 1920, 1000), scale);
        var current = new WindowGeometry(new PixelPoint(0, 0), 1300, 754);
        var fitted = area.Fit(current);
        Assert.Equal(new Size(minWidth, minHeight), area.Constrain(new Size(1024, 640)));
        Assert.Equal(new WindowGeometry(new PixelPoint(0, 40), width, height), fitted);
    }

    [Fact]
    public void Fit_PreservesNegativeCoordinatesAndClampsPartialOverflowInPixels()
    {
        var area = new WindowWorkArea(new PixelRect(-2560, -100, 2560, 1400), 1.5);
        var current = new WindowGeometry(new PixelPoint(-2000, 100), 1200, 700);
        Assert.Equal(current, area.Fit(current));
        var overflow = current with { Position = new PixelPoint(-1500, 500) };
        Assert.Equal(new PixelPoint(-1800, 250), area.Fit(overflow).Position);
    }

    [Fact]
    public void ApplyTo_WhenMemoryDisabled_LeavesSettingsUntouched()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = false,
            WindowPositionX = 1,
            WindowPositionY = 2,
            WindowWidth = 1300,
            WindowHeight = 754
        };

        new WindowGeometry(new PixelPoint(120, 240), 1200, 700).ApplyTo(settings);

        Assert.Equal(1, settings.WindowPositionX);
        Assert.Equal(2, settings.WindowPositionY);
        Assert.Equal(1300d, settings.WindowWidth);
        Assert.Equal(754d, settings.WindowHeight);
    }

    [Fact]
    public void ApplyTo_WhenNormal_WritesEveryValue()
    {
        var settings = new LauncherSettings { RememberWindowPositionAndSize = true };

        new WindowGeometry(new PixelPoint(120, 240), 1200, 700).ApplyTo(settings);

        Assert.Equal(120, settings.WindowPositionX);
        Assert.Equal(240, settings.WindowPositionY);
        Assert.Equal(1200d, settings.WindowWidth);
        Assert.Equal(700d, settings.WindowHeight);
    }

    [Fact]
    public void ApplyTo_KeepsExistingSizeWhenCapturedValueIsInvalid()
    {
        var settings = new LauncherSettings
        {
            RememberWindowPositionAndSize = true,
            WindowWidth = 1300,
            WindowHeight = 754
        };

        new WindowGeometry(new PixelPoint(120, 240), double.NaN, 0).ApplyTo(settings);

        Assert.Equal(120, settings.WindowPositionX);
        Assert.Equal(240, settings.WindowPositionY);
        Assert.Equal(1300d, settings.WindowWidth);
        Assert.Equal(754d, settings.WindowHeight);
    }
}
