using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Controls;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.HeadlessTests;

public sealed class SmoothScrollBehaviorHeadlessTests
{
    [AvaloniaFact]
    public void MotionShell_MotionEnabled_InheritsSmoothScrollToDirectAndTemplatedScrollViewers()
    {
        var directScrollViewer = new ScrollViewer
        {
            Height = 200,
            Content = new Border { Height = 1200 }
        };
        var listBox = new ListBox
        {
            Height = 200,
            ItemsSource = Enumerable.Range(1, 50).Select(static i => $"Item {i}").ToArray()
        };
        var shell = new Grid
        {
            Classes = { "motion-shell", "motion-enabled" },
            Children =
            {
                new StackPanel
                {
                    Children = { directScrollViewer, listBox }
                }
            }
        };
        var window = new Window { Width = 600, Height = 500, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var listScrollViewer = listBox.GetVisualDescendants().OfType<ScrollViewer>().First();

        Assert.True(SmoothScrollBehavior.GetIsEnabled(directScrollViewer));
        Assert.True(SmoothScrollBehavior.GetIsEnabled(listScrollViewer));

        shell.Classes.Remove("motion-enabled");
        Dispatcher.UIThread.RunJobs();

        Assert.False(SmoothScrollBehavior.GetIsEnabled(directScrollViewer));
        Assert.False(SmoothScrollBehavior.GetIsEnabled(listScrollViewer));

        window.Close();
    }

    [AvaloniaFact]
    public void DiscreteWheel_WhenEnabled_AnimatesGraduallyToTargetOffset()
    {
        var content = new Border { Height = 1600 };
        var scrollViewer = new ScrollViewer
        {
            Height = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
        var shell = new Grid
        {
            Classes = { "motion-shell", "motion-enabled" },
            Children = { scrollViewer }
        };
        var window = new Window { Width = 400, Height = 300, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var args = CreateWheelArgs(content, new Vector(0, -1));
        content.RaiseEvent(args);

        Assert.True(args.Handled);
        // 平滑滚动不会在滚轮事件当帧立刻跳变到终点。
        Assert.Equal(0d, scrollViewer.Offset.Y);

        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();

        Assert.InRange(scrollViewer.Offset.Y, 1d, SmoothScrollMath.WheelStepDip - 1d);

        PumpAnimationFramesUntilSettled(scrollViewer, SmoothScrollMath.WheelStepDip);

        Assert.Equal(SmoothScrollMath.WheelStepDip, scrollViewer.Offset.Y, precision: 3);

        window.Close();
    }

    [AvaloniaFact]
    public void DiscreteWheel_WhenMotionDisabled_FallsBackToNativeInstantScroll()
    {
        var content = new Border { Height = 1600 };
        var scrollViewer = new ScrollViewer
        {
            Height = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
        var shell = new Grid
        {
            Classes = { "motion-shell" },
            Children = { scrollViewer }
        };
        var window = new Window { Width = 400, Height = 300, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var args = CreateWheelArgs(content, new Vector(0, -1));
        content.RaiseEvent(args);

        Assert.True(args.Handled);
        Assert.True(scrollViewer.Offset.Y > 0d);

        window.Close();
    }

    [AvaloniaFact]
    public void FractionalTouchpadWheel_PassesThroughNativelyAndCancelsActiveAnimation()
    {
        var content = new Border { Height = 1600 };
        var scrollViewer = new ScrollViewer
        {
            Height = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
        var shell = new Grid
        {
            Classes = { "motion-shell", "motion-enabled" },
            Children = { scrollViewer }
        };
        var window = new Window { Width = 400, Height = 300, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        content.RaiseEvent(CreateWheelArgs(content, new Vector(0, -2)));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
        var afterOneFrame = scrollViewer.Offset.Y;
        Assert.True(afterOneFrame > 0d);

        // 触控板小数 Delta 立即原生滚动并打断已有滚轮补间，不再继续向原目标 180 漂移。
        content.RaiseEvent(CreateWheelArgs(content, new Vector(0, -0.25)));
        var afterTouchpad = scrollViewer.Offset.Y;
        Assert.True(afterTouchpad > afterOneFrame);

        AvaloniaHeadlessPlatform.ForceRenderTimerTick(15);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(afterTouchpad, scrollViewer.Offset.Y, precision: 3);

        window.Close();
    }

    [AvaloniaFact]
    public void ExternalOffsetChange_CancelsActiveSmoothScrollAnimation()
    {
        var content = new Border { Height = 1600 };
        var scrollViewer = new ScrollViewer
        {
            Height = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
        var shell = new Grid
        {
            Classes = { "motion-shell", "motion-enabled" },
            Children = { scrollViewer }
        };
        var window = new Window { Width = 400, Height = 300, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        content.RaiseEvent(CreateWheelArgs(content, new Vector(0, -2)));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(scrollViewer.Offset.Y > 0d);

        // 模拟 ScrollToHome 或拖动滑块外部改写 Offset，后续帧不得把位置拉回旧目标。
        scrollViewer.ScrollToHome();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(20);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(0d, scrollViewer.Offset.Y, precision: 3);

        window.Close();
    }

    [AvaloniaFact]
    public void NestedScrollViewer_AtBoundaryWithChainingEnabled_BubblesWheelToOuterScrollViewer()
    {
        var innerContent = new Border { Height = 400 };
        var innerScrollViewer = new ScrollViewer
        {
            Height = 150,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsScrollChainingEnabled = true,
            Content = innerContent
        };
        var outerScrollViewer = new ScrollViewer
        {
            Height = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new StackPanel
            {
                Children =
                {
                    innerScrollViewer,
                    new Border { Height = 1000 }
                }
            }
        };
        var shell = new Grid
        {
            Classes = { "motion-shell", "motion-enabled" },
            Children = { outerScrollViewer }
        };
        var window = new Window { Width = 400, Height = 300, Content = shell };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // 先将内层滚到底部，再继续向下滚轮应冒泡给外层并平滑滚动。
        innerScrollViewer.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        var innerBottom = innerScrollViewer.Offset.Y;
        Assert.True(innerBottom > 0d);

        var args = CreateWheelArgs(innerContent, new Vector(0, -1));
        innerContent.RaiseEvent(args);

        Assert.True(args.Handled);
        PumpAnimationFramesUntilSettled(outerScrollViewer, SmoothScrollMath.WheelStepDip);

        Assert.Equal(innerBottom, innerScrollViewer.Offset.Y, precision: 3);
        Assert.Equal(SmoothScrollMath.WheelStepDip, outerScrollViewer.Offset.Y, precision: 3);

        window.Close();
    }

    private static PointerWheelEventArgs CreateWheelArgs(Control source, Vector delta, KeyModifiers modifiers = KeyModifiers.None)
    {
        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        return new PointerWheelEventArgs(
            source,
            pointer,
            source,
            new Point(10, 10),
            timestamp: 1,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
            modifiers,
            delta)
        {
            RoutedEvent = InputElement.PointerWheelChangedEvent
        };
    }

    private static void PumpAnimationFramesUntilSettled(ScrollViewer scrollViewer, double expectedY)
    {
        for (var i = 0; i < 40; i++)
        {
            Thread.Sleep(16);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
            if (Math.Abs(scrollViewer.Offset.Y - expectedY) <= 1e-3)
            {
                break;
            }
        }
    }
}
