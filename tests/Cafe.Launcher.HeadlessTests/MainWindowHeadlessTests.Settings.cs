using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using System.Runtime.InteropServices;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task PlayTimeButton_OpensGameRecordsAndHonorsSavedOptOut()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        var vm = context.ViewModel;
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());
        context.Window.Show();
        context.Flush();
        var button = context.Window.FindControl<Button>("PlayTimeButton")!;
        Assert.True(button.IsEffectivelyVisible);
        AssertControlInsideWindow(button, context.Window);
        Assert.Same(vm.OpenPlayTimeCommand, button.Command);
        var text = context.Window.FindControl<TextBlock>("PlayTimeHoverText")!;
        Assert.DoesNotContain("play-time-expanded", button.Classes);
        Assert.Equal(0, text.Opacity);
        var center = button.TranslatePoint(button.Bounds.Center - button.Bounds.Position, context.Window)!.Value;
        context.Window.MouseMove(center);
        context.Flush();
        Assert.Contains("play-time-expanded", button.Classes);
        Assert.Equal(1, text.Opacity);
        Assert.Equal(vm.Tools.TodayPlayTimeText, text.Text);
        context.Window.MouseMove(new Point(20, 20));
        context.Flush();
        Assert.DoesNotContain("play-time-expanded", button.Classes);
        Assert.Equal(0, text.Opacity);
        await vm.OpenPlayTimeCommand.ExecuteAsync(null);
        context.Flush();
        Assert.True(vm.Tools.IsReportPanelVisible);
        Assert.NotNull(vm.Tools.Chart);
        Assert.True(vm.ModalHost.IsPlayTimeReportInteractive);
        Assert.False(vm.WindowChrome.IsSettingsVisible);
        var report = context.Single<MainWindowPlayTimeReportOverlay>();
        var bars = report.FindControl<ItemsControl>("PlayChartBars")!;
        Assert.Equal(7, bars.ItemCount);
        report.FindControl<RadioButton>("PlayRangeDay")!.IsChecked = true;
        context.Flush();
        Assert.Equal(24, bars.ItemCount);
        report.FindControl<RadioButton>("PlayRangeMonth")!.IsChecked = true;
        context.Flush();
        Assert.Equal(30, bars.ItemCount);
        Assert.True(vm.TryHandleEscape());
        context.Flush();
        Assert.False(vm.Tools.IsReportPanelVisible);
        Assert.True(vm.ModalHost.IsBaseLayerInteractive);
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { RecordActivity = false });
        context.Flush();
        Assert.False(button.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task PlayTimeReportOverlay_RangeDetailsClearAndEscape_WorkEndToEnd()
    {
        var now = new DateTime(2026, 12, 26, 18, 0, 0);
        using var context = CreateContext(configure: services => services.AddSingleton(
            new PresentationEnvironment { GetLocalNow = () => now }));
        context.SetSize(1024, 640);
        var stamp = PlayInterval.Timestamp(now.AddHours(-2));
        await Cafe.Launcher.Core.Helpers.AtomicJsonFileStore.WriteAsync(
            context.Directory.DataRoot.ActivityPath,
            new ActivityData
            {
                Seconds = 3600,
                Sessions = 1,
                Intervals = [new(stamp, stamp + 3600)]
            },
            Cafe.Launcher.Core.Helpers.CoreStrictStorageJsonContext.Default.ActivityData);
        var vm = context.ViewModel;
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());
        context.Window.Show();
        await vm.OpenPlayTimeCommand.ExecuteAsync(null);
        context.Flush();

        var report = context.Single<MainWindowPlayTimeReportOverlay>();
        var bars = report.FindControl<ItemsControl>("PlayChartBars")!;
        Assert.Equal(7, bars.ItemCount);

        report.FindControl<RadioButton>("PlayRangeDay")!.IsChecked = true;
        context.Flush();
        Assert.Equal(24, bars.ItemCount);

        report.FindControl<RadioButton>("PlayRangeMonth")!.IsChecked = true;
        context.Flush();
        Assert.Equal(30, bars.ItemCount);

        report.FindControl<RadioButton>("PlayRangeWeek")!.IsChecked = true;
        context.Flush();
        Assert.Equal(7, bars.ItemCount);

        var expander = report.FindControl<Expander>("PlayDetailsExpander")!;
        Assert.Contains("play-time-report-expander", expander.Classes);
        Assert.False(expander.IsExpanded);
        expander.IsExpanded = true;
        context.Flush();
        Assert.True(expander.IsExpanded);

        var localizer = vm.Shell.I18n;
        var clearButton = report.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Command == vm.Tools.RequestClearCommand);
        clearButton.Command!.Execute(null);
        context.Flush();
        Assert.True(vm.Tools.ConfirmingClear);

        var cancelClearButton = report.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Command == vm.Tools.CancelClearCommand);
        cancelClearButton.Command!.Execute(null);
        context.Flush();
        Assert.False(vm.Tools.ConfirmingClear);

        clearButton.Command.Execute(null);
        context.Flush();
        await vm.Tools.ClearActivityCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(vm.Tools.ConfirmingClear);
        Assert.True(vm.Tools.Chart!.Empty);

        Assert.True(vm.TryHandleEscape());
        context.Flush();
        Assert.False(vm.Tools.IsReportPanelVisible);
        Assert.True(vm.ModalHost.IsBaseLayerInteractive);
    }

    [AvaloniaFact]
    public async Task TitleBarContextMenu_NextWallpaperAction_CyclesCustomWallpaperFolder()
    {
        using var context = CreateContext();
        var folder = context.Directory.Sub("wallpapers");
        Directory.CreateDirectory(folder);
        var first = Path.Combine(folder, "a.png");
        var second = Path.Combine(folder, "b.png");
        HeadlessTestHost.WriteSolidPng(first, Brushes.DarkSlateBlue, 160, 90);
        HeadlessTestHost.WriteSolidPng(second, Brushes.DarkOliveGreen, 160, 90);

        context.Window.Show();
        context.ViewModel.Settings.Editor.ApplySnapshot(new LauncherSettings
        {
            BackgroundSource = BackgroundSources.Custom,
            CustomBackgroundPath = folder
        });
        await context.ViewModel.Background.UpdateBackgroundImageAsync(
            context.ViewModel.Settings.Editor.GetSnapshot(), null, CancellationToken.None);
        context.Flush();

        var titleBar = context.Window.FindControl<Grid>("TitleBar")!;
        var menu = Assert.IsType<ContextMenu>(titleBar.ContextMenu);
        menu.Open(titleBar);
        context.Flush();
        var nextWallpaperItem = menu.Items.OfType<MenuItem>()
            .Single(item => item.Command == context.ViewModel.NextWallpaperCommand);
        Assert.True(nextWallpaperItem.IsVisible);

        var before = context.ViewModel.Background.CurrentBackgroundLocation;
        Assert.NotNull(before);
        await context.ViewModel.NextWallpaperCommand.ExecuteAsync(null);
        context.Flush();
        var after = context.ViewModel.Background.CurrentBackgroundLocation;
        Assert.NotNull(after);
        Assert.NotEqual(before, after);
        menu.Close();
        context.Flush();
    }

    [AvaloniaTheory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public async Task VideoBackgroundSettings_WhenDraftChanges_UpdatesVolumeAndVisibility(string language)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        var settings = context.ViewModel.Settings.Editor.Current;
        settings.CustomBackgroundPath = "missing-background.MP4";
        settings.BackgroundSource = BackgroundSources.Custom;
        await WaitForBackgroundSelectionAsync(context, settings.CustomBackgroundPath);
        context.Flush();

        var slider = context.ByAutomationName<Slider>(context.ViewModel.Shell.I18n[LocalizationKeys.VideoBackgroundVolume]);
        var mute = context.ByAutomationName<ToggleSwitch>(context.ViewModel.Shell.I18n[LocalizationKeys.VideoBackgroundMute]);
        Assert.True(slider.IsEffectivelyVisible);
        Assert.Equal(0, slider.Value);
        Assert.True(mute.IsEffectivelyVisible);
        Assert.False(mute.IsChecked);

        using var typography = new TypographyScaleSnapshot(context.Window, 1.5);
        context.Flush();
        var row = slider.GetVisualAncestors().OfType<SettingRow>().First();
        var action = row.FindControl<ContentPresenter>("ActionPresenter")!;
        Assert.True(action.Bounds.Right <= row.Bounds.Width + 1);
        foreach (var control in new Control[] { slider, mute })
        {
            var point = control.TranslatePoint(default, row)!.Value;
            Assert.True(point.X >= -1 && point.X + control.Bounds.Width <= row.Bounds.Width + 1);
        }

        var percentage = row.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Text == "0%");
        var percentageWidth = percentage.Bounds.Width;
        var mutePosition = mute.TranslatePoint(default, row)!.Value;
        var sliderPosition = slider.TranslatePoint(default, row)!.Value;
        foreach (var volume in new[] { 35, 100, 0 })
        {
            slider.Value = volume;
            context.Flush();
            Assert.Equal(percentageWidth, percentage.Bounds.Width);
            Assert.Equal(mutePosition, mute.TranslatePoint(default, row)!.Value);
            Assert.Equal(sliderPosition, slider.TranslatePoint(default, row)!.Value);
            Assert.True(percentage.TextLayout.Width <= percentage.Bounds.Width + 1);
        }

        slider.Value = 35;
        await context.ViewModel.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        context.Flush();
        Assert.Equal(35, settings.BackgroundVideoVolume);
        Assert.Equal(35, context.ViewModel.Background.BackgroundVideoVolume);

        mute.IsChecked = true;
        await context.ViewModel.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(settings.BackgroundVideoMuted);
        Assert.Equal(35, settings.BackgroundVideoVolume);
        Assert.Equal(0, context.ViewModel.Background.BackgroundVideoVolume);
        slider.Value = 60;
        await context.ViewModel.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(60, settings.BackgroundVideoVolume);
        Assert.Equal(0, context.ViewModel.Background.BackgroundVideoVolume);
        mute.IsChecked = false;
        await context.ViewModel.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(60, context.ViewModel.Background.BackgroundVideoVolume);

        settings.BackgroundSource = BackgroundSources.Bundled;
        await WaitForBackgroundSelectionAsync(context, null);
        context.Flush();
        Assert.False(slider.IsEffectivelyVisible);
        Assert.False(mute.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Settings_WhenLanguageChanges_RefreshesVisibleCategoryTitle()
    {
        using var context = CreateContext();
        OpenSettings(context);

        var categoryTitle = context.ByClass<TextBlock>("category-title");
        var description = context.ByName<TextBlock>("SettingsCategoryDescription");
        var english = categoryTitle.Text;
        var englishDescription = description.Text;

        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        context.Flush();

        Assert.NotEqual(english, categoryTitle.Text);
        Assert.Equal(
            context.ViewModel.Settings.Options.SettingsCategories.First(o => o.Code == context.ViewModel.Settings.SelectedCategory).DisplayName,
            categoryTitle.Text);
        Assert.NotEqual(englishDescription, description.Text);
        foreach (var option in context.ViewModel.Settings.Options.SettingsCategories)
        {
            context.ViewModel.Settings.SelectedCategory = option.Code;
            context.Flush();
            Assert.False(string.IsNullOrWhiteSpace(description.Text));
            Assert.Equal(option.Description, description.Text);
        }
    }

    private static async Task<TestContext> OpenGoldenAboutAsync(bool dark, double? width = null)
    {
        var variant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var context = CreateContext();
        PrepareGoldenWindow(context, variant);
        if (width.HasValue) context.Window.Width = width.Value;
        OpenSettings(context, SettingsCategoryCodes.About);
        context.ViewModel.Settings.Editor.Current.ThemeMode = dark ? ThemeModes.Dark : ThemeModes.Light;
        await context.ViewModel.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(5));
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#2E7DF6"), isDark: dark);
        context.Flush();
        return context;
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsAbout_IdentityActions_ShareGeometryAndPreservePrimaryEmphasis(bool dark)
    {
        using var theme = ThemeVariantSnapshot.Capture(dark ? ThemeVariant.Dark : ThemeVariant.Light);
        using var context = await OpenGoldenAboutAsync(dark);

        var update = context.ByCommand(context.ViewModel.Settings.CheckForUpdatesCommand);
        var buttons = Assert.IsType<WrapPanel>(update.Parent).Children.OfType<Button>().ToArray();
        Assert.Equal(3, buttons.Length);
        foreach (var button in buttons)
        {
            Assert.Equal(40, button.Bounds.Height);
            Assert.Equal(new CornerRadius(999), button.CornerRadius);
            Assert.Equal(buttons[1].Padding, button.Padding);
        }

        Assert.Equal(context.ThemeResource("Launcher.Color.Primary"), update.Background);
        Assert.Equal(context.ThemeResource("Launcher.Color.OnPrimary"), update.Foreground);
        Assert.Equal(context.ThemeResource("Launcher.Color.SecondaryContainer"), buttons[1].Background);
        var bounds = buttons.Select(b => b.Bounds).ToArray();
        var surface = Assert.Single(update.GetVisualChildren().OfType<Border>());
        var point = update.TranslatePoint(new Point(10, 10), context.Window)!.Value;
        context.Window.MouseMove(point);
        context.Flush();
        Assert.Equal(context.ThemeResource("Launcher.Color.Primary.Hover"), surface.Background);
        context.Window.MouseDown(point, MouseButton.Left);
        context.Flush();
        Assert.Equal(context.ThemeResource("Launcher.Color.Primary.Pressed"), surface.Background);
        context.Window.MouseMove(new Point(20, 20));
        context.Window.MouseUp(new Point(20, 20), MouseButton.Left);
        buttons[1].Focus(NavigationMethod.Unspecified);
        update.Focus(NavigationMethod.Tab);
        context.Flush();
        Assert.Equal(context.ThemeResource("Launcher.Color.OnPrimary"), surface.BorderBrush);
        Assert.Equal(bounds, buttons.Select(b => b.Bounds).ToArray());
        update.IsEnabled = false;
        context.Flush();
        Assert.Equal(context.ThemeResource("Launcher.Color.Content.Row"), surface.Background);
        Assert.Equal(bounds, buttons.Select(b => b.Bounds).ToArray());
    }

    [AvaloniaTheory]
    [InlineData(1300, false)]
    [InlineData(1300, true)]
    [InlineData(1301, false)]
    [InlineData(1301, true)]
    [InlineData(1024, false)]
    [InlineData(1024, true)]
    public async Task SettingsAbout_IdentityActions_AlignPaintedEdgesToDevicePixels(double width, bool dark)
    {
        var variant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        using var theme = ThemeVariantSnapshot.Capture(variant);
        using var context = await OpenGoldenAboutAsync(dark, width);
        Assert.Equal(variant, context.Window.ActualThemeVariant);

        var row = Assert.IsType<WrapPanel>(context.ByCommand(context.ViewModel.Settings.CheckForUpdatesCommand).Parent);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)context.Window.Bounds.Width, (int)context.Window.Bounds.Height));
        bitmap.Render(context.Window);
        foreach (var button in row.Children.OfType<Button>())
        {
            var border = Assert.Single(button.GetVisualChildren().OfType<Border>());
            var origin = border.TranslatePoint(default, context.Window)!.Value;
            foreach (var edge in new[] { origin.X, origin.Y, origin.X + border.Bounds.Width, origin.Y + border.Bounds.Height })
            {
                var physicalEdge = edge * context.Window.RenderScaling;
                Assert.Equal(Math.Round(physicalEdge), physicalEdge, precision: 6);
            }

            // Full-pill buttons have curved left/right caps; verify straight top edge pixel alignment.
            var strip = new byte[8 * 4];
            var handle = GCHandle.Alloc(strip, GCHandleType.Pinned);
            try
            {
                bitmap.CopyPixels(new PixelRect((int)(origin.X + border.Bounds.Width / 2), (int)origin.Y - 1, 1, 8),
                    handle.AddrOfPinnedObject(), strip.Length, 4);
            }
            finally { handle.Free(); }

            var outside = strip.AsSpan(0, 4).ToArray();
            var inside = strip.AsSpan(strip.Length - 4, 4).ToArray();
            Assert.False(outside.AsSpan().SequenceEqual(inside));
            for (var offset = 0; offset < strip.Length; offset += 4)
            {
                var pixel = strip.AsSpan(offset, 4);
                Assert.True(pixel.SequenceEqual(outside) || pixel.SequenceEqual(inside), "Straight button edges must not have partially covered pixels.");
            }
        }
    }

    private static TestContext OpenSettingsAboutOnDate(Func<DateTime> clock)
    {
        var context = CreateContext(configure: services => services.AddSingleton(new PresentationEnvironment { GetLocalNow = clock }));
        OpenSettings(context, SettingsCategoryCodes.About);
        return context;
    }

    private static TestContext OpenSettingsAboutOnDate(DateTime date) => OpenSettingsAboutOnDate(() => date);

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsAbout_OnDecemberEighth_ActivatingProductNameShowsEasterEgg(bool useKeyboard)
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0);
        using var context = OpenSettingsAboutOnDate(() => now);

        var button = Assert.Single(context.All<Button>(), c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible);
        var versionCaption = Assert.Single(context.All<TextBlock>(), b => b.IsEffectivelyVisible && b.Text == context.ViewModel.Shell.VersionCaptionText);
        var initialProductName = context.ViewModel.Shell.ProductName;
        Assert.Equal(initialProductName, AutomationProperties.GetName(button));
        Assert.InRange(Math.Abs(button.Bounds.X - versionCaption.Bounds.X), 0d, 0.5d);
        Assert.Empty(context.ViewModel.Toasts.ActiveToasts);

        void ActivateOnce()
        {
            now = now.AddMilliseconds(300);
            if (useKeyboard)
            {
                Assert.True(button.Focus(NavigationMethod.Tab));
                context.PressKey(Key.Enter, PhysicalKey.Enter);
            }
            else
            {
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), context.Window);
                Assert.NotNull(point);
                context.ClickPoint(point.Value);
                context.Flush();
            }
        }

        for (var i = 0; i < ShellViewModel.DecemberEighthEasterEggRequiredTaps - 1; i++)
        {
            ActivateOnce();
            Assert.Empty(context.ViewModel.Toasts.ActiveToasts);
            Assert.True(button.IsEffectivelyVisible);
        }

        ActivateOnce();
        var toast = Assert.Single(context.ViewModel.Toasts.ActiveToasts);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.AboutDecemberEighthEasterEgg], toast.Message);
        Assert.Equal(initialProductName, context.ViewModel.Shell.ProductName);
        var overlay = Assert.Single(context.All<MainWindowToastOverlay>());
        Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == toast.Message);

        var staticTitle = Assert.IsType<TextBlock>(Assert.Single(context.All<Control>(),
            c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible));
        Assert.Equal(initialProductName, staticTitle.Text);

        var credit = context.ViewModel.Shell.I18n[LocalizationKeys.DecemberEighthBackgroundCopyrightText];
        Assert.True(Assert.Single(context.All<TextBlock>(), b => b.Text == credit).IsEffectivelyVisible);

        context.ViewModel.Shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        context.Flush();
        Assert.Single(context.ViewModel.Toasts.ActiveToasts);
    }

    [AvaloniaFact]
    public void SettingsAbout_WhenDateCrossesDecemberEighth_DynamicallyTogglesInteractiveTitleAndCredit()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        using var context = OpenSettingsAboutOnDate(() => now);

        var credit = context.ViewModel.Shell.I18n[LocalizationKeys.DecemberEighthBackgroundCopyrightText];
        var creditRowName = context.ViewModel.Shell.I18n[LocalizationKeys.DecemberEighthBackgroundArtwork];
        var creditRow = Assert.Single(context.All<Button>(),
            b => b.Classes.Contains("about-legal-row") && AutomationProperties.GetName(b) == creditRowName);
        Assert.False(creditRow.IsEffectivelyVisible);
        Assert.Equal(credit, AutomationProperties.GetHelpText(creditRow));
        Assert.IsType<TextBlock>(Assert.Single(context.All<Control>(), c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible));

        now = new DateTime(2026, 12, 8, 0, 0, 1);
        context.ViewModel.RefreshDecemberEighthEasterEggDate();
        context.Flush();
        Assert.True(creditRow.IsEffectivelyVisible);
        Assert.True(Assert.Single(context.All<TextBlock>(), b => b.Text == credit).IsEffectivelyVisible);
        Assert.IsType<Button>(Assert.Single(context.All<Control>(), c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible));

        now = new DateTime(2026, 12, 9, 0, 0, 1);
        context.ViewModel.RefreshDecemberEighthEasterEggDate();
        context.Flush();
        Assert.False(creditRow.IsEffectivelyVisible);
        Assert.IsType<TextBlock>(Assert.Single(context.All<Control>(), c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible));
    }

    [AvaloniaTheory]
    [InlineData(2026, 7)]
    [InlineData(2026, 9)]
    [InlineData(2027, 9)]
    public void SettingsAbout_OutsideDecemberEighth_ProductNameIsPlainText(int year, int day)
    {
        using var context = OpenSettingsAboutOnDate(new DateTime(year, 12, day));
        var title = Assert.IsType<TextBlock>(Assert.Single(context.All<Control>(),
            c => c.Classes.Contains("about-product-name") && c.IsEffectivelyVisible));
        Assert.Equal(context.ViewModel.Shell.ProductName, title.Text);
        context.ViewModel.Shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        Assert.Empty(context.ViewModel.Toasts.ActiveToasts);
    }

    [AvaloniaTheory]
    [InlineData(2026, 7, false)]
    [InlineData(2026, 8, true)]
    [InlineData(2026, 9, false)]
    [InlineData(2026, 10, false)]
    [InlineData(2027, 8, true)]
    [InlineData(2027, 9, false)]
    public void SettingsAbout_DecemberEighthBackgroundCreditOnlyVisibleOnEggDay(int year, int day, bool expectedVisible)
    {
        using var context = OpenSettingsAboutOnDate(new DateTime(year, 12, day));
        var credit = context.ViewModel.Shell.I18n[LocalizationKeys.DecemberEighthBackgroundCopyrightText];
        var creditRowName = context.ViewModel.Shell.I18n[LocalizationKeys.DecemberEighthBackgroundArtwork];
        var creditRow = Assert.Single(context.All<Button>(),
            b => b.Classes.Contains("about-legal-row") && AutomationProperties.GetName(b) == creditRowName);
        Assert.Equal(expectedVisible, creditRow.IsEffectivelyVisible);
        Assert.Equal(credit, AutomationProperties.GetHelpText(creditRow));

        if (expectedVisible)
        {
            Assert.True(Assert.Single(context.All<TextBlock>(), b => b.Text == credit).IsEffectivelyVisible);
            var visibleRows = context.All<Button>()
                .Where(c => c.Classes.Contains("about-legal-row") && c.IsEffectivelyVisible).ToArray();
            Assert.Equal(4, visibleRows.Length);
            var accessibleNames = visibleRows.Select(AutomationProperties.GetName).ToArray();
            Assert.Equal(accessibleNames.Length, accessibleNames.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(creditRowName, accessibleNames[^1]);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingsAbout_WhenLanguageChanges_UpdatesCreditRowsAndKeepsLinksClickable(bool dark)
    {
        var variant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        using var theme = ThemeVariantSnapshot.Capture(variant);
        var openedUrls = new List<string?>();
        using var context = CreateContext(configure: services => services.AddSingleton(new PresentationEnvironment
        {
            GetLocalNow = static () => HeadlessTestHost.DefaultLocalNow,
            OpenExternalUrl = openedUrls.Add
        }));
        context.ViewModel.IsMotionReduced = true;
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#2E7DF6"), isDark: dark);
        OpenSettings(context, SettingsCategoryCodes.About);

        var section = context.Single<SettingsAboutSection>();
        Button[] CreditRows() => section.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("about-credit-row")).ToArray();

        var initialRows = CreditRows();
        Assert.Equal(8, initialRows.Length);
        var englishDescriptions = initialRows.Select(AutomationProperties.GetHelpText).ToArray();
        Assert.All(englishDescriptions, d => Assert.False(string.IsNullOrWhiteSpace(d)));

        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        context.Flush();

        var rows = CreditRows();
        Assert.Equal(["gytxtx", "MF-Dust", "Steve16234", "Avalonia", "CommunityToolkit.Mvvm", "Material.Icons.Avalonia",
                context.ViewModel.Shell.I18n[LocalizationKeys.AboutCreditBlueArchiveCafe],
                context.ViewModel.Shell.I18n[LocalizationKeys.AboutCreditAppIcon]],
            rows.Select(AutomationProperties.GetName));
        var expectedDescriptions = new[]
        {
            LocalizationKeys.AboutCreditGytxtx, LocalizationKeys.AboutCreditMfDust,
            LocalizationKeys.AboutCreditSteve16234,
            LocalizationKeys.AboutCreditAvalonia, LocalizationKeys.AboutCreditCommunityToolkit,
            LocalizationKeys.AboutCreditMaterialIcons, LocalizationKeys.AboutCreditBlueArchiveCafeDescription,
            LocalizationKeys.AboutCreditAppIconDescription
        }.Select(key => context.ViewModel.Shell.I18n[key]).ToArray();
        Assert.Equal(expectedDescriptions, rows.Select(AutomationProperties.GetHelpText));
        Assert.DoesNotContain(englishDescriptions, d => expectedDescriptions.Contains(d));

        var avatarBrush = context.Window.FindResource(variant, "Launcher.Color.SecondaryContainer");
        Assert.All(rows, row =>
            Assert.Equal(avatarBrush, Assert.Single(row.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("about-credit-avatar")).Background));
        Assert.Equal(6, section.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("about-credit-divider") && b.IsVisible));

        var secondRow = rows[1];
        secondRow.BringIntoView();
        context.Flush();
        var divider = Assert.Single(Assert.IsType<Grid>(secondRow.Parent).Children.OfType<Border>());
        var surface = Assert.Single(secondRow.GetVisualDescendants().OfType<Border>(), b => b.Name == "ButtonSurface");
        var surfaceOrigin = surface.TranslatePoint(default, context.Window)!.Value;
        var dividerOrigin = divider.TranslatePoint(default, context.Window)!.Value;
        Assert.Equal(surfaceOrigin.Y, dividerOrigin.Y);
        Assert.Equal(surfaceOrigin.X + divider.Margin.Left, dividerOrigin.X);
        Assert.Equal(surface.Bounds.Width - divider.Margin.Left - divider.Margin.Right, divider.Bounds.Width);

        var hoverPoint = secondRow.TranslatePoint(secondRow.Bounds.Center - secondRow.Bounds.Position, context.Window)!.Value;
        context.Window.MouseMove(hoverPoint);
        context.Flush();
        Assert.Equal(context.Window.FindResource(variant, "Launcher.Color.Button.Flat.Hover"), surface.Background);
        Assert.Equal(default, surface.BorderThickness);
        Assert.Equal(default, surface.CornerRadius);
        context.Window.MouseDown(hoverPoint, MouseButton.Left);
        context.Flush();
        Assert.Equal(context.Window.FindResource(variant, "Launcher.Color.Button.Flat.Pressed"), surface.Background);
        context.Window.MouseMove(new Point(20, 20));
        context.Window.MouseUp(new Point(20, 20), MouseButton.Left);

        var firstRow = rows[0];
        firstRow.BringIntoView();
        context.Flush();
        var borderThickness = firstRow.BorderThickness;
        Assert.True(firstRow.Focus(NavigationMethod.Tab));
        context.Flush();
        Assert.Equal(borderThickness, firstRow.BorderThickness);
        Assert.Equal(context.Window.FindResource(variant, "Launcher.Color.FocusRing"), firstRow.BorderBrush);

        foreach (var row in rows)
        {
            row.BringIntoView();
            context.Flush();
            var point = row.TranslatePoint(new Point(row.Bounds.Width * 0.75, row.Bounds.Height / 2), context.Window);
            Assert.NotNull(point);
            context.ClickPoint(point.Value);
        }

        Assert.Equal(
            [
                "https://github.com/gytxtx",
                "https://github.com/MF-Dust",
                "https://github.com/Steve16234",
                "https://github.com/AvaloniaUI/Avalonia",
                "https://github.com/CommunityToolkit/dotnet",
                "https://github.com/AvaloniaUtils/Material.Icons.Avalonia/",
                "https://bluearchive.cafe/",
                "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/commit/3401794c9b06956a09a6308dfaae21341b3814f5"
            ],
            openedUrls);
    }

    [AvaloniaFact]
    public void SettingsAbout_LegalRows_ExposeAccessibleTitlesAndDescriptions()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.About);

        var rows = context.All<Button>()
            .Where(c => c.Classes.Contains("about-legal-row") && c.IsEffectivelyVisible).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.UserAgreement], AutomationProperties.GetName(rows[0]));
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.PrivacyPolicy], AutomationProperties.GetName(rows[1]));
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.DefaultBackgroundArtwork], AutomationProperties.GetName(rows[2]));
        Assert.All(rows, row =>
        {
            Assert.True(row.Bounds.Height >= 48);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(row)));
        });
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(rows[2])));
        Assert.Single(rows[2].GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("caption"));
    }

    [AvaloniaFact]
    public async Task SettingsAbout_WhenLanguageChanges_ShowsLegalCopy()
    {
        using var themeVariant = ThemeVariantSnapshot.Capture(ThemeVariant.Dark);
        using var context = CreateContext();
        OpenSettings(context);
        context.ViewModel.Settings.Editor.Current.ThemeMode = ThemeModes.Dark;
        await context.ViewModel.Settings.SaveSettingsCommand.ExecuteAsync(null);

        foreach (var language in new[] { LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese })
        {
            context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.General;
            context.Flush();
            context.ViewModel.Settings.Editor.Current.Language = language;
            await context.ViewModel.Settings.SaveSettingsCommand.ExecuteAsync(null);
            context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.About;
            context.Flush();

            var rows = context.All<Button>()
                .Where(c => c.Classes.Contains("about-legal-row") && c.IsEffectivelyVisible).ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.UserAgreement], AutomationProperties.GetName(rows[0]));
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.PrivacyPolicy], AutomationProperties.GetName(rows[1]));
            Assert.True(rows[0].Bounds.Width > 0, $"Missing user agreement row for {language}.");
            Assert.True(rows[1].Bounds.Width > 0, $"Missing privacy policy row for {language}.");

            var artworkCaption = rows[2].GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("caption"));
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.DefaultBackgroundCopyrightText], artworkCaption.Text);
            Assert.True(artworkCaption.Bounds.Height > 0, $"Missing artwork caption layout for {language}.");

            var disclaimers = context.All<TextBlock>()
                .Where(t => t.Classes.Contains("about-disclaimer") && t.IsEffectivelyVisible).ToArray();
            Assert.Equal(2, disclaimers.Length);
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.AboutCopyrightText], disclaimers[0].Text);
            Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.AboutDisclaimerText], disclaimers[1].Text);
        }
    }

    [AvaloniaFact]
    public void SettingsWorkspace_WhenShown_AppliesWorkspaceStyle()
    {
        using var context = CreateContext();
        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.ShowAndFlush();
        Assert.Equal(new Thickness(0), context.ByClass<Grid>("settings-workspace").Margin);
    }

    [AvaloniaFact]
    public void SettingsWorkspace_HorizontalInsetsStayAligned()
    {
        using var context = CreateContext();
        OpenSettings(context);

        var overlay = context.Single<MainWindowSettingsOverlay>();
        var dialog = overlay.GetVisualDescendants().OfType<DialogSurface>().Single();
        var navigation = GetSettingsNavigation(context.Window);
        var selectedItem = navigation.ContainerFromIndex(navigation.SelectedIndex)
            ?? throw new InvalidOperationException("Selected settings item was not realized.");
        var content = overlay.GetVisualDescendants().OfType<Grid>().Single(c => c.Classes.Contains("settings-content"));
        var contentViewport = overlay.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Classes.Contains("dialog-scroll"));

        var dialogTopLeft = dialog.TranslatePoint(default, context.Window);
        var selectedItemTopLeft = selectedItem.TranslatePoint(default, context.Window);
        var contentTopLeft = content.TranslatePoint(default, context.Window);
        var contentViewportTopLeft = contentViewport.TranslatePoint(default, context.Window);
        Assert.NotNull(dialogTopLeft);
        Assert.NotNull(selectedItemTopLeft);
        Assert.NotNull(contentTopLeft);
        Assert.NotNull(contentViewportTopLeft);

        var dialogLeftInset = selectedItemTopLeft!.Value.X - dialogTopLeft!.Value.X;
        Assert.InRange(Math.Abs(dialogLeftInset - 16), 0, 1);
        Assert.InRange(Math.Abs((contentViewportTopLeft!.Value.X - contentTopLeft!.Value.X) - dialogLeftInset), 0, 1);
        Assert.InRange(Math.Abs(contentViewport.Padding.Right - dialogLeftInset), 0, 1);
    }

    [AvaloniaFact]
    public void SettingsTypography_WhenShown_AppliesNormalAndStrongWeights()
    {
        using var context = CreateContext();
        OpenSettings(context);

        var textBlocks = context.All<TextBlock>().ToArray();
        Assert.Equal(FontWeight.SemiBold, textBlocks.Single(c => c.Classes.Contains("dialog-title") && c.IsEffectivelyVisible).FontWeight);
        Assert.Equal(FontWeight.SemiBold, textBlocks.Single(c => c.Classes.Contains("category-title")).FontWeight);
        Assert.All(textBlocks.Where(c => c.Classes.Contains("group-title")), c => Assert.Equal(FontWeight.SemiBold, c.FontWeight));
        Assert.Equal(FontWeight.Normal, textBlocks.First(c => c.Classes.Contains("caption")).FontWeight);
        Assert.All(textBlocks.Where(c => c.IsEffectivelyVisible && c.Classes.Contains("section-title")
            && c.GetVisualAncestors().OfType<SettingRow>().Any()), c => Assert.Equal(FontWeight.Normal, c.FontWeight));

        var navigation = GetSettingsNavigation(context.Window);
        var selectedItem = navigation.ContainerFromIndex(navigation.SelectedIndex)
            ?? throw new InvalidOperationException("Selected settings item was not realized.");
        Assert.Equal(FontWeight.SemiBold,
            selectedItem.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("settings-navigation-item")).FontWeight);
    }

    [AvaloniaFact]
    public void LanguageFont_WhenLanguageChanges_UpdatesWindowAndInheritedText()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var visibleText = context.All<TextBlock>().First(c => c.IsEffectivelyVisible);

        Assert.Equal("Segoe UI", context.Window.FontFamily.Name);
        Assert.Equal("Segoe UI", visibleText.FontFamily.Name);

        foreach (var (lang, font) in new[] { (LauncherLanguages.TraditionalChinese, "Microsoft JhengHei UI"), (LauncherLanguages.Japanese, "Yu Gothic UI") })
        {
            context.ViewModel.Shell.ApplyLanguage(lang, hasSnapshot: false);
            context.Flush();
            Assert.Equal(font, context.Window.FontFamily.Name);
            Assert.Equal(font, visibleText.FontFamily.Name);
        }
    }

    [AvaloniaFact]
    public void SettingsWorkspace_WhenOpened_ShowsOnlyGeneralSection()
    {
        using var context = CreateContext();
        OpenSettings(context);
        Assert.Equal(SettingsCategoryCodes.General, context.ViewModel.Settings.SelectedCategory);
        AssertVisibleSettingsSection(context.Window, typeof(SettingsGeneralSection));
    }

    [AvaloniaFact]
    public void SettingsNavigation_WhenOpened_FocusesNavigationAndShowsSelectedState()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var navigation = GetSettingsNavigation(context.Window);
        Assert.Equal(SettingsCategoryCodes.General, context.ViewModel.Settings.SelectedCategory);
        Assert.True(navigation.IsKeyboardFocusWithin);
        AssertNavigationSelectionVisual(navigation, SettingsCategoryCodes.General);
    }

    [AvaloniaFact]
    public async Task SettingsNavigation_AfterSave_KeepsSelectedItemVisuallySelected()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var navigation = GetSettingsNavigation(context.Window);

        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        await context.ViewModel.Settings.SaveSettingsCommand.ExecuteAsync(null);
        context.Flush();

        Assert.False(navigation.IsKeyboardFocusWithin);
        AssertNavigationSelectionVisual(navigation, SettingsCategoryCodes.General);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveSettings_FromSettingsPage_ReportsSuccessInsteadOfThreadFailure(bool expireToastImmediately)
    {
        using var context = CreateContext(configure: services => services.AddSingleton(sp => new ToastHostViewModel(
            sp.GetRequiredService<ToastService>(),
            sp.GetRequiredService<LocalizationService>(),
            sp.GetRequiredService<ILauncherDiagnostics>(),
            async action => await Dispatcher.UIThread.InvokeAsync(action),
            (_, token) => expireToastImmediately ? Task.CompletedTask : Task.Delay(Timeout.InfiniteTimeSpan, token))));
        OpenSettings(context);
        var notifications = new List<ToastNotification>();
        context.Provider.GetRequiredService<ToastService>().ToastRaised += notifications.Add;

        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        await context.ViewModel.Settings.SaveSettingsCommand.ExecuteAsync(null);
        context.Flush();

        var toast = Assert.Single(notifications);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.Equal(expireToastImmediately, context.ViewModel.Toasts.ActiveToasts.Count == 0);
    }

    [AvaloniaFact]
    public void SettingsWorkspace_WhenEachExactCodeIsSelected_ShowsOnlyItsSection()
    {
        using var context = CreateContext();
        OpenSettings(context);
        foreach (var (code, sectionType) in SettingsSections)
        {
            context.ViewModel.Settings.SelectedCategory = code;
            context.Flush();
            Assert.Equal(code, context.ViewModel.Settings.SelectedCategory);
            AssertVisibleSettingsSection(context.Window, sectionType);
        }
    }

    [AvaloniaFact]
    public void SettingsNavigation_PreservesDraftDirtyStateWithoutSaving()
    {
        using var context = CreateContext();
        OpenSettings(context);
        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        Assert.True(context.ViewModel.Settings.IsSettingsDirty);

        context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.Appearance;
        context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.General;
        Assert.Equal(LauncherLanguages.Japanese, context.ViewModel.Settings.Editor.Current.Language);
        Assert.True(context.ViewModel.Settings.IsSettingsDirty);
    }

    [AvaloniaFact]
    public void SettingsCategory_IsSessionScopedAndNewViewModelDefaultsToGeneral()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.DownloadNetwork);
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        Assert.Equal(SettingsCategoryCodes.DownloadNetwork, context.ViewModel.Settings.SelectedCategory);

        using var newContext = CreateContext();
        Assert.Equal(SettingsCategoryCodes.General, newContext.ViewModel.Settings.SelectedCategory);
    }

    [AvaloniaFact]
    public void SettingRow_RendersAllFields_WithExplicitActionProperty()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.General);
        var rows = context.All<SettingRow>().ToArray();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            Assert.Equal(row.Title, Assert.IsType<TextBlock>(row.FindControl<TextBlock>("RowTitle")).Text);
            Assert.Equal(row.Description, Assert.IsType<TextBlock>(row.FindControl<TextBlock>("RowDescription")).Text);
            Assert.Equal(row.Action, Assert.IsType<ContentPresenter>(row.FindControl<ContentPresenter>("ActionPresenter")).Content);
        }
    }

    [AvaloniaTheory]
    [InlineData(1300, 754)]
    [InlineData(1024, 640)]
    public void SettingsAdvanced_AtSupportedWindowSizes_AlignsDedicatedLogActionRow(double width, double height)
    {
        using var context = CreateContext();
        context.SetSize(width, height);
        OpenSettings(context, SettingsCategoryCodes.Advanced);

        var rows = context.Single<SettingsAdvancedSection>().GetVisualDescendants().OfType<SettingRow>()
            .Where(r => r.IsEffectivelyVisible).ToArray();
        Assert.Equal(5, rows.Length);
        Assert.Single(context.Single<SettingsAdvancedSection>().GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains("settings-action-row") && b.Command == context.ViewModel.WindowChrome.OpenDataDirectoryCommand);
        var preferences = Assert.Single(rows, r => r.Title == context.ViewModel.Shell.I18n["preferencesTitle"]);
        var actions = preferences.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.Equal(2, actions.Length);
        Assert.Same(context.ViewModel.Tools.ImportPreferencesCommand, actions[0].Command);
        Assert.Same(context.ViewModel.Tools.ExportPreferencesCommand, actions[1].Command);

        var levelRow = Assert.Single(rows, r => r.GetVisualDescendants().OfType<ComboBox>().Any() && r.Title == context.ViewModel.Shell.I18n["logLevel"]);
        var levelControl = levelRow.GetVisualDescendants().OfType<ComboBox>().Single();
        var logRow = Assert.Single(rows, r => r.Title == context.ViewModel.Shell.I18n["logFiles"]);
        var logButtons = logRow.GetVisualDescendants().OfType<Button>().ToArray();
        Assert.Equal(2, logButtons.Length);

        var resetButton = rows.SelectMany(r => r.GetVisualDescendants().OfType<Button>()).Single(b => b.Classes.Contains("danger-action"));
        Assert.DoesNotContain("flat-action", resetButton.Classes);
        Assert.Equal(logButtons[0].Bounds.Height, resetButton.Bounds.Height);

        var levelRight = levelControl.TranslatePoint(default, context.Window)!.Value.X + levelControl.Bounds.Width;
        var logPresenter = Assert.IsType<ContentPresenter>(logRow.FindControl<ContentPresenter>("ActionPresenter"));
        var logPresenterRight = logPresenter.TranslatePoint(default, context.Window)!.Value.X + logPresenter.Bounds.Width;
        Assert.InRange(Math.Abs(levelRight - logPresenterRight), 0, 1);

        var description = Assert.IsType<TextBlock>(logRow.FindControl<TextBlock>("RowDescription"));
        Assert.True(description.TranslatePoint(default, context.Window)!.Value.X + description.Bounds.Width
            <= logButtons[0].TranslatePoint(default, context.Window)!.Value.X);

        AssertControlInsideWindow(levelControl, context.Window);
        Assert.All(logButtons, b => AssertControlInsideWindow(b, context.Window));
    }

    [AvaloniaFact]
    public void SettingsGame_WindowModeDraft_ShowsConditionalSizeControlsAndDiscardRestoresSavedValues()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Game);
        var settings = context.ViewModel.Settings;
        var section = context.Single<SettingsGameSection>();
        var modeSelect = section.GetVisualDescendants().OfType<ComboBox>()
            .Single(combo => ReferenceEquals(combo.ItemsSource, settings.Options.GameWindowMode));

        Assert.Equal(GameWindowModes.Default, settings.Editor.Current.GameWindowMode);
        Assert.Equal(GameWindowModes.Default, Assert.IsType<SettingOption>(modeSelect.SelectedItem).Code);
        Assert.Equal(OperatingSystem.IsWindows() ? 5 : 3, settings.Options.GameWindowMode.Count);

        modeSelect.SelectedItem = settings.Options.GameWindowMode.Single(o => o.Code == GameWindowModes.Windowed);
        context.Flush();
        Assert.Equal(GameWindowModes.Windowed, settings.Editor.Current.GameWindowMode);
        var sizeSourceSelect = section.GetVisualDescendants().OfType<ComboBox>()
            .Single(combo => ReferenceEquals(combo.ItemsSource, settings.Options.GameWindowSizeMode));
        var widthInput = section.GetVisualDescendants().OfType<TextBox>()
            .Single(input => AutomationProperties.GetName(input) == context.ViewModel.Shell.I18n[LocalizationKeys.GameWindowWidth]);
        var heightInput = section.GetVisualDescendants().OfType<TextBox>()
            .Single(input => AutomationProperties.GetName(input) == context.ViewModel.Shell.I18n[LocalizationKeys.GameWindowHeight]);
        Assert.True(sizeSourceSelect.IsEffectivelyVisible);
        Assert.True(widthInput.IsEffectivelyVisible);
        Assert.True(heightInput.IsEffectivelyVisible);
        Assert.Equal(("1280", "720"), (widthInput.Text, heightInput.Text));
        Assert.True(settings.IsSettingsDirty);

        sizeSourceSelect.SelectedItem = settings.Options.GameWindowSizeMode.Single(o => o.Code == GameWindowSizeModes.FollowLauncher);
        context.Flush();
        Assert.Equal(GameWindowSizeModes.FollowLauncher, settings.Editor.Current.GameWindowSizeMode);
        Assert.False(widthInput.IsEffectivelyVisible);
        Assert.False(heightInput.IsEffectivelyVisible);

        sizeSourceSelect.SelectedItem = settings.Options.GameWindowSizeMode.Single(o => o.Code == GameWindowSizeModes.Custom);
        context.Flush();
        Assert.True(widthInput.IsEffectivelyVisible);
        widthInput.Text = "1600";
        heightInput.Text = "900";
        context.Flush();
        Assert.Equal(("1600", "900"), (settings.Editor.Current.GameWindowWidth, settings.Editor.Current.GameWindowHeight));

        context.ViewModel.WindowChrome.DiscardSettingsChangesCommand.Execute(null);
        context.Flush();
        Assert.Equal(GameWindowModes.Default, settings.Editor.Current.GameWindowMode);
        Assert.Equal(GameWindowSizeModes.Custom, settings.Editor.Current.GameWindowSizeMode);
        Assert.Equal(("1280", "720"), (settings.Editor.Current.GameWindowWidth, settings.Editor.Current.GameWindowHeight));
        Assert.False(settings.IsSettingsDirty);
        Assert.False(sizeSourceSelect.IsEffectivelyVisible);
        Assert.False(widthInput.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task SettingsGame_InstalledProtonSelectionAndManualPathStaySynchronized()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Game);
        await context.ViewModel.Settings.GameRuntime.PendingStatusRefresh.WaitAsync(TimeSpan.FromSeconds(5));

        var settings = context.ViewModel.Settings;
        var build = new SettingOption { DisplayName = "GE-Proton", Code = "/tools/GE-Proton" };
        settings.GameRuntime.Builds = [build];
        context.Flush();

        var section = context.Single<SettingsGameSection>();
        var groups = Assert.IsType<StackPanel>(section.Content).Children.OfType<StackPanel>();
        var runtimeGroup = Assert.Single(groups, group => group.Children.OfType<TextBlock>()
            .Any(label => label.Text == context.ViewModel.Shell.I18n["settingsGroupGameRuntime"]));
        Assert.Equal(OperatingSystem.IsLinux(), runtimeGroup.IsVisible);
        // Exercise the Linux controls on Windows without adding a runtime override.
        runtimeGroup.IsVisible = true;
        context.Flush();
        var combo = Assert.Single(runtimeGroup.GetVisualDescendants().OfType<ComboBox>(), c => ReferenceEquals(c.ItemsSource, settings.GameRuntime.Builds));
        Assert.True(combo.IsEffectivelyVisible);
        var pathInput = Assert.Single(section.GetVisualDescendants().OfType<TextBox>(),
            c => AutomationProperties.GetName(c) == context.ViewModel.Shell.I18n["gameRuntimeProtonPath"]);

        Assert.Null(combo.SelectedItem);
        combo.SelectedItem = build;
        context.Flush();
        Assert.Equal(build.Code, pathInput.Text);
        Assert.Equal(build.Code, settings.Editor.Current.GameRuntime.ProtonPath);

        pathInput.Text = "/custom/proton";
        context.Flush();
        Assert.Null(combo.SelectedItem);
        Assert.Equal("/custom/proton", settings.Editor.Current.GameRuntime.ProtonPath);

        pathInput.Text = string.Empty;
        context.Flush();
        Assert.Null(combo.SelectedItem);
        Assert.True(string.IsNullOrEmpty(settings.Editor.Current.GameRuntime.ProtonPath));
    }

    [AvaloniaFact]
    public void SettingsGame_DangerAction_MatchesSiblingFlatActionHeight()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Game);

        var managementRow = context.Single<SettingsGameSection>().GetVisualDescendants().OfType<SettingRow>()
            .Single(r => r.GetVisualDescendants().OfType<Button>().Any(b => b.Command == context.ViewModel.Operations.RequestUninstallCommand));
        var buttons = managementRow.GetVisualDescendants().OfType<Button>().ToArray();
        var repairButton = Assert.Single(buttons, b => ReferenceEquals(b.Command, context.ViewModel.Operations.RequestRepairCommand));
        var uninstallButton = Assert.Single(buttons, b => b.Classes.Contains("danger-action"));

        Assert.DoesNotContain("flat-action", uninstallButton.Classes);
        Assert.Equal(repairButton.Bounds.Height, uninstallButton.Bounds.Height);
    }

    [AvaloniaFact]
    public void SettingsSaving_DisablesNavigationButKeepsFooterVisible()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var navigation = GetSettingsNavigation(context.Window);
        var footer = context.Single<MainWindowSettingsOverlay>().GetVisualDescendants().OfType<Border>()
            .Single(c => c.Classes.Contains("settings-content-actions"));

        context.ViewModel.Settings.IsSaving = true;
        context.Flush();
        Assert.False(navigation.IsEnabled);
        Assert.True(footer.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void SettingsAppearance_WhenCustomBackgroundOptionsOverflow_ShowsScrollableContent()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        context.ViewModel.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.Wallpaper;
        context.ViewModel.Settings.Editor.Current.BackgroundSource = BackgroundSources.Custom;
        context.ViewModel.Settings.Editor.Current.BackgroundFit = BackgroundFits.Uniform;
        context.Flush();

        var scrollViewer = context.ByClass<ScrollViewer>("dialog-scroll");
        Assert.True(scrollViewer.Extent.Height > scrollViewer.Viewport.Height);

        var verticalScrollBar = scrollViewer.GetVisualDescendants().OfType<ScrollBar>().Single(c => c.Orientation == Orientation.Vertical);
        Assert.True(verticalScrollBar.IsEffectivelyVisible);

        var dialog = context.Single<MainWindowSettingsOverlay>().GetVisualDescendants().OfType<DialogSurface>().Single();
        var dialogRight = dialog.TranslatePoint(default, context.Window)!.Value.X + dialog.Bounds.Width;
        var scrollBarRight = verticalScrollBar.TranslatePoint(default, context.Window)!.Value.X + verticalScrollBar.Bounds.Width;
        Assert.InRange(Math.Abs(dialogRight - scrollBarRight), 0, 1);
    }

    [AvaloniaFact]
    public void SettingsOverlay_AtMinimumWindowSize_KeepsDialogAndFooterVisible()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        OpenSettings(context);

        var dialog = context.Single<MainWindowSettingsOverlay>().GetVisualDescendants().OfType<DialogSurface>().Single();
        var footer = dialog.GetVisualDescendants().OfType<Border>().Single(c => c.Classes.Contains("settings-content-actions"));
        var footerTopLeft = footer.TranslatePoint(default, dialog);

        Assert.True(dialog.Bounds.Width <= context.Window.ClientSize.Width - 48);
        Assert.True(dialog.Bounds.Height <= context.Window.ClientSize.Height - 48);
        Assert.True(dialog.Bounds.Height > 0);
        Assert.True(footer.IsEffectivelyVisible);
        Assert.NotNull(footerTopLeft);
        Assert.True(footerTopLeft.Value.Y + footer.Bounds.Height <= dialog.Bounds.Height);
    }

    [AvaloniaFact]
    public void SettingsFooterActions_AlignWithContentHeaderRightEdge()
    {
        using var context = CreateContext();
        OpenSettings(context);

        var headerClose = context.ByClass<Button>("content-header-action");
        var cancel = context.All<Button>().Single(button =>
            button.Classes.Contains("dialog-action")
            && button.Command == context.ViewModel.WindowChrome.ToggleSettingsCommand);
        var headerRight = headerClose.TranslatePoint(default, context.Window)!.Value.X + headerClose.Bounds.Width;
        var cancelRight = cancel.TranslatePoint(default, context.Window)!.Value.X + cancel.Bounds.Width;
        Assert.InRange(Math.Abs(headerRight - cancelRight), 0, 1);
    }

    [AvaloniaFact]
    public void SettingsControls_UseMinimumAccessibleInteractionHeight()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var controls = context.All<ComboBox>().Where(c => c.Classes.Contains("setting-control")).ToArray();
        Assert.NotEmpty(controls);
        Assert.All(controls, c => Assert.True(c.Bounds.Height >= 36));
    }

    [AvaloniaFact]
    public void SettingsNavigation_WhenFocused_UsesDownAndUpToChangeSelection()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var navigation = GetSettingsNavigation(context.Window);
        context.Window.Activate();
        navigation.Focus(NavigationMethod.Tab);
        context.Flush();
        Assert.True(navigation.IsKeyboardFocusWithin);

        context.PressKey(Key.Down, PhysicalKey.ArrowDown);
        Assert.Equal(SettingsCategoryCodes.Game, context.ViewModel.Settings.SelectedCategory);
        AssertVisibleSettingsSection(context.Window, typeof(SettingsGameSection));

        context.PressKey(Key.Up, PhysicalKey.ArrowUp);
        Assert.Equal(SettingsCategoryCodes.General, context.ViewModel.Settings.SelectedCategory);
        AssertVisibleSettingsSection(context.Window, typeof(SettingsGeneralSection));
    }

    [AvaloniaFact]
    public void SettingsContent_ShowsLocalizedTitleWithoutRedundantSubtitle()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var title = context.ByClass<TextBlock>("category-title");
        Assert.DoesNotContain(context.All<TextBlock>(), c => c.Classes.Contains("category-subtitle"));

        foreach (var code in new[] { SettingsCategoryCodes.General, SettingsCategoryCodes.Appearance })
        {
            context.ViewModel.Settings.SelectedCategory = code;
            context.Flush();
            Assert.Equal(context.ViewModel.Settings.Options.SettingsCategories.Single(o => o.Code == code).DisplayName, title.Text);
            Assert.Equal(title.Text, AutomationProperties.GetName(title));
        }
    }

    [AvaloniaFact]
    public void SettingsNavigation_WhenTabIsPressed_FocusesCurrentContent()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var navigation = GetSettingsNavigation(context.Window);
        _ = context.Single<SettingsGeneralSection>();
        context.Window.Activate();
        navigation.Focus(NavigationMethod.Tab);
        context.Flush();
        Assert.True(navigation.IsKeyboardFocusWithin);

        context.PressKey(Key.Tab, PhysicalKey.Tab);
        Assert.True(context.ByClass<Button>("content-header-action").IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void SettingsContent_WhenScrolledToEnd_KeepsCloseButtonInsideDialog()
    {
        using var context = CreateContext();
        OpenSettings(context);
        var closeButton = context.ByClass<Button>("content-header-action");
        var contentScroll = context.ByClass<ScrollViewer>("settings-content-scroll");
        var maxScrollOffset = 0d;
        foreach (var option in context.ViewModel.Settings.Options.SettingsCategories)
        {
            context.ViewModel.Settings.SelectedCategory = option.Code;
            context.Flush();
            maxScrollOffset = Math.Max(maxScrollOffset, Math.Max(0, contentScroll.Extent.Height - contentScroll.Viewport.Height));
        }

        Assert.True(maxScrollOffset > 0);
        contentScroll.Offset = new Vector(contentScroll.Offset.X, maxScrollOffset);
        context.Flush();

        var closeTransform = closeButton.TransformToVisual(context.Window);
        Assert.NotNull(closeTransform);
        Assert.True(closeButton.IsEffectivelyVisible);
        Assert.True(closeTransform.Value.Transform(closeButton.Bounds.TopLeft).Y >= 0);
        Assert.True(closeTransform.Value.Transform(closeButton.Bounds.BottomRight).Y <= context.Window.Bounds.Height);
    }

    [AvaloniaFact]
    public void SettingsFooter_BindsTransactionalSaveAndCancelCommands()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        context.Flush();

        var footerButtons = context.All<Button>()
            .Where(c => c.Classes.Contains("dialog-action")
                && (ReferenceEquals(c.Command, context.ViewModel.Settings.SaveSettingsCommand)
                    || ReferenceEquals(c.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand)))
            .ToArray();
        Assert.Equal(2, footerButtons.Length);
        var save = footerButtons.Single(b => ReferenceEquals(b.Command, context.ViewModel.Settings.SaveSettingsCommand));
        var cancel = footerButtons.Single(b => ReferenceEquals(b.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand));

        Assert.True(save.IsEnabled);
        cancel.Command!.Execute(cancel.CommandParameter);
        context.Flush();
        Assert.True(context.ViewModel.WindowChrome.IsSettingsVisible);
        Assert.True(context.ViewModel.Settings.IsUnsavedChangesVisible);
    }

    [AvaloniaFact]
    public void SettingsOverlay_WhenOpenedWithoutChanges_RemainsClean()
    {
        using var context = CreateContext();
        context.Window.Show();
        var changedProperties = new List<string>();
        context.ViewModel.Settings.Editor.CurrentPropertyChanged += (_, args) => changedProperties.Add(args.PropertyName ?? "<null>");

        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.Flush();

        Assert.True(context.ViewModel.WindowChrome.IsSettingsVisible);
        Assert.False(context.ViewModel.Settings.IsSettingsDirty, string.Join(", ", changedProperties));
    }

    [AvaloniaFact]
    public void GeneralSegments_SelectingAValueUpdatesTheDraftAndMarksSettingsDirty()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.General);
        var settings = context.ViewModel.Settings;
        var baseline = settings.Editor.GetSavedSnapshot();
        baseline.CloseBehavior = CloseBehaviors.Minimize;
        baseline.StatusDetailMode = StatusDetailModes.Compact;
        baseline.UpdateChannel = UpdateChannels.Stable;
        settings.Editor.ApplySnapshot(baseline);
        context.Flush();
        var section = context.Single<SettingsGeneralSection>();

        RadioButton SegmentByKey(string groupId, LocalizationKeys key)
        {
            var segments = SegmentOptions(section, groupId);
            Assert.Equal(2, segments.Length);
            return Assert.Single(segments, s => AutomationProperties.GetName(s) == context.ViewModel.Shell.I18n[key]);
        }

        Assert.True(SegmentByKey("SettingsCloseBehavior", LocalizationKeys.CloseBehaviorMinimize).IsChecked);
        Assert.False(settings.IsSettingsDirty);

        SegmentByKey("SettingsCloseBehavior", LocalizationKeys.CloseBehaviorExit).IsChecked = true;
        SegmentByKey("SettingsStatusDetailMode", LocalizationKeys.StatusDetailModeHidden).IsChecked = true;
        SegmentByKey("SettingsUpdateChannel", LocalizationKeys.LauncherUpdateChannelBeta).IsChecked = true;
        context.Flush();

        Assert.Equal(CloseBehaviors.Exit, settings.Editor.Current.CloseBehavior);
        Assert.Equal(StatusDetailModes.Hidden, settings.Editor.Current.StatusDetailMode);
        Assert.Equal(UpdateChannels.Beta, settings.Editor.Current.UpdateChannel);
        Assert.True(settings.IsSettingsDirty);
    }

    [AvaloniaFact]
    public void DownloadSegments_SelectingAValueUpdatesTheDraftAndMarksSettingsDirty()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.DownloadNetwork);
        var settings = context.ViewModel.Settings;
        var section = context.Single<SettingsDownloadNetworkSection>();

        var initial = settings.Editor.Current.PatchUrlGroup;
        var target = initial == PatchUrlGroups.Cafe ? PatchUrlGroups.Official : PatchUrlGroups.Cafe;
        var initialName = initial == PatchUrlGroups.Cafe ? LocalizationKeys.DownloadSourceCafe : LocalizationKeys.DownloadSourceOfficial;
        var targetName = target == PatchUrlGroups.Cafe ? LocalizationKeys.DownloadSourceCafe : LocalizationKeys.DownloadSourceOfficial;

        var segments = SegmentOptions(section, "SettingsDownloadSource");
        Assert.Equal(2, segments.Length);
        Assert.True(Assert.Single(segments, s => AutomationProperties.GetName(s) == context.ViewModel.Shell.I18n[initialName]).IsChecked);
        Assert.False(settings.IsSettingsDirty);

        Assert.Single(segments, s => AutomationProperties.GetName(s) == context.ViewModel.Shell.I18n[targetName]).IsChecked = true;
        context.Flush();
        Assert.Equal(target, settings.Editor.Current.PatchUrlGroup);
        Assert.True(settings.IsSettingsDirty);
    }

    private static ListBox GetSettingsNavigation(MainWindow window) =>
        window.GetVisualDescendants().OfType<ListBox>().Single(c => AutomationProperties.GetAutomationId(c) == "SettingsNavigation");

    private static IReadOnlyList<ListBoxItem> GetNavigationItems(ListBox navigation) =>
        navigation.GetVisualDescendants().OfType<ListBoxItem>().ToArray();

    private static void AssertNavigationSelectionVisual(ListBox navigation, string expectedCode)
    {
        var selectedItem = GetNavigationItems(navigation).Single(item => item.IsSelected);
        var presenter = selectedItem.GetVisualDescendants().OfType<ContentPresenter>().Single();

        Assert.Equal(expectedCode, ((SettingOption)selectedItem.DataContext!).Code);
        Assert.Equal(new Thickness(0), selectedItem.BorderThickness);
        var secondaryContainer = Assert.IsType<SolidColorBrush>(Application.Current!.Resources["Launcher.Color.SecondaryContainer"]).Color;
        var onSecondaryContainer = Assert.IsType<SolidColorBrush>(Application.Current!.Resources["Launcher.Color.OnSecondaryContainer"]).Color;
        Assert.Equal(secondaryContainer, Assert.IsType<SolidColorBrush>(selectedItem.Background).Color);
        Assert.Equal(secondaryContainer, Assert.IsType<SolidColorBrush>(presenter.Background).Color);
        Assert.Equal(onSecondaryContainer, Assert.IsType<SolidColorBrush>(selectedItem.Foreground).Color);
    }

    private static void AssertVisibleSettingsSection(MainWindow window, Type expectedType)
    {
        var sections = window.GetVisualDescendants()
            .Where(c => SettingsSections.Any(s => s.SectionType == c.GetType())).ToArray();
        Assert.Equal(SettingsSections.Length, sections.Length);
        Assert.Single(sections, c => c.GetType() == expectedType && c.IsEffectivelyVisible);
        Assert.All(sections.Where(c => c.GetType() != expectedType), c => Assert.False(c.IsEffectivelyVisible));
    }
}
