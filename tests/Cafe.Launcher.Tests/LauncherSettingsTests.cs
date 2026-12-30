using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 守卫 Models/LauncherSettings.cs 中约定的两份逐属性清单。复制构造函数：新增设置项
/// 时必须同步加入，否则 <see cref="LauncherSettings.DeepClone"/> 会静默丢弃该字段，
/// 导致设置在规范化、编辑或保存时重置。
/// <c>ComparedProperties</c>：新增设置项时同样必须加入，否则状态同一性比较会忽略该字段，
/// 设置页的保存按钮也将不再跟踪它的变更。
/// </summary>
public sealed class LauncherSettingsTests
{
    [Fact]
    public void DeepClone_CopiesEveryPubliclySettableProperty()
    {
        var source = new LauncherSettings();
        var properties = SettableProperties(typeof(LauncherSettings));

        foreach (var property in properties)
        {
            property.SetValue(source, CreateProbeValue(property.PropertyType, property.Name));
        }

        var clone = source.DeepClone();

        foreach (var property in properties)
        {
            var expected = Describe(property.GetValue(source));
            var actual = Describe(property.GetValue(clone));

            Assert.True(
                expected == actual,
                $"DeepClone did not copy '{property.Name}' (source '{expected}', clone '{actual}'). "
                + "Add it to the LauncherSettings copy constructor.");
        }
    }

    [Fact]
    public void DeepClone_CreatesIndependentInstancesForMutableProperties()
    {
        var source = new LauncherSettings
        {
            ThemeColorPalette = ["#FF2E7DF6"],
            GameRuntime = new GameRuntimeSettings { Runner = "umu" }
        };

        var clone = source.DeepClone();

        Assert.NotSame(source.ThemeColorPalette, clone.ThemeColorPalette);
        Assert.NotSame(source.GameRuntime, clone.GameRuntime);
    }

    /// <summary>
    /// 声明表必须且只能将每个可写属性列出一次。下方的行为守卫同样能捕获遗漏项，但只会报告
    /// "编辑器保持未修改状态"（看起来像编辑器缺陷），而本测试会直接指明需要补充的表项，
    /// 与声明表自身 XML 注释约定的契约一致。此处有意读取私有表：属性名清单本就是为阅读者
    /// 声明的，且不会有其他代码直接消费它。
    /// </summary>
    [Fact]
    public void ComparedProperties_NamesEverySettablePropertyExactlyOnce()
    {
        AssertNamesEverySettableProperty(typeof(LauncherSettings));
        AssertNamesEverySettableProperty(typeof(GameRuntimeSettings));
    }

