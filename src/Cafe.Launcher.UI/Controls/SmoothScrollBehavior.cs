using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 为主应用内所有 <see cref="ScrollViewer"/>（含 <see cref="ListBox"/>、<see cref="DialogSurface"/> 等模板内滚动区）
/// 提供帧率无关的指数衰减平滑滚轮滚动。
/// 通过可继承附加属性挂接在 <c>Grid.motion-shell.motion-enabled</c> 上，复用现有动效偏好；
/// 降动效、触控板小数增量、拖拽滑块、键盘导航与代码复位均自动回退或立即打断补间。
/// </summary>
internal static class SmoothScrollBehavior
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<SmoothScrollBehaviorOwner, AvaloniaObject, bool>(
            "IsEnabled",
            defaultValue: false,
            inherits: true);

    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> States = new();

    static SmoothScrollBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);
        // 在 Tunnel 阶段拦截，确保早于 ScrollContentPresenter.OnPointerWheelChanged 的瞬时跳变，
        // 同时通过 FindTargetScrollViewer 保留嵌套 ScrollViewer 的由内向外优先级与滚动链语义。
        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollViewer>(
            OnScrollViewerPointerWheelTunnel,
            RoutingStrategies.Tunnel);
    }

    public static bool GetIsEnabled(AvaloniaObject target) =>
        target.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(AvaloniaObject target, bool value) =>
        target.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(ScrollViewer scrollViewer, AvaloniaPropertyChangedEventArgs args)
    {
        if (!args.GetNewValue<bool>() && States.TryGetValue(scrollViewer, out var state))
        {
            state.Cancel();
        }
    }

    private static void OnScrollViewerPointerWheelTunnel(
        ScrollViewer scrollViewer,
        PointerWheelEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        // 只让当前滚轮真正命中的最内层目标 ScrollViewer 处理，避免外层在 Tunnel 阶段抢占内层滚轮。
        if (FindTargetScrollViewer(e.Source as Visual, e.Delta, e.KeyModifiers) != scrollViewer)
        {
            return;
        }

        if (!GetIsEnabled(scrollViewer))
        {
            if (States.TryGetValue(scrollViewer, out var inactiveState))
            {
                inactiveState.Cancel();
            }

            return;
        }

        // 高精度触控板 / 无级高分辨率滚轮发送小数 Delta：立即打断已有滚轮补间并直通原生 1:1 跟随。
        if (!SmoothScrollMath.IsDiscreteWheelDelta(e.Delta))
        {
            if (States.TryGetValue(scrollViewer, out var activeState))
            {
                activeState.Cancel();
            }

            return;
        }

        var state = States.GetValue(scrollViewer, static sv => new SmoothScrollState(sv));
        if (state.TryHandleWheel(e.Delta, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }

        // 到达边界且禁用滚动链时消费事件，阻止继续向上冒泡。
        if (!scrollViewer.IsScrollChainingEnabled)
        {
            e.Handled = true;
        }
    }

    private static ScrollViewer? FindTargetScrollViewer(Visual? source, Vector delta, KeyModifiers modifiers)
    {
        for (var current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is not ScrollViewer candidate)
            {
                continue;
            }

            if (CanConsumeWheel(candidate, delta, modifiers) || !candidate.IsScrollChainingEnabled)
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool CanConsumeWheel(ScrollViewer scrollViewer, Vector delta, KeyModifiers modifiers)
    {
        var currentOffset = scrollViewer.Offset;
        var maxOffset = scrollViewer.ScrollBarMaximum;
        var canHorizontallyScroll = scrollViewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled;
        var canVerticallyScroll = scrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;
        var (activeTarget, isAnimating) = States.TryGetValue(scrollViewer, out var state)
            ? state.GetMotionSnapshot()
            : (currentOffset, false);

        var nextTarget = SmoothScrollMath.ComputeTargetOffset(
            currentOffset,
            activeTarget,
            isAnimating,
            maxOffset,
            delta,
            isShiftPressed: modifiers.HasFlag(KeyModifiers.Shift),
            canHorizontallyScroll: canHorizontallyScroll,
            canVerticallyScroll: canVerticallyScroll);

        return SmoothScrollMath.HasEffectiveDelta(currentOffset, nextTarget);
    }

    private sealed class SmoothScrollState
    {
        private readonly ScrollViewer scrollViewer;
        private Vector targetOffset;
        private bool isAnimating;
        private bool isApplyingOffset;
        private bool isSubscribed;
        private bool frameRequested;
        private TimeSpan? lastFrameTime;

        public SmoothScrollState(ScrollViewer scrollViewer)
        {
            this.scrollViewer = scrollViewer;
        }

        public (Vector TargetOffset, bool IsAnimating) GetMotionSnapshot() =>
            (targetOffset, isAnimating);

        public bool TryHandleWheel(Vector delta, KeyModifiers modifiers)
        {
            var currentOffset = scrollViewer.Offset;
            var maxOffset = scrollViewer.ScrollBarMaximum;
            var canHorizontallyScroll = scrollViewer.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled;
            var canVerticallyScroll = scrollViewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;

            var nextTarget = SmoothScrollMath.ComputeTargetOffset(
                currentOffset,
                targetOffset,
                isAnimating,
                maxOffset,
                delta,
                isShiftPressed: modifiers.HasFlag(KeyModifiers.Shift),
                canHorizontallyScroll: canHorizontallyScroll,
                canVerticallyScroll: canVerticallyScroll);

            if (!SmoothScrollMath.HasEffectiveDelta(currentOffset, nextTarget))
            {
                if (isAnimating && !SmoothScrollMath.HasEffectiveDelta(currentOffset, targetOffset))
                {
                    Cancel();
                }

                return false;
            }

            targetOffset = nextTarget;
            if (!isAnimating)
            {
                isAnimating = true;
                lastFrameTime = null;
                EnsureSubscribed();
            }

            RequestNextFrame();
            return true;
        }

        public void Cancel()
        {
            isAnimating = false;
            lastFrameTime = null;
            Unsubscribe();
        }

        private void EnsureSubscribed()
        {
            if (isSubscribed)
            {
                return;
            }

            scrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
            scrollViewer.DetachedFromVisualTree += OnDetachedFromVisualTree;
            isSubscribed = true;
        }

        private void Unsubscribe()
        {
            if (!isSubscribed)
            {
                return;
            }

            scrollViewer.PropertyChanged -= OnScrollViewerPropertyChanged;
            scrollViewer.DetachedFromVisualTree -= OnDetachedFromVisualTree;
            isSubscribed = false;
        }

        private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ScrollViewer.OffsetProperty && !isApplyingOffset && isAnimating)
            {
                // 滑块拖拽、键盘导航或代码复位（如 ScrollToHome）改写了 Offset，立即打断补间。
                Cancel();
            }
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) =>
            Cancel();

        private void RequestNextFrame()
        {
            if (frameRequested || !isAnimating)
            {
                return;
            }

            var topLevel = TopLevel.GetTopLevel(scrollViewer);
            if (topLevel is null)
            {
                ApplyOffset(targetOffset);
                Cancel();
                return;
            }

            frameRequested = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan frameTime)
        {
            frameRequested = false;

            if (!isAnimating || !GetIsEnabled(scrollViewer))
            {
                Cancel();
                return;
            }

            var clampedTarget = SmoothScrollMath.ClampOffset(targetOffset, scrollViewer.ScrollBarMaximum);
            targetOffset = clampedTarget;

            var deltaSeconds = lastFrameTime is { } previous
                ? Math.Max(0, (frameTime - previous).TotalSeconds)
                : 1.0 / 60.0;
            lastFrameTime = frameTime;

            var (nextOffset, isSettled) = SmoothScrollMath.Step(
                scrollViewer.Offset,
                clampedTarget,
                deltaSeconds);

            ApplyOffset(nextOffset);

            if (isSettled)
            {
                Cancel();
                return;
            }

            RequestNextFrame();
        }

        private void ApplyOffset(Vector offset)
        {
            isApplyingOffset = true;
            try
            {
                scrollViewer.Offset = offset;
            }
            finally
            {
                isApplyingOffset = false;
            }
        }
    }
}

internal sealed class SmoothScrollBehaviorOwner : AvaloniaObject
{
}
