using System.Text.Json;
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
            valid with { Version = 2 }, valid with { Volume = -1 }, valid with { Volume = 101 },
            valid with { Language = "?" }, valid with { Theme = "?" }, valid with { Motion = "?" },
            valid with { Proxy = "?" }, valid with { Limit = "?" }, valid with { AfterLaunch = "?" },
            valid with { Close = "?" }, valid with { Fit = "?" }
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
            defaults with { Language = LauncherLanguages.English, Theme = ThemeModes.Light, Motion = MotionModes.Full,
                Proxy = ProxyModes.Direct, Limit = DownloadSpeedLimits.Speed1MBs, Close = CloseBehaviors.Exit,
                AfterLaunch = AfterLaunchBehaviors.KeepOpen, Fit = BackgroundFits.Fill, Volume = 100 },
            defaults with { Language = LauncherLanguages.SimplifiedChinese, Theme = ThemeModes.Dark,
                Motion = MotionModes.Reduced, Proxy = ProxyModes.System, Limit = DownloadSpeedLimits.Speed5MBs,
                AfterLaunch = AfterLaunchBehaviors.Exit, Fit = BackgroundFits.Uniform, Muted = true, Http2 = false },
            defaults with { Language = LauncherLanguages.TraditionalChinese, Limit = DownloadSpeedLimits.Speed10MBs },
            defaults with { Language = LauncherLanguages.Japanese, Limit = DownloadSpeedLimits.Speed25MBs },
            defaults with { Limit = DownloadSpeedLimits.Speed50MBs, CheckUpdates = false, ShowContent = false }
        ];
        foreach (var item in examples)
        {
            var target = new LauncherSettings();
            Assert.True(item.TryApply(target));
            Assert.Equal(item, PortablePreferences.From(target));
        }
    }

    [Fact]
    public async Task WriteAndReadFile_RoundTripsRejectsOversizedAndNeverOverwritesExisting()
    {
        using var dir = TestDirectory.Create();
        var path = dir.Sub(LauncherPaths.PortablePreferencesFileName);
        var exported = PortablePreferences.From(new LauncherSettings
        {
            ThemeMode = ThemeModes.Dark,
            Language = LauncherLanguages.Japanese,
            BackgroundVideoVolume = 42,
            EnableHttp2 = false
        });

        await exported.WriteNewFileAsync(path);
        var read = await PortablePreferences.ReadFromFileAsync(path);
        Assert.Equal(exported, read);

        await Assert.ThrowsAsync<IOException>(() => exported.WriteNewFileAsync(path));

        await File.WriteAllTextAsync(path, new string(' ', PortablePreferences.MaxFileSizeBytes + 1));
        await Assert.ThrowsAsync<JsonException>(() => PortablePreferences.ReadFromFileAsync(path));
    }
}
