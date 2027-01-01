using System;
using System.Runtime.CompilerServices;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Cafe.Launcher.UI.Views;

internal static class OverlayFocusBehavior
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<OverlayFocusBehaviorOwner, Control, bool>("IsEnabled");

    private static readonly ConditionalWeakTable<Control, FocusState> States = new();

    static OverlayFocusBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>(OnIsEnabledChanged);
    }

    public static bool GetIsEnabled(Control control) =>
        control.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Control control, bool value) =>
        control.SetValue(IsEnabledProperty, value);

    // 切换模态栈顶会先禁用原层，弹层获得可见性时 FocusManager 可能已清空焦点。
    // 由原层记住打开入口，重新可交互后再归还；页面切换及已隐藏的入口不参与恢复。
    internal static void RememberFocusWhenCovered(Control layer)
    {
        Control? lastFocus = null;
        layer.GotFocus += (_, args) => lastFocus = args.Source as Control;
        layer.PropertyChanged += (_, args) =>
        {
            if (args.Property == Visual.IsVisibleProperty && args.NewValue is false)
                lastFocus = null;
            if (args.Property != InputElement.IsEffectivelyEnabledProperty || args.NewValue is not true
                || lastFocus is not { } target) return;

            Dispatcher.UIThread.Post(() =>
            {
                if (target == lastFocus && target.IsEffectivelyEnabled && target.IsEffectivelyVisible
                    && layer.IsVisualAncestorOf(target) && TopLevel.GetTopLevel(layer)?.FocusManager?.GetFocusedElement() is null)
                    target.Focus(NavigationMethod.Unspecified);
            }, DispatcherPriority.Input);
        };
    }

    private static void OnIsEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.GetNewValue<bool>())
        {
            States.GetValue(control, static item => new FocusState(item)).Enable();
        }
        else if (States.TryGetValue(control, out var state))
        {
            state.Disable();
            States.Remove(control);
        }
    }

    private sealed class FocusState
    {
        private readonly Control overlay;
        private IInputElement? previousFocus;
        private bool enabled;

        public FocusState(Control overlay)
        {
            this.overlay = overlay;
        }

        public void Enable()
        {
            if (enabled)
            {
                return;
            }

            enabled = true;
            overlay.AttachedToVisualTree += OnAttachedToVisualTree;
            overlay.DetachedFromVisualTree += OnDetachedFromVisualTree;
            overlay.PropertyChanged += OnOverlayPropertyChanged;
            if (overlay.IsAttachedToVisualTree())
            {
                HandleVisibilityChanged(overlay.IsEffectivelyVisible);
            }
        }

        public void Disable()
        {
            if (!enabled)
            {
                return;
            }

            enabled = false;
            overlay.AttachedToVisualTree -= OnAttachedToVisualTree;
            overlay.DetachedFromVisualTree -= OnDetachedFromVisualTree;
            overlay.PropertyChanged -= OnOverlayPropertyChanged;
            RestorePreviousFocus();
        }

        private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs args)
        {
            HandleVisibilityChanged(overlay.IsEffectivelyVisible);
        }

        private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs args)
        {
            RestorePreviousFocus();
        }

        private void OnOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == Visual.IsVisibleProperty && overlay.IsAttachedToVisualTree())
            {
                if (!args.GetNewValue<bool>())
                {
                    HandleVisibilityChanged(false);
                    return;
                }

                Dispatcher.UIThread.Post(
                    () => HandleVisibilityChanged(overlay.IsEffectivelyVisible),
                    DispatcherPriority.Input);
            }
        }

        private void HandleVisibilityChanged(bool isVisible)
        {
            var topLevel = TopLevel.GetTopLevel(overlay);
            if (topLevel?.FocusManager is not { } focusManager)
            {
                return;
            }

            if (!isVisible)
            {
                RestorePreviousFocus();
                return;
            }

            previousFocus = focusManager.GetFocusedElement();
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (!overlay.IsEffectivelyVisible
                        || TopLevel.GetTopLevel(overlay)?.FocusManager is null)
                    {
                        return;
                    }

                    overlay
                        .GetVisualDescendants()
                        .OfType<Control>()
                        .FirstOrDefault(control =>
                            control.Focusable
                            && control.IsEffectivelyVisible
                            && control.IsEffectivelyEnabled
                            && control.IsTabStop)
                        // 程序式聚焦不算键盘导航，故使用 Unspecified
                        // （Tab 会在鼠标或自动聚焦时绘制焦点环）。
                        ?.Focus(NavigationMethod.Unspecified);
                },
                DispatcherPriority.Input);
        }

        private void RestorePreviousFocus()
        {
            var focus = previousFocus;
            previousFocus = null;
            // 归还焦点同样不是键盘导航：归还时不该突然画出一个焦点环。
            focus?.Focus(NavigationMethod.Unspecified);
        }
    }

    private sealed class OverlayFocusBehaviorOwner;
}
