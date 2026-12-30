using System;
using System.Text.Json.Serialization;

namespace Cafe.Launcher.Core.Models;

public sealed class GameRuntimeSettings : SettingsModel
{
    [JsonPropertyName("runner")]
    public string Runner { get; set => SetProperty(ref field, value); } = GameRuntimeRunners.Auto;

    [JsonPropertyName("runnerPath")]
    public string? RunnerPath { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("prefixPath")]
    public string? PrefixPath { get; set => SetProperty(ref field, value); }

    [JsonPropertyName("protonPath")]
    public string? ProtonPath { get; set => SetProperty(ref field, value); }

    /// <summary>在 Linux 兼容层启动时启用已安装的 MangoHud Vulkan 性能浮层。</summary>
    [JsonPropertyName("enableMangoHud")]
    public bool EnableMangoHud { get; set => SetProperty(ref field, value); }

    public GameRuntimeSettings DeepClone() => new()
    {
        Runner = Runner,
        RunnerPath = RunnerPath,
        PrefixPath = PrefixPath,
        ProtonPath = ProtonPath,
        EnableMangoHud = EnableMangoHud
    };

    /// <summary>
    /// 参与 <see cref="HasSameSettingsState"/> 比较的属性清单，以「属性名 + 读取器」形式声明。
    /// 显式列举而非运行时反射，以便检索；<c>LauncherSettingsTests</c> 会读取名称并驱动读取器，
    /// 若新增可写属性却遗漏登记，测试会直接失败，避免静默脱离状态一致性判断。
    /// </summary>
    private static readonly (string Name, Func<GameRuntimeSettings, object?> Read)[] ComparedProperties =
    [
        (nameof(Runner), settings => settings.Runner),
        (nameof(RunnerPath), settings => settings.RunnerPath),
        (nameof(PrefixPath), settings => settings.PrefixPath),
        (nameof(ProtonPath), settings => settings.ProtonPath),
        (nameof(EnableMangoHud), settings => settings.EnableMangoHud)
    ];

    /// <summary>
    /// 判断 <paramref name="other"/> 是否与当前实例具有相同的运行时设置状态。
    /// <see cref="LauncherSettings.HasSameSettingsState"/> 会递归调用此方法，而不是直接比较对象：
    /// 本类型未重写值相等性，且 <see cref="DeepClone"/> 始终返回不同引用，直接比较对象总会判定为不同。
    /// </summary>
    public bool HasSameSettingsState(GameRuntimeSettings? other)
    {
        if (other is null)
        {
            return false;
        }

        foreach (var (_, read) in ComparedProperties)
        {
            if (!LauncherSettings.ValuesEqual(read(this), read(other)))
            {
                return false;
            }
        }

        return true;
    }
}
