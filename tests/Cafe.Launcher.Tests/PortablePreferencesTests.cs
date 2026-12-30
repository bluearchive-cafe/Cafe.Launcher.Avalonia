using System.Text.Json;
using System.Text.Json.Nodes;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public sealed class PortablePreferencesTests
{
    [Fact]
    public void TryApply_WithInvalidFields_RejectsWithoutMutatingTarget()
    {
        var valid = PortablePreferences.From(new LauncherSettings { ThemeMode = ThemeModes.Dark, BackgroundVideoVolume = 80 });
        PortablePreferences[] invalid =
        [
            valid with { SchemaVersion = 2 },
            valid with { Background = valid.Background with { VideoVolume = -1 } },
            valid with { Background = valid.Background with { VideoVolume = 101 } },
            valid with { General = valid.General with { Language = "?" } },
            valid with { Appearance = valid.Appearance with { ThemeMode = "?" } },
            valid with { Appearance = valid.Appearance with { MotionMode = "?" } },
            valid with { Network = valid.Network with { ProxyMode = "?" } },
            valid with { Network = valid.Network with { DownloadSpeedLimit = "?" } },
            valid with { General = valid.General with { AfterLaunchBehavior = "?" } },
            valid with { General = valid.General with { CloseBehavior = "?" } },
            valid with { Background = valid.Background with { Fit = "?" } }
        ];
        var original = new LauncherSettings();
        foreach (var item in invalid)
        {
            Assert.False(item.TryApply(original));
            Assert.Equal(PortablePreferences.From(new LauncherSettings()), PortablePreferences.From(original));
        }
    }

    [Fact]
    public void TryApply_WithEverySupportedOption_AppliesLosslessly()
    {
        var defaults = PortablePreferences.From(new LauncherSettings());
        PortablePreferences[] examples =
        [
            defaults,
            defaults with
            {
                General = defaults.General with
                {
                    Language = LauncherLanguages.English,
                    CloseBehavior = CloseBehaviors.Exit,
                    AfterLaunchBehavior = AfterLaunchBehaviors.KeepOpen
                },
                Appearance = defaults.Appearance with
                {
                    ThemeMode = ThemeModes.Light,
                    MotionMode = MotionModes.Full
                },
                Background = defaults.Background with
                {
                    Fit = BackgroundFits.Fill,
                    VideoVolume = 100
                },
                Network = defaults.Network with
                {
                    ProxyMode = ProxyModes.Direct,
                    DownloadSpeedLimit = DownloadSpeedLimits.Speed1MBs
                }
            },
            defaults with
            {
                General = defaults.General with
                {
                    Language = LauncherLanguages.SimplifiedChinese,
                    AfterLaunchBehavior = AfterLaunchBehaviors.Exit
                },
                Appearance = defaults.Appearance with
                {
                    ThemeMode = ThemeModes.Dark,
                    MotionMode = MotionModes.Reduced
                },
                Background = defaults.Background with
                {
                    Fit = BackgroundFits.Uniform,
                    VideoMuted = true
                },
                Network = defaults.Network with
                {
                    ProxyMode = ProxyModes.System,
                    DownloadSpeedLimit = DownloadSpeedLimits.Speed5MBs,
                    EnableHttp2 = false
                }
            },
            defaults with
            {
                General = defaults.General with { Language = LauncherLanguages.TraditionalChinese },
                Network = defaults.Network with { DownloadSpeedLimit = DownloadSpeedLimits.Speed10MBs }
            },
            defaults with
            {
                General = defaults.General with { Language = LauncherLanguages.Japanese },
                Network = defaults.Network with { DownloadSpeedLimit = DownloadSpeedLimits.Speed25MBs }
            },
            defaults with
            {
                General = defaults.General with { ShowRemoteContentCard = false },
                Network = defaults.Network with { DownloadSpeedLimit = DownloadSpeedLimits.Speed50MBs },
                Updates = defaults.Updates with { EnableStartupCheck = false }
            }
        ];
        foreach (var item in examples)
        {
            var target = new LauncherSettings();
            Assert.True(item.TryApply(target));
            Assert.Equal(item, PortablePreferences.From(target));
        }
    }

    [Fact]
    public async Task WriteAndReadFile_RoundTripsUsesCamelCaseGroupedSchemaAndRejectsOversized()
    {
        using var dir = TestDirectory.Create();
        var path = dir.Sub(LauncherPaths.PortablePreferencesFileName);
        Assert.Equal("cafe-launcher-preferences.json", LauncherPaths.PortablePreferencesFileName);
        var exported = PortablePreferences.From(new LauncherSettings
        {
            ThemeMode = ThemeModes.Dark,
            Language = LauncherLanguages.Japanese,
            BackgroundVideoVolume = 42,
            EnableHttp2 = false
        });

        await exported.WriteNewFileAsync(path);
        var root = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
        Assert.Equal(1, root["schemaVersion"]!.GetValue<int>());
        Assert.Equal("dark", root["appearance"]!["themeMode"]!.GetValue<string>());
        Assert.Equal("ja", root["general"]!["language"]!.GetValue<string>());
        Assert.Equal(42, root["background"]!["videoVolume"]!.GetValue<int>());
        Assert.False(root["network"]!["enableHttp2"]!.GetValue<bool>());

        var read = await PortablePreferences.ReadFromFileAsync(path);
        Assert.Equal(exported, read);

        await Assert.ThrowsAsync<IOException>(() => exported.WriteNewFileAsync(path));

        await File.WriteAllTextAsync(path, new string(' ', PortablePreferences.MaxFileSizeBytes + 1));
        await Assert.ThrowsAsync<JsonException>(() => PortablePreferences.ReadFromFileAsync(path));
    }
}
