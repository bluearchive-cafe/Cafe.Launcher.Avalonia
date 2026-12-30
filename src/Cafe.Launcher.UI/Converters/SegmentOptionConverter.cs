using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Cafe.Launcher.UI.Converters;

/// <summary>
/// 分段选项与单个选中代码属性之间的双向转换器。
/// Convert 判断当前分段是否为选中代码；ConvertBack 仅在选中时写回该分段对应的常量，
/// 未选中时返回 <see cref="BindingOperations.DoNothing"/>，避免多个 RadioButton 共享同一绑定源时互相覆盖。
/// 用于资源面板 UID 来源选择以及外观页的枚举分段项。
/// </summary>
internal sealed class SegmentOptionConverter : IValueConverter
{
    public static readonly SegmentOptionConverter Instance = new();

    public object? Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.Ordinal);

    public object? ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture) =>
        value is true ? parameter : BindingOperations.DoNothing;
}
