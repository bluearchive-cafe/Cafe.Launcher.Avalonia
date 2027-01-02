using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Styling;
using Easings = Avalonia.Animation.Easings;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 横幅轮播转场：自动轮播时作为整体交叉淡入淡出，手动切换时让新横幅朝到达方向短距离滑入。
/// </summary>
public sealed class BannerCarouselTransition : IPageTransition
{
    /// <summary>供下一次 <see cref="Start"/> 调用消费的滑动模式。</summary>
    public enum CarouselSlideMode
    {
        Fade,
        Forward,
        Backward
    }

    private const string ManualSlideOffsetKey = "Launcher.Motion.Offset.CarouselManual";
    private const double ManualSlideOffsetFallback = 18;
    private const string EnterEasingKey = "Launcher.Motion.Easing.StandardDecelerate";
    private const string ExitEasingKey = "Launcher.Motion.Easing.StandardAccelerate";

    public BannerCarouselTransition(TimeSpan duration) => Duration = duration;

    /// <summary>获取转场时长；降动效模式下传入 <see cref="TimeSpan.Zero"/>。</summary>
    public TimeSpan Duration { get; }

    /// <summary>获取或设置下一次页面切换的动画方式；手动导航在切换前设置此值。</summary>
    internal CarouselSlideMode PendingSlide { get; set; } = CarouselSlideMode.Fade;

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        var slideMode = PendingSlide;
        PendingSlide = CarouselSlideMode.Fade;

        if ((from is null && to is null)
            || Duration == TimeSpan.Zero
            || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var offsetX = slideMode switch
        {
            CarouselSlideMode.Forward => MotionResourceLookup.GetDouble(
                ManualSlideOffsetKey, ManualSlideOffsetFallback),
            CarouselSlideMode.Backward => -MotionResourceLookup.GetDouble(
                ManualSlideOffsetKey, ManualSlideOffsetFallback),
            _ => 0.0,
        };

        var animations = new List<Task>(2);
        if (from is not null)
        {
            from.ZIndex = 0;
        }

        if (to is not null)
        {
            // 复用的上一页容器在视觉树顺序上可能位于退场容器下方。
            // 始终把新横幅置于顶层，确保向前与向后切换的显现效果一致。
            to.ZIndex = 1;
            to.IsVisible = true;
            animations.Add(CreateEnterAnimation(offsetX).RunAsync(to, cancellationToken));
        }

        if (from is not null)
        {
            animations.Add(CreateExitAnimation().RunAsync(from, cancellationToken));
        }

        try
        {
            await Task.WhenAll(animations);
            if (!cancellationToken.IsCancellationRequested && to is not null && offsetX != 0.0)
            {
                to.RenderTransform = null;
            }
        }
        catch (OperationCanceledException)
        {
            // 新的导航打断了在途转场；宿主会直接显示最新页面。
        }
    }

    private Animation CreateEnterAnimation(double offsetX)
    {
        var animation = new Animation
        {
            Duration = Duration,
            Easing = MotionResourceLookup.GetEasing(EnterEasingKey, () => new Easings.SplineEasing { X1 = 0, Y1 = 0, X2 = 0, Y2 = 1 }),
            FillMode = FillMode.Forward,
        };
        var startFrame = new KeyFrame { Cue = new Cue(0) };
        startFrame.Setters.Add(new Setter { Property = Visual.OpacityProperty, Value = 0d });
        if (offsetX != 0.0)
        {
            startFrame.Setters.Add(new Setter
            {
                Property = TranslateTransform.XProperty,
                Value = offsetX,
            });
        }

        var endFrame = new KeyFrame { Cue = new Cue(1) };
        endFrame.Setters.Add(new Setter { Property = Visual.OpacityProperty, Value = 1d });
        if (offsetX != 0.0)
        {
            endFrame.Setters.Add(new Setter
            {
                Property = TranslateTransform.XProperty,
                Value = 0d,
            });
        }

        animation.Children.Add(startFrame);
        animation.Children.Add(endFrame);
        return animation;
    }

    private Animation CreateExitAnimation()
    {
        return new Animation
        {
            Duration = Duration,
            Easing = MotionResourceLookup.GetEasing(ExitEasingKey, () => new Easings.SplineEasing { X1 = 0.3, Y1 = 0, X2 = 1, Y2 = 1 }),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters = { new Setter { Property = Visual.OpacityProperty, Value = 1d } },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters = { new Setter { Property = Visual.OpacityProperty, Value = 0d } },
                },
            },
        };
    }
}
