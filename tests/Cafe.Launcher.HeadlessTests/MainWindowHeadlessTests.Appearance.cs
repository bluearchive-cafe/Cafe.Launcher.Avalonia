using Avalonia.Controls.Primitives;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AppearanceExpanders_PointerStates_UseSharedBrushesOnTheRenderedSurface(bool dark)
    {
        using var variant = ThemeVariantSnapshot.Capture(dark ? ThemeVariant.Dark : ThemeVariant.Light);
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        context.ViewModel.Settings.Editor.Current.ThemeMode = dark ? ThemeModes.Dark : ThemeModes.Light;
        context.Flush();
        foreach (var expander in context.Single<SettingsAppearanceSection>().GetVisualDescendants().OfType<Expander>())
        {
            expander.IsExpanded = true;
            expander.BringIntoView();
            context.Flush();
            var header = expander.GetVisualDescendants().OfType<ToggleButton>().First();
            var surface = header.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsExpanderHeaderBorder");
            var focusRing = header.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FocusRing");
            var bounds = header.Bounds;
            var point = header.TranslatePoint(new Point(bounds.Width / 2, bounds.Height / 2), context.Window)!.Value;

            context.Window.MouseMove(point);
            context.Flush();
            Assert.Contains(":pointerover", header.Classes);
            Assert.Equal(context.ThemeResource("Launcher.Color.Button.Secondary.Hover"), surface.Background);
            Assert.Equal((byte)0, Assert.IsAssignableFrom<ISolidColorBrush>(focusRing.BorderBrush).Color.A);
            Assert.All(header.GetVisualDescendants().OfType<Border>().Where(b => !ReferenceEquals(b, surface)),
                b => Assert.True(b.Background is null or ISolidColorBrush { Color.A: 0 }));

            context.Window.MouseDown(point, MouseButton.Left);
            context.Flush();
            Assert.Equal(context.ThemeResource("Launcher.Color.Button.Secondary.Pressed"), surface.Background);
            Assert.Equal(bounds, header.Bounds);

            context.Window.MouseUp(point, MouseButton.Left);
            context.Flush();
            Assert.False(expander.IsExpanded);
            Assert.Equal(bounds, header.Bounds);

            header.IsEnabled = false;
            context.Flush();
            Assert.Equal((byte)0, Assert.IsAssignableFrom<ISolidColorBrush>(surface.Background).Color.A);
            Assert.Equal(bounds, header.Bounds);
            Assert.All(header.GetVisualDescendants().OfType<Border>().Where(b => !ReferenceEquals(b, surface)),
                b => Assert.True(b.Background is null or ISolidColorBrush { Color.A: 0 }));
        }
    }

    [AvaloniaFact]
    public void AppearanceSections_WhenExpandedAndNavigated_PreserveDraftAndResetOnReopen()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        var section = context.Single<SettingsAppearanceSection>();
        Assert.Single(section.GetVisualDescendants().OfType<Expander>());
        var advanced = section.FindControl<Expander>("AdvancedColorsExpander")!;
        Assert.False(advanced.IsExpanded);
        Assert.False(settings.IsSettingsDirty);

        advanced.IsExpanded = true;
        settings.SelectedCategory = SettingsCategoryCodes.General;
        settings.SelectedCategory = SettingsCategoryCodes.Appearance;
        context.Flush();
        Assert.True(advanced.IsExpanded);
        Assert.False(settings.IsSettingsDirty);
        Assert.False(settings.CanSaveSettings);
        Assert.All(section.GetVisualDescendants().OfType<SettingRow>().Where(r => r.IsEffectivelyVisible),
            row => Assert.Equal(FontWeight.Normal, row.FindControl<TextBlock>("RowTitle")!.FontWeight));

        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.Flush();
        Assert.False(advanced.IsExpanded);
        Assert.False(settings.IsSettingsDirty);
    }

    [AvaloniaFact]
    public void AppearanceAdvanced_WhenCollapsed_PreservesValueAndReturnsKeyboardFocus()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Appearance.IsAdvancedColorExpanded = true;
        context.Flush();
        var advanced = context.Single<SettingsAppearanceSection>().FindControl<Expander>("AdvancedColorsExpander")!;
        advanced.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible).Focus(NavigationMethod.Tab);
        settings.Editor.Current.NeutralColorStrategy = NeutralColorStrategies.SeedFollowing;
        advanced.IsExpanded = false;
        context.Flush();

        Assert.Equal(NeutralColorStrategies.SeedFollowing, settings.Editor.Current.NeutralColorStrategy);
        Assert.True(settings.IsSettingsDirty);
        var header = advanced.GetVisualDescendants().OfType<ToggleButton>().First();
        Assert.True(header.IsFocused);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.SettingsAdvancedColors], AutomationProperties.GetName(header));
        Assert.Equal(new Thickness(2), header.BorderThickness);
        Assert.Equal(context.Window.FindResource("Launcher.Color.FocusRing"), header.BorderBrush);
        Assert.Contains(header.GetVisualDescendants().OfType<Border>(),
            b => Equals(header.BorderBrush, b.BorderBrush) && b.BorderThickness == header.BorderThickness);

        advanced.IsExpanded = true;
        context.Flush();
        Assert.Equal(NeutralColorStrategies.SeedFollowing, settings.Editor.Current.NeutralColorStrategy);
    }

    [AvaloniaFact]
    public void AppearanceBackground_OffersSingleFilePickerAlongsideFolderAndClear()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        settings.Editor.Current.CustomBackgroundPath = "background.png";
        context.Flush();

        var row = context.Single<SettingsAppearanceSection>().GetVisualDescendants().OfType<SettingRow>()
            .Single(r => r.Title == context.ViewModel.Shell.I18n[LocalizationKeys.CustomBackground]);
        var buttons = row.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.Equal(4, buttons.Length);
        Assert.Same(context.ViewModel.NextWallpaperCommand, buttons[2].Command);
        Assert.False(buttons[2].IsEffectivelyVisible);
        Assert.Equal(3, buttons.Count(b => b.IsEffectivelyVisible));
        Assert.Same(settings.ChooseBackgroundFileCommand, buttons[0].Command);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.ChooseImageOrVideo], AutomationProperties.GetName(buttons[0]));
        Assert.Same(settings.ChooseBackgroundFolderCommand, buttons[1].Command);
        Assert.Same(settings.ClearBackgroundCommand, buttons[3].Command);
    }

    [AvaloniaTheory]
    [InlineData("png", false)]
    [InlineData("MP4", true)]
    [InlineData("mkv", true)]
    [InlineData("webm", true)]
    public async Task AppearanceBackground_WhenFolderSelected_ShowsSelectedFileLocation(string extension, bool isVideo)
    {
        using var context = CreateContext();
        var folder = context.Directory.Sub("wallpapers");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"selected-wallpaper.{extension}");
        if (isVideo) await File.WriteAllBytesAsync(path, []);
        else HeadlessTestHost.WriteSolidPng(path, Brushes.DarkSlateBlue, 160, 90);

        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        settings.Editor.Current.CustomBackgroundPath = folder;
        await WaitForBackgroundSelectionAsync(context, path);
        context.Flush();

        var section = context.Single<SettingsAppearanceSection>();
        var cycle = section.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Command == context.ViewModel.NextWallpaperCommand);
        Assert.True(cycle.IsEffectivelyVisible);
        var location = context.ByClass<Border>("settings-appearance-preview-card").GetVisualDescendants().OfType<TextBlock>()
            .Single(c => c.Classes.Contains("caption") && c.IsEffectivelyVisible);
        Assert.Equal(path, location.Text);
        Assert.Equal(path, ToolTip.GetTip(location));
        Assert.True(location.IsEffectivelyVisible);
        Assert.Equal(folder, settings.Editor.Current.CustomBackgroundPath);
        Assert.Equal(isVideo, section.GetVisualDescendants().OfType<SettingRow>()
            .Single(r => r.Title == context.ViewModel.Shell.I18n[LocalizationKeys.VideoBackgroundVolume]).IsEffectivelyVisible);

        var background = context.ViewModel.Background.BackgroundImageSource;
        File.Move(path, Path.Combine(folder, $"replacement.{extension}"));
        settings.Editor.Current.BackgroundVideoVolume = 35;
        await settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(path, location.Text);
        Assert.Same(background, context.ViewModel.Background.BackgroundImageSource);
        Assert.Equal(35, context.ViewModel.Background.BackgroundVideoVolume);
    }

    [AvaloniaTheory]
    [InlineData(BackgroundSources.Bundled)]
    [InlineData(BackgroundSources.Remote)]
    public async Task AppearanceBackground_WhenNonCustomSourceSelected_ShowsLocalizedName(string source)
    {
        byte[] imageBytes = [];
        using var context = CreateContext(configure: services =>
            services.AddSingleton<IRemoteHttpTransport>(new StubRemoteHttpTransport(_ => imageBytes)));
        var path = context.Directory.Sub("remote-background.png");
        HeadlessTestHost.WriteSolidPng(path, Brushes.DarkSlateBlue, 160, 90);
        imageBytes = await File.ReadAllBytesAsync(path);
        const string RemoteUrl = "https://images.example.invalid/background.png";
        var snapshot = new LauncherStatusSnapshot
        {
            Remote = new LauncherRemoteState
            {
                BaseConfig = new BaseConfigResponse
                {
                    LauncherBackgroundImg = RemoteUrl,
                    LauncherBackgroundImgCrc64 = await new Crc64Service().ComputeFileAsync(path)
                }
            }
        };

        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        var bg = context.ViewModel.Background;
        settings.Editor.Current.BackgroundSource = source;
        await settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        await bg.UpdateBackgroundImageAsync(settings.Editor.Current, snapshot, CancellationToken.None);
        context.Flush();

        var media = context.ByClass<Border>("settings-appearance-preview-card");
        var expected = context.ViewModel.Shell.I18n[source == BackgroundSources.Remote ? LocalizationKeys.BackgroundSourceRemote : LocalizationKeys.BackgroundSourceBundled];
        Assert.False(bg.HasBackgroundLoadFailure);
        Assert.Contains(media.GetVisualDescendants().OfType<TextBlock>(), c => c.IsEffectivelyVisible && c.Text == expected);
        Assert.Same(bg.BackgroundPreviewImage, media.GetVisualDescendants().OfType<Image>().Single().Source);

        if (source == BackgroundSources.Remote)
        {
            var location = media.GetVisualDescendants().OfType<TextBlock>().Single(c => c.IsEffectivelyVisible && c.Classes.Contains("caption"));
            Assert.Equal(RemoteUrl, ToolTip.GetTip(location));
            context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
            context.Flush();
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.BackgroundSourceRemote], location.Text);
            await bg.UpdateBackgroundImageAsync(settings.Editor.Current, null, CancellationToken.None);
            context.Flush();
            Assert.True(bg.HasBackgroundLoadFailure);
            Assert.DoesNotContain(media.GetVisualDescendants().OfType<TextBlock>(),
                c => c.IsEffectivelyVisible && c.Text == context.ViewModel.Shell.I18n[LocalizationKeys.BackgroundSourceRemote]);
        }

        await bg.UpdateBackgroundImageAsync(new LauncherSettings { BackgroundSource = BackgroundSources.Bundled }, null, CancellationToken.None);
        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        context.Flush();
        var bundled = media.GetVisualDescendants().OfType<TextBlock>().Single(c => c.IsEffectivelyVisible && c.Classes.Contains("caption"));
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.BackgroundSourceBundled], bundled.Text);
        Assert.Null(bg.CurrentBackgroundFilePath);
        Assert.False(bg.HasBackgroundLoadFailure);
    }

    [AvaloniaFact]
    public async Task AppearanceBackground_WhenFolderVideoFrameCaptured_UsesItOnlyInThumbnail()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses the bundled Windows decoder.");
        using var context = CreateContext();
        var folder = context.Directory.Sub("video-thumbnails");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "first-frame.mp4");
        HeadlessTestHost.WriteTwoFrameVideo(path);

        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        settings.Editor.Current.CustomBackgroundPath = folder;
        await WaitForBackgroundSelectionAsync(context, path);
        await context.ViewModel.Background.PendingVideoThumbnail.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();

        var image = context.ByClass<Border>("settings-appearance-thumbnail").GetVisualDescendants().OfType<Image>().Single();
        Assert.IsType<Avalonia.Media.Imaging.Bitmap>(image.Source);
        Assert.Same(context.ViewModel.Background.BackgroundPreviewImage, image.Source);
        Assert.NotSame(context.ViewModel.Background.BackgroundImageSource, image.Source);
        Assert.Equal(path, context.ViewModel.Background.BackgroundVideoPath);
        Assert.Equal(folder, settings.Editor.Current.CustomBackgroundPath);
    }

    [AvaloniaFact]
    public async Task AppearanceBackground_WhenVideoSelected_BlursThumbnailAndShowsVideoIcon()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        settings.Editor.Current.CustomBackgroundPath = "missing-thumbnail.mp4";
        await WaitForBackgroundSelectionAsync(context, settings.Editor.Current.CustomBackgroundPath);

        var thumbnail = context.ByClass<Border>("settings-appearance-thumbnail");
        var image = thumbnail.GetVisualDescendants().OfType<Image>().Single();
        Assert.IsType<BlurEffect>(image.Effect);
        var icon = Assert.Single(thumbnail.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>());
        Assert.True(icon.IsEffectivelyVisible);

        settings.ClearBackgroundCommand.Execute(null);
        await WaitForBackgroundSelectionAsync(context, null);
        Assert.Null(image.Effect);
        Assert.False(icon.IsEffectivelyVisible);
        Assert.Same(context.ViewModel.Background.BackgroundImageSource, image.Source);
    }

    [AvaloniaFact]
    public async Task AppearanceBackground_WhenFileFails_ShowsRecoveryOutsideCollapsedDetails()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        settings.Editor.Current.CustomBackgroundPath = "missing-appearance-background.png";
        await settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();
        Assert.True(context.ViewModel.Background.HasBackgroundLoadFailure);

        var warning = context.Single<Border>(b => b.Classes.Contains("inline-banner") && b.Classes.Contains("warning") && b.IsEffectivelyVisible);
        Assert.True(warning.IsEffectivelyVisible);
        Assert.True(context.ByCommand(settings.ChooseBackgroundFileCommand).IsEffectivelyVisible);

        settings.Editor.Current.BackgroundSource = BackgroundSources.Bundled;
        await settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();
        Assert.False(warning.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Golden_SettingsAppearance_MatchesBaseline()
    {
        using var context = CreateContext();
        PrepareGoldenWindow(context);
        OpenSettings(context);
        try
        {
            context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
            context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.Appearance;
            context.Flush();
            GoldenScreenshot.Compare(context.Window, "settings-appearance");
        }
        finally { context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.English, hasSnapshot: false); }
    }

    [AvaloniaFact]
    public void Golden_SettingsAppearanceAdvancedDark_MatchesBaseline()
    {
        using var variant = ThemeVariantSnapshot.Capture(ThemeVariant.Dark);
        using var context = CreateContext();
        PrepareGoldenWindow(context, ThemeVariant.Dark);
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        context.ViewModel.Settings.Editor.Current.ThemeMode = ThemeModes.Dark;
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#2E7DF6"), isDark: true);
        context.ViewModel.Settings.Appearance.IsAdvancedColorExpanded = true;
        context.Flush();
        var advanced = context.Single<SettingsAppearanceSection>().FindControl<Expander>("AdvancedColorsExpander")!;
        advanced.BringIntoView();
        context.Flush();
        var header = advanced.GetVisualDescendants().OfType<ToggleButton>().First();
        context.Window.MouseMove(header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), context.Window)!.Value);
        context.Flush();
        GoldenScreenshot.Compare(context.Window, "settings-appearance-advanced-dark");
    }

    [AvaloniaFact]
    public async Task Golden_SettingsVideoAudio_MatchesBaseline()
    {
        using var context = CreateContext();
        PrepareGoldenWindow(context);
        OpenSettings(context);
        try
        {
            context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
            context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.Appearance;
            context.Flush();
            var draft = context.ViewModel.Settings.Editor.Current;
            draft.BackgroundSource = BackgroundSources.Custom;
            draft.CustomBackgroundPath = "background.mp4";
            draft.BackgroundVideoVolume = 35;
            draft.BackgroundVideoMuted = true;
            await WaitForBackgroundSelectionAsync(context, draft.CustomBackgroundPath);
            context.Flush();
            var slider = context.ByAutomationName<Slider>(context.ViewModel.Shell.I18n[LocalizationKeys.VideoBackgroundVolume]);
            slider.GetVisualAncestors().OfType<SettingRow>().First().BringIntoView();
            context.Flush();
            GoldenScreenshot.Compare(context.Window, "settings-video-audio");
        }
        finally { context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.English, hasSnapshot: false); }
    }

    [AvaloniaFact]
    public void AppearanceSegments_SelectingAValueUpdatesTheDraftAndMarksSettingsDirty()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        var i18n = context.ViewModel.Shell.I18n;
        settings.Editor.Current.ThemeMode = ThemeModes.System;
        settings.Editor.Current.BackgroundFit = BackgroundFits.UniformToFill;
        settings.Editor.Current.NeutralColorStrategy = NeutralColorStrategies.BrandBlue;
        context.Flush();
        var section = context.Single<SettingsAppearanceSection>();

        var themeSegments = SegmentOptions(section, "SettingsThemeMode");
        Assert.Equal(3, themeSegments.Length);
        Assert.True(Assert.Single(themeSegments, s => AutomationProperties.GetName(s) == i18n[LocalizationKeys.ThemeSystem]).IsChecked);
        Assert.False(settings.IsSettingsDirty);

        Assert.Single(themeSegments, s => AutomationProperties.GetName(s) == i18n[LocalizationKeys.ThemeDark]).IsChecked = true;
        var fitSegments = SegmentOptions(section, "SettingsBackgroundFit");
        Assert.Equal(3, fitSegments.Length);
        Assert.True(Assert.Single(fitSegments, s => AutomationProperties.GetName(s) == i18n[LocalizationKeys.BackgroundFitUniformToFill]).IsChecked);
        Assert.Single(fitSegments, s => AutomationProperties.GetName(s) == i18n[LocalizationKeys.BackgroundFitUniform]).IsChecked = true;
        context.Flush();
        Assert.Equal(ThemeModes.Dark, settings.Editor.Current.ThemeMode);
        Assert.Equal(BackgroundFits.Uniform, settings.Editor.Current.BackgroundFit);
        Assert.True(settings.IsSettingsDirty);

        Assert.Empty(SegmentOptions(section, "SettingsNeutralColorStrategy"));
        settings.Appearance.IsAdvancedColorExpanded = true;
        context.Flush();
        var neutralSegments = SegmentOptions(section, "SettingsNeutralColorStrategy");
        Assert.Equal(2, neutralSegments.Length);
        Assert.Single(neutralSegments, s => AutomationProperties.GetName(s) == i18n[LocalizationKeys.NeutralColorStrategySeedFollowing]).IsChecked = true;
        context.Flush();
        Assert.Equal(NeutralColorStrategies.SeedFollowing, settings.Editor.Current.NeutralColorStrategy);
        Assert.True(settings.Appearance.IsSeedFollowingNeutralStrategySelected);
    }

    [AvaloniaFact]
    public void AppearanceThemeColor_ShowsTheResolvedColorOfEachSource()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        var combo = context.Single<SettingsAppearanceSection>().GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == context.ViewModel.Shell.I18n[LocalizationKeys.ThemeColor]);
        var options = settings.Options.ThemeColor;

        Assert.Equal(4, options.Count);
        Assert.All(options, o => Assert.Equal((byte)255, Assert.IsAssignableFrom<ISolidColorBrush>(o.PreviewBrush).Color.A));
        var selected = options.Single(o => o.Code == settings.Editor.Current.ThemeColorMode);
        var triggerDot = Assert.Single(combo.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("theme-color-dot"));
        Assert.Same(selected.PreviewBrush, triggerDot.Background);
    }

    private static RadioButton[] SegmentOptions(Control root, string groupName) =>
        root.GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.Classes.Contains("segment-option") && b.GroupName == groupName).ToArray();

    private static Task WaitForBackgroundSelectionAsync(TestContext context, string? path) =>
        HeadlessTestHost.WaitUntilAsync(
            () => context.ViewModel.Background.CurrentBackgroundFilePath == path
                && context.ViewModel.Settings.PendingAppearancePreview.IsCompleted,
            TimeSpan.FromSeconds(5), "The latest background selection did not settle.");
}
