using System;
using global::Avalonia.Animation.Easings;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 从应用资源中读取共享动效 token 值，使 C# 辅助代码与 XAML 设计 token 保持单一来源；
/// 在无头或测试场景中回退到调用方提供的默认值。
/// </summary>
internal static class MotionResourceLookup
{
    public static double GetDouble(string key, double fallback)
    {
        return application is null
            ? fallback
            : application.TryGetResource(key, application.ActualThemeVariant, out var doubleValue)
                && doubleValue is double typed
            ? typed
            : fallback;
    }

    public static Easing GetEasing(string key, Func<Easing> fallback)
    {
        return application is null
            ? fallback()
            : application.TryGetResource(key, application.ActualThemeVariant, out var easingValue)
                && easingValue is Easing typed
            ? typed
            : fallback();
    }

    private static global::Avalonia.Application? application => global::Avalonia.Application.Current;
}
