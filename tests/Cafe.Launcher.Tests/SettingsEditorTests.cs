using System.ComponentModel;
using Cafe.Launcher.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class SettingsEditorTests
{
    private static SettingsEditor CreateEditor(LauncherSettings? snapshot = null)
    {
        var editor = new SettingsEditor();
        editor.ApplySnapshot(snapshot ?? new LauncherSettings());
        return editor;
    }

    [Fact]
    public void GetSavedSnapshot_WhenCurrentHasUnsavedChanges_ReturnsAppliedSnapshot()
    {
        var editor = CreateEditor(new LauncherSettings { PatchUrlGroup = PatchUrlGroups.Official });
        editor.Current.PatchUrlGroup = PatchUrlGroups.Cafe;

        Assert.Equal(PatchUrlGroups.Official, editor.GetSavedSnapshot().PatchUrlGroup);
    }

    [Theory]
    [InlineData("language")]
    [InlineData("http2")]
    [InlineData("m3")]
    [InlineData("windowBounds")]
    [InlineData("gameRuntimeRunner")]
    public void CurrentPropertyChange_MarksDirtyAndDiscardRestoresSnapshot(string scenario)
    {
        var editor = CreateEditor(new LauncherSettings
        {
            Language = LauncherLanguages.Auto,
            EnableHttp2 = false,
            ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.CelebiScore,
            ThemeColorVariant = ThemeColorVariants.TonalSpot,
            NeutralColorStrategy = NeutralColorStrategies.BrandBlue,
            RememberWindowPositionAndSize = false
        });

        switch (scenario)
        {
            case "language":
                editor.Current.Language = LauncherLanguages.Japanese;
                Assert.True(editor.IsDirty);
                Assert.Equal(LauncherLanguages.Japanese, editor.Current.Language);
                editor.Discard();
                Assert.Equal(LauncherLanguages.Auto, editor.Current.Language);
                break;
            case "http2":
                editor.Current.EnableHttp2 = true;
                Assert.True(editor.IsDirty);
                editor.Discard();
                Assert.False(editor.Current.EnableHttp2);
                break;
            case "m3":
                editor.Current.ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.Wu;
                editor.Current.ThemeColorVariant = ThemeColorVariants.Expressive;
                editor.Current.NeutralColorStrategy = NeutralColorStrategies.SeedFollowing;
                Assert.True(editor.IsDirty);
                editor.Discard();
                Assert.Equal(ThemeColorExtractionAlgorithms.CelebiScore, editor.Current.ThemeColorExtractionAlgorithm);
                Assert.Equal(ThemeColorVariants.TonalSpot, editor.Current.ThemeColorVariant);
                Assert.Equal(NeutralColorStrategies.BrandBlue, editor.Current.NeutralColorStrategy);
                break;
            case "windowBounds":
                editor.Current.RememberWindowPositionAndSize = true;
                Assert.True(editor.IsDirty);
                editor.Discard();
                Assert.False(editor.Current.RememberWindowPositionAndSize);
                break;
            default:
                editor.Current.GameRuntime.Runner = GameRuntimeRunners.Umu;
                Assert.True(editor.IsDirty);
                editor.Discard();
                Assert.Equal(GameRuntimeRunners.Auto, editor.Current.GameRuntime.Runner);
                break;
        }

        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void CurrentPropertyChange_WhenRevertedToSavedValue_ClearsDirty()
    {
        var editor = CreateEditor(new LauncherSettings { Language = LauncherLanguages.Auto });
        editor.Current.Language = LauncherLanguages.Japanese;
        editor.Current.Language = LauncherLanguages.Auto;

        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void ApplySnapshot_LoadsAllFields()
    {
        var editor = CreateEditor(new LauncherSettings
        {
            GamePath = @"D:\Games", LaunchCheckMode = LaunchCheckModes.RemoteManifest,
            ProxyMode = ProxyModes.System, CloseBehavior = CloseBehaviors.Exit,
            Language = LauncherLanguages.Japanese, ThemeMode = ThemeModes.Dark,
            ThemeColorMode = ThemeColorModes.Custom, ThemeColorExtractionAlgorithm = ThemeColorExtractionAlgorithms.Wu,
            ThemeColorVariant = ThemeColorVariants.Expressive, NeutralColorStrategy = NeutralColorStrategies.SeedFollowing,
            CustomThemeColor = "#FF00FF00", DownloadSpeedLimit = DownloadSpeedLimits.Speed10MBs,
            EnableStartupUpdateCheck = false, ShowRemoteContentCard = false,
            PatchUrlGroup = PatchUrlGroups.Cafe, CustomBackgroundPath = @"C:\wallpaper.png",
            BackgroundSource = BackgroundSources.Custom, BackgroundFit = BackgroundFits.Fill,
            BackgroundFillColor = "#FF112233", ResourcePanelUid = "12345", UpdateChannel = UpdateChannels.Beta
        });

        var c = editor.Current;
        Assert.Equal(@"D:\Games", c.GamePath);
        Assert.Equal(LaunchCheckModes.RemoteManifest, c.LaunchCheckMode);
        Assert.Equal(ProxyModes.System, c.ProxyMode);
        Assert.Equal(CloseBehaviors.Exit, c.CloseBehavior);
        Assert.Equal(LauncherLanguages.Japanese, c.Language);
        Assert.Equal(ThemeModes.Dark, c.ThemeMode);
        Assert.Equal(ThemeColorModes.Custom, c.ThemeColorMode);
        Assert.Equal(ThemeColorExtractionAlgorithms.Wu, c.ThemeColorExtractionAlgorithm);
        Assert.Equal(ThemeColorVariants.Expressive, c.ThemeColorVariant);
        Assert.Equal(NeutralColorStrategies.SeedFollowing, c.NeutralColorStrategy);
        Assert.Equal("#FF00FF00", c.CustomThemeColor);
        Assert.Equal(DownloadSpeedLimits.Speed10MBs, c.DownloadSpeedLimit);
        Assert.False(c.EnableStartupUpdateCheck);
        Assert.False(c.ShowRemoteContentCard);
        Assert.Equal(PatchUrlGroups.Cafe, c.PatchUrlGroup);
        Assert.Equal(@"C:\wallpaper.png", c.CustomBackgroundPath);
        Assert.Equal(BackgroundSources.Custom, c.BackgroundSource);
        Assert.Equal(BackgroundFits.Fill, c.BackgroundFit);
        Assert.Equal("#FF112233", c.BackgroundFillColor);
        Assert.Equal("12345", c.ResourcePanelUid);
        Assert.Equal(UpdateChannels.Beta, c.UpdateChannel);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void Commit_ModifiesSingleAndMultipleFields_AndApplySnapshotClearsDirty()
    {
        var editor = CreateEditor(new LauncherSettings { Language = LauncherLanguages.Auto, ProxyMode = ProxyModes.Direct });

        editor.Commit(s => s.Language = LauncherLanguages.Japanese);
        Assert.Equal(LauncherLanguages.Japanese, editor.Current.Language);
        Assert.True(editor.IsDirty);

        editor.Commit(s => { s.Language = LauncherLanguages.English; s.ProxyMode = ProxyModes.System; });
        Assert.Equal(LauncherLanguages.English, editor.Current.Language);
        Assert.Equal(ProxyModes.System, editor.Current.ProxyMode);
        Assert.True(editor.IsDirty);

        editor.ApplySnapshot(new LauncherSettings { Language = LauncherLanguages.Japanese });
        Assert.False(editor.IsDirty);
        Assert.Equal(LauncherLanguages.Japanese, editor.Current.Language);
    }

    [Fact]
    public void Discard_RevertsCommittedChangesAndIsNoOpWhenClean()
    {
        var editor = CreateEditor(new LauncherSettings { Language = LauncherLanguages.Auto, ThemeMode = ThemeModes.System });
        editor.Commit(s => { s.Language = LauncherLanguages.Japanese; s.ThemeMode = ThemeModes.Dark; });

        editor.Discard();
        Assert.Equal(LauncherLanguages.Auto, editor.Current.Language);
        Assert.Equal(ThemeModes.System, editor.Current.ThemeMode);
        Assert.False(editor.IsDirty);

        editor.ApplySnapshot(new LauncherSettings { Language = LauncherLanguages.Japanese });
        editor.Discard();
        Assert.Equal(LauncherLanguages.Japanese, editor.Current.Language);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void GetSnapshot_ReturnsCompleteLauncherSettings()
    {
        var editor = CreateEditor(new LauncherSettings { Language = LauncherLanguages.English, ThemeMode = ThemeModes.Light, ProxyMode = ProxyModes.Direct });

        var snapshot = editor.GetSnapshot();
        snapshot.Language = LauncherLanguages.Japanese;

        Assert.Equal(LauncherLanguages.Japanese, snapshot.Language);
        Assert.Equal(LauncherLanguages.English, editor.Current.Language);
        Assert.Equal(ThemeModes.Light, snapshot.ThemeMode);
        Assert.Equal(ProxyModes.Direct, snapshot.ProxyMode);
        Assert.NotNull(snapshot.GamePath);
        Assert.NotNull(snapshot.LaunchCheckMode);
    }

    [Fact]
    public void DefaultValues_MatchLauncherSettingsDefaults()
    {
        var c = new SettingsEditor(BuildInfo.Identity).Current;
        var expectedGroup = CultureInfo.CurrentUICulture.Name is
            "zh-CN" or "zh-TW" or "zh-HK" or "zh-MO" or "zh-SG" or "zh-Hans" or "zh-Hant"
            ? PatchUrlGroups.Cafe : PatchUrlGroups.Official;

        Assert.Equal("", c.GamePath);
        Assert.Equal(LaunchCheckModes.LocalManifest, c.LaunchCheckMode);
        Assert.Equal(ProxyModes.Auto, c.ProxyMode);
        Assert.Equal(CloseBehaviors.Minimize, c.CloseBehavior);
        Assert.Equal(LauncherLanguages.Auto, c.Language);
        Assert.Equal(ThemeModes.System, c.ThemeMode);
        Assert.Equal(ThemeColorModes.Default, c.ThemeColorMode);
        Assert.Equal(LauncherConstants.DefaultThemeColor, c.CustomThemeColor);
        Assert.Empty(c.ThemeColorPalette);
        Assert.Equal(0, c.SelectedThemeColorPaletteIndex);
        Assert.Equal(DownloadSpeedLimits.Unlimited, c.DownloadSpeedLimit);
        Assert.True(c.EnableStartupUpdateCheck);
        Assert.True(c.ShowRemoteContentCard);
        Assert.Equal(expectedGroup, c.PatchUrlGroup);
        Assert.Equal("", c.CustomBackgroundPath);
        Assert.Equal(BackgroundSources.Bundled, c.BackgroundSource);
        Assert.Equal(BackgroundFits.UniformToFill, c.BackgroundFit);
        Assert.Equal("#FF000000", c.BackgroundFillColor);
        Assert.Equal("", c.ResourcePanelUid);
        Assert.Equal(BuildInfo.LauncherVersion.Contains('-', StringComparison.Ordinal) ? UpdateChannels.Beta : UpdateChannels.Stable, c.UpdateChannel);
    }

    [Theory]
    [InlineData("commit")]
    [InlineData("apply")]
    [InlineData("discard")]
    public void PropertyChanged_FiresOnStateMutation(string action)
    {
        var editor = new SettingsEditor();
        if (action != "apply") { editor.ApplySnapshot(new LauncherSettings { Language = LauncherLanguages.Auto }); }
        if (action == "discard") { editor.Commit(s => s.Language = LauncherLanguages.Japanese); }
        string? changedProperty = null;
        editor.PropertyChanged += (_, e) => changedProperty = e.PropertyName;

        if (action == "commit") { editor.Commit(s => s.Language = LauncherLanguages.Japanese); }
        else if (action == "apply") { editor.ApplySnapshot(new LauncherSettings { Language = LauncherLanguages.Japanese }); }
        else { editor.Discard(); }

        Assert.NotNull(changedProperty);
    }

    [Fact]
    public void GameRuntimePathChange_WhenReverted_MarksDirtyThenClearsIt()
    {
        var editor = CreateEditor();
        editor.Current.GameRuntime.RunnerPath = "/opt/umu/bin/umu-run";
        Assert.True(editor.IsDirty);
        editor.Current.GameRuntime.PrefixPath = "/home/user/prefixes/ba";
        Assert.True(editor.IsDirty);

        (editor.Current.GameRuntime.RunnerPath, editor.Current.GameRuntime.PrefixPath) = (null, null);
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void GameRuntime_WhenReplaced_TracksOnlyTheCurrentInstance()
    {
        var editor = CreateEditor();
        var previous = editor.Current.GameRuntime;
        editor.Current.GameRuntime = previous.DeepClone();
        Assert.False(editor.IsDirty);
        var changes = new List<string?>();
        editor.CurrentPropertyChanged += (_, change) => changes.Add(change.PropertyName);

        previous.RunnerPath = "/old";
        Assert.Empty(changes);
        editor.Current.GameRuntime.RunnerPath = "/new";
        Assert.True(editor.IsDirty);
        Assert.Equal([nameof(GameRuntimeSettings.RunnerPath)], changes);

        var discarded = editor.Current.GameRuntime;
        editor.Discard();
        discarded.RunnerPath = "/discarded";
        Assert.Single(changes);
        Assert.False(editor.IsDirty);
        editor.Current.GameRuntime.EnableMangoHud = true;
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void GameRuntimePropertyChange_WhenNestedValueChanges_RaisesCurrentPropertyChanged()
    {
        var editor = CreateEditor();
        var propertyNames = new List<string>();
        editor.CurrentPropertyChanged += (_, e) => propertyNames.Add(e.PropertyName ?? string.Empty);

        editor.Current.GameRuntime.ProtonPath = "/home/user/Proton";

        Assert.Contains(nameof(GameRuntimeSettings.ProtonPath), propertyNames);
    }

    [Fact]
    public void CurrentPropertyChange_DoesNotRaiseCurrentReferenceChanged()
    {
        var editor = CreateEditor(new LauncherSettings { Language = LauncherLanguages.Auto });
        var editorProperties = new List<string>();
        editor.PropertyChanged += (_, e) => editorProperties.Add(e.PropertyName ?? string.Empty);

        editor.Current.Language = LauncherLanguages.Japanese;
        Assert.DoesNotContain(nameof(SettingsEditor.Current), editorProperties);
        Assert.Contains(nameof(SettingsEditor.IsDirty), editorProperties);

        editorProperties.Clear();
        editor.Discard();
        Assert.Contains(nameof(SettingsEditor.Current), editorProperties);
    }
}