    private static void AssertNamesEverySettableProperty(Type type)
    {
        var declared = DeclaredComparedPropertyNames(type);

        foreach (var expected in SettableProperties(type).Select(property => property.Name))
        {
            Assert.True(
                declared.Contains(expected),
                $"'{type.Name}.ComparedProperties' is missing '{expected}'. Add it, otherwise state "
                + "identity ignores that field and the settings page's save button stops tracking it.");
        }

        Assert.Equal(declared.Length, declared.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(SettableProperties(type).Length, declared.Length);
    }

    /// <summary>
    /// 读取私有声明表。每条记录都是 <c>(Name, Read)</c> 元组：本守卫检查名称部分，
    /// 下方的行为守卫则验证读取器部分。
    /// </summary>
    private static string[] DeclaredComparedPropertyNames(Type type)
    {
        var field = type.GetField("ComparedProperties", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException(
                $"'{type.Name}' no longer declares ComparedProperties, which is the table this guard reads.");

        var entries = (Array)field.GetValue(null)!;
        return
        [
            .. entries.Cast<ITuple>().Select(entry => entry[0] as string
                ?? throw new InvalidOperationException(
                    $"'{type.Name}.ComparedProperties' entries are no longer (Name, Read) tuples."))
        ];
    }

    /// <summary>
    /// 状态同一性对空引用必须回答"不同"：设置页的脏标记先过这一关，比较才能安全继续。
    /// </summary>
    [Fact]
    public void HasSameSettingsState_AgainstNull_IsNeverTheSame()
    {
        Assert.False(new LauncherSettings().HasSameSettingsState(null));
    }

    /// <summary>
    /// 调色板逐元素比较：长度相同、只在同一位置换了颜色也算不同状态。长度不同的分支由
    /// <see cref="EverySettableProperty_DrivesStateIdentityBothWays"/> 的探针值覆盖，
    /// 这一条补的是取值差异——它决定"提取算法换了配色"能不能让保存按钮亮起来。
    /// </summary>
    [Fact]
    public void HasSameSettingsState_WhenPaletteDiffersAtTheSameIndex_IsNotTheSame()
    {
        var left = new LauncherSettings { ThemeColorPalette = ["#FF112233", "#FF445566"] };
        var right = new LauncherSettings { ThemeColorPalette = ["#FF112233", "#FF778899"] };

        Assert.False(left.HasSameSettingsState(right));
        Assert.False(right.HasSameSettingsState(left));
    }

    /// <summary>
    /// 每个可写属性都必须双向驱动状态同一性：修改它必须使编辑器标记为脏，
    /// 恢复为值相等但独立实例的值后必须清除脏标记。
    /// 修改阶段用于捕获 <c>ComparedProperties</c> 中遗漏的属性；恢复阶段用于捕获按引用比较
    /// 的属性——按引用比较会导致编辑器永久处于脏状态、保存按钮始终启用。
    /// </summary>
    [Fact]
    public void EverySettableProperty_DrivesStateIdentityBothWays()
    {
        // 正向阶段，也是唯一证明状态同一性能够返回"相同"的断言。
        // 必须直接比较两个设置对象：SettingsEditor.IsDirty 初始为 false，ApplySnapshot 则直接赋值清零，
        // 两者都不会触发实际比较——按引用比较的字段会绕过它们，导致保存按钮永久启用。
        Assert.True(
            new LauncherSettings().HasSameSettingsState(new LauncherSettings()),
            "Two default settings do not compare identical: state identity compares a value by reference.");

        foreach (var property in SettableProperties(typeof(LauncherSettings)))
        {
            var editor = new SettingsEditor();
            var original = DetachedCopy(property.GetValue(editor.Current));

            property.SetValue(editor.Current, DifferingProbeValue(property.PropertyType, original, property.Name));
            Assert.True(
                editor.IsDirty,
                $"Changing '{property.Name}' left the editor clean. "
                + "Add it to LauncherSettings.ComparedProperties.");

            property.SetValue(editor.Current, DetachedCopy(original));
            Assert.False(
                editor.IsDirty,
                $"Restoring '{property.Name}' left the editor dirty: it is compared by reference, "
                + "not by value.");
        }

        foreach (var property in SettableProperties(typeof(GameRuntimeSettings)))
        {
            var editor = new SettingsEditor();
            var runtime = editor.Current.GameRuntime;
            var original = property.GetValue(runtime);

            property.SetValue(runtime, DifferingProbeValue(property.PropertyType, original, property.Name));
            Assert.True(
                editor.IsDirty,
                $"Changing 'GameRuntime.{property.Name}' left the editor clean. "
                + "Add it to GameRuntimeSettings.ComparedProperties.");

            property.SetValue(runtime, original);
            Assert.False(
                editor.IsDirty,
                $"Restoring 'GameRuntime.{property.Name}' left the editor dirty.");
        }
    }

    private static PropertyInfo[] SettableProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanWrite && property.GetIndexParameters().Length == 0)
            .ToArray();

    /// <summary>
    /// 通过读取自身成员将设置值渲染为文本。刻意不复用 <see cref="LauncherSettings.ValuesEqual"/>：
    /// 若守卫复用生产比较器，比较器缺陷会被误报为复制缺陷，且比较器一旦变宽松，守卫就会静默失效。
    /// 嵌套的运行时设置会逐个叶属性展开，即使两份声明表都遗漏了某个叶属性，这里也能捕获。
    /// </summary>
    private static string Describe(object? value) => value switch
    {
        null => "<null>",
        string text => text,
        GameRuntimeSettings runtime => string.Join(
            "; ",
            SettableProperties(typeof(GameRuntimeSettings))
                .Select(property => $"{property.Name}={Describe(property.GetValue(runtime))}")),
        IEnumerable items => string.Join(",", items.Cast<object?>().Select(Describe)),
        _ => value.ToString() ?? "<null>"
    };

    private static object? CreateProbeValue(Type type, string propertyName)
    {
        if (type == typeof(string))
        {
            return $"probe-{propertyName}";
        }

        if (type == typeof(bool))
        {
            return true;
        }

        if (type == typeof(int) || type == typeof(int?))
        {
            return 7;
        }

        if (type == typeof(double?))
        {
            return 1.5;
        }

        if (type == typeof(List<string>))
        {
            return new List<string> { $"probe-{propertyName}" };
        }

        if (type == typeof(GameRuntimeSettings))
        {
            var runtime = new GameRuntimeSettings();
            foreach (var property in SettableProperties(typeof(GameRuntimeSettings)))
            {
                property.SetValue(runtime, CreateProbeValue(property.PropertyType, property.Name));
            }

            return runtime;
        }

        throw new InvalidOperationException(
            $"Unhandled property type '{type}' for '{propertyName}': extend this guard.");
    }

    /// <summary>
    /// 返回与 <paramref name="value"/> 值相等、但对可变类型创建独立实例的副本，
    /// 以便状态同一性守卫的恢复阶段验证比较是按值而非按引用进行的。
    /// </summary>
    private static object? DetachedCopy(object? value) => value switch
    {
        GameRuntimeSettings runtime => runtime.DeepClone(),
        List<string> palette => new List<string>(palette),
        _ => value
    };

    /// <summary>
    /// 生成一个状态同一性必须判定为与 <paramref name="current"/> 不同的探针值。
    /// </summary>
    private static object? DifferingProbeValue(Type type, object? current, string propertyName)
    {
        var probe = ProbeValue(type, current, propertyName);

        if (!LauncherSettings.ValuesEqual(current, probe))
        {
            return probe;
        }

        throw new InvalidOperationException(
            $"Probe for '{propertyName}' ({type}) equals its current value: extend this guard.");
    }

    private static object? ProbeValue(Type type, object? current, string propertyName)
    {
        if (type == typeof(bool))
        {
            // 取反而不是复用 CreateProbeValue 固定的 `true`：模型中的布尔设置默认即为 true，
            // 固定探针值不会产生实际变化。
            return current is not true;
        }

        if (type == typeof(int) || type == typeof(int?))
        {
            return current is 7 ? 8 : 7;
        }

        if (type == typeof(double?))
        {
            return current is 1.5 ? 2.5 : 1.5;
        }

        if (type == typeof(List<string>))
        {
            return new List<string> { $"probe-{propertyName}" };
        }

        if (type == typeof(GameRuntimeSettings))
        {
            return new GameRuntimeSettings { Runner = $"probe-{propertyName}" };
        }

        return $"probe-{propertyName}";
    }
}
