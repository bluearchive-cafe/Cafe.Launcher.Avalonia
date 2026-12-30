using System;

namespace Cafe.Launcher.UI.Models;

/// <summary>
/// Toast 提示可选的显示时长档位。调用方只选择档位而不直接指定毫秒数，
/// 具体时长阶梯定义在 <see cref="ToastDurations"/> 中。
/// </summary>
/// <remarks>
/// 命名有意采用档位词汇："Brief" 与 "Extended" 可避免与分析器在枚举成员上禁止的基元类型名冲突，
/// 而中间档不命名为 "Standard"，是因为最常见的默认提示实际上是较短的 Brief 档。
/// </remarks>
public enum ToastDuration
{
    /// <summary>最短档位，作为信息与成功提示的默认时长。</summary>
    Brief,

    /// <summary>中等档位，作为警告提示的默认时长。</summary>
    Medium,

    /// <summary>最长档位，作为错误提示的默认时长。</summary>
    Extended
}

/// <summary>
/// 固定的 Toast 显示时长阶梯及各严重级别对应的默认档位。
/// 这是面向开发者的约定词汇，并非用户可配置项，调用方也不可随意指定任意毫秒数——
/// 所有 Toast 均按 <see cref="ToastDuration"/> 中的档位自动消失。
/// </summary>
internal static class ToastDurations
{
    private static readonly TimeSpan BriefDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan MediumDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan ExtendedDuration = TimeSpan.FromSeconds(8);

    /// <summary>获取 <paramref name="duration"/> 档位对应的屏幕停留时长。</summary>
    public static TimeSpan Resolve(ToastDuration duration) => duration switch
    {
        ToastDuration.Medium => MediumDuration,
        ToastDuration.Extended => ExtendedDuration,
        _ => BriefDuration
    };

    /// <summary>获取调用方未显式指定时，对应严重级别的默认时长档位。</summary>
    public static ToastDuration ForSeverity(ToastSeverity severity) => severity switch
    {
        ToastSeverity.Warning => ToastDuration.Medium,
        ToastSeverity.Error => ToastDuration.Extended,
        _ => ToastDuration.Brief
    };
}
