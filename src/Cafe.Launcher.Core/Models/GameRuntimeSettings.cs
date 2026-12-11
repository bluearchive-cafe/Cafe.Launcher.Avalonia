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

    /// <summary>Enables the installed MangoHud Vulkan overlay for Linux compatibility launches.</summary>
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
    /// The properties that participate in <see cref="HasSameSettingsState"/>, as (name, reader)
    /// pairs. Declared here rather than enumerated by reflection so the compared set stays greppable;
    /// LauncherSettingsTests reads the names and drives the readers, so a settable property missing
    /// from this table fails the tests instead of silently dropping out of state identity.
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
    /// Reports whether <paramref name="other"/> holds the same runtime settings state.
    /// <see cref="LauncherSettings.HasSameSettingsState"/> recurses into this instead of comparing
    /// the two objects directly: this type has no value equality and <see cref="DeepClone"/> always
    /// hands out distinct references, so comparing whole objects would always answer "different".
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
