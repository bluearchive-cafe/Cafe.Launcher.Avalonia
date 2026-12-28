using Avalonia.Controls.Presenters;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Features.SetupWizard;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void Visual_SettingsHeader_TitlesAndCloseButtonShareVerticalCenter(string language)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        OpenSettings(context);
        Assert.Equal(new Size(1024, 640), context.Window.ClientSize);

        var overlay = context.Single<MainWindowSettingsOverlay>();
        var navigation = overlay.FindControl<ListBox>("SettingsNavigation")!;
        var settingsTitle = context.ByClass<Border>("settings-navigation-header").GetVisualDescendants().OfType<TextBlock>()
            .Single(c => c.Classes.Contains("dialog-title"));
        var categoryTitle = context.ByClass<TextBlock>("category-title");
        var close = context.ByClass<Button>("content-header-action");
        var (settingsTitleSize, categoryTitleSize) = (settingsTitle.FontSize, categoryTitle.FontSize);
        var settings = context.ViewModel.Settings;

        foreach (var scale in new[] { 1d, 1.5d, 2d })
        {
            using var typography = scale == 1d ? null : new TypographyScaleSnapshot(context.Window, scale);
            foreach (var (category, _) in SettingsSections)
            {
                settings.SelectedCategory = category;
                if (category == SettingsCategoryCodes.Appearance) settings.Appearance.IsAdvancedColorExpanded = true;
                context.Flush();
                var selected = Assert.IsType<SettingOption>(navigation.SelectedItem);
                Assert.Equal(category, selected.Code);
                Assert.Equal(selected.DisplayName, categoryTitle.Text);
                Assert.Equal(settingsTitleSize * scale, settingsTitle.FontSize);
                Assert.Equal(categoryTitleSize * scale, categoryTitle.FontSize);

                var sY = CenterY(settingsTitle, context.Window);
                var cY = CenterY(categoryTitle, context.Window);
                var xY = CenterY(close, context.Window);
                var geometry = $"{language}, {scale}, {category}: settings={sY}, category={cY}, close={xY}";
                Assert.True(Math.Abs(sY - cY) <= 1, geometry);
                Assert.True(Math.Abs(cY - xY) <= 1, geometry);
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(1d)]
    [InlineData(1.5d)]
    public void Visual_SettingRow_WithoutDescription_CentersTitleAndActionWithVerticalInsets(double scale)
    {
        using var context = CreateContext();
        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        OpenSettings(context);
        using var typography = new TypographyScaleSnapshot(context.Window, scale);
        context.Flush();

        var rows = context.All<SettingRow>()
            .Where(r => r.IsEffectivelyVisible && string.IsNullOrEmpty(r.Description) && r.FindControl<TextBlock>("RowHint") is not { IsVisible: true })
            .ToArray();
        Assert.Equal(4, rows.Length);
        foreach (var row in rows)
        {
            var title = row.FindControl<TextBlock>("RowTitle")!;
            var layout = row.FindControl<Grid>("RowLayout")!;
            var action = Assert.IsAssignableFrom<Control>(row.Action);
            var titlePos = title.TranslatePoint(default, row)!.Value;
            var actionPos = action.TranslatePoint(default, row)!.Value;
            var center = row.Bounds.Height / 2;
            var geometry = $"{row.Title}: row={row.Bounds.Height}, firstRow={layout.RowDefinitions[0].ActualHeight}, titleY={titlePos.Y}, titleHeight={title.Bounds.Height}, actionY={actionPos.Y}, actionHeight={action.Bounds.Height}";
            Assert.True(Math.Abs(titlePos.Y + title.Bounds.Height / 2 - center) <= 1, geometry);
            Assert.True(Math.Abs(actionPos.Y + action.Bounds.Height / 2 - center) <= 1, geometry);
            Assert.True(actionPos.Y >= 6 && row.Bounds.Height - actionPos.Y - action.Bounds.Height >= 6, geometry);
        }
    }

    [AvaloniaFact]
    public async Task Visual_DecorativeBordersAndDividers_SnapToDevicePixels()
    {
        using var context = CreateContext();
        PrepareGoldenWindow(context);
        var window = context.Window;
        window.Width = 1301;
        double[] scales = [1, 1.25, 1.5, 1.75, 2];
        var topEdge = new Thickness(0, 1, 0, 0);

        OpenSettings(context);
        foreach (var (category, _) in SettingsSections)
        {
            context.ViewModel.Settings.SelectedCategory = category;
            AssertAtEachScale(s => AssertBorders(s, "settings-row-divider", topEdge));
        }

        context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.About;
        AssertAtEachScale(s => { AssertBorders(s, "about-link-divider", topEdge); AssertBorders(s, "about-credit-divider", topEdge); });
        context.ByName<Expander>("AboutBuildExpander").IsExpanded = true;
        AssertAtEachScale(s => { AssertBorders(s, "settings-card-divider", topEdge); AssertBorders(s, "settings-row-divider", topEdge); });
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);

        context.ViewModel.ResourcePanel.IsResourcePanelVisible = true;
        AssertAtEachScale(s =>
        {
            AssertBorders(s, "dialog-card", new Thickness(1));
            AssertBorders(s, "uid-section-divider", topEdge);
            AssertBorders(s, "resource-row-divider", topEdge);
            AssertBorders(s, "PART_FooterBand", topEdge);
        });
        context.ViewModel.ResourcePanel.IsResourcePanelVisible = false;

        context.ViewModel.Operations.Uninstall.Open(UninstallSnapshot());
        AssertAtEachScale(s => { AssertBorders(s, "uninstall-divider"); AssertBorders(s, "PART_FooterBand", topEdge); });
        context.ViewModel.Operations.Uninstall.CloseCommand.Execute(null);

        context.ViewModel.Dialogs.ShowSetupWizard();
        var wizard = context.ViewModel.Dialogs.SetupWizard;
        AssertAtEachScale(s => Assert.Equal(6, AssertBorders(s, "wizard-divider")));
        wizard.NextCommand.Execute(null);
        wizard.NextCommand.Execute(null);
        AssertAtEachScale(s => Assert.Equal(3, AssertBorders(s, "wizard-divider")));
        AcceptAgreement(wizard);
        wizard.NextCommand.Execute(null);
        wizard.GamePath = Path.Combine(context.Directory.Path, "available-installation");
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        for (var i = 0; i < 3; i++) wizard.NextCommand.Execute(null);
        Assert.True(wizard.IsLastStep);
        var summaryDividerCount = 2 + wizard.SummaryItems.Count(item => item.HasDivider);
        AssertAtEachScale(s => Assert.Equal(summaryDividerCount, AssertBorders(s, "wizard-divider")));

        void AssertAtEachScale(Action<double> assertLayout)
        {
            foreach (var scale in scales)
            {
                if (window.RenderScaling != scale) { window.Hide(); window.SetRenderScaling(scale); window.Show(); }
                else context.Flush();
                Assert.Equal(scale, window.RenderScaling);
                assertLayout(scale);
            }
            Array.Reverse(scales);
        }

        int AssertBorders(double scale, string name, Thickness? thickness = null)
        {
            var borders = context.All<Border>().Where(b => b.IsEffectivelyVisible && (b.Name == name || b.Classes.Contains(name))).ToArray();
            Assert.NotEmpty(borders);
            foreach (var border in borders)
            {
                Assert.True(border.UseLayoutRounding, name);
                if (thickness is { } expected) Assert.Equal(expected, border.BorderThickness);
                else Assert.Equal(1d, border.Height);

                var origin = border.TranslatePoint(default, window)!.Value;
                foreach (var edge in new[] { origin.X, origin.Y, origin.X + border.Bounds.Width, origin.Y + border.Bounds.Height })
                {
                    var pixel = edge * scale;
                    Assert.True(Math.Abs(pixel - Math.Round(pixel)) < 1e-6, $"{name}: edge {pixel} px at {scale:P0}");
                }
            }
            return borders.Length;
        }
    }

    [AvaloniaFact]
    public void Visual_SettingRow_EmptyDescriptionDoesNotReserveALine()
    {
        using var context = CreateContext();
        var row = new SettingRow { Title = "Language" };
        context.Window.Content = row;
        context.ShowAndFlush();

        var description = row.FindControl<TextBlock>("RowDescription")!;
        Assert.False(description.IsVisible);
        row.Description = "Explains a choice";
        context.Flush();
        Assert.True(description.IsVisible);
        row.Description = string.Empty;
        context.Flush();
        Assert.False(description.IsVisible);
    }

    [AvaloniaFact]
    public void Visual_SettingRow_HintShowsByDefaultAndCollapsesWhenEmptyOrGated()
    {
        using var context = CreateContext();
        var row = new SettingRow { Title = "Neutral strategy", Hint = "Seed follows the selected strategy." };
        context.Window.Content = row;
        context.ShowAndFlush();

        var hint = row.FindControl<TextBlock>("RowHint")!;
        Assert.True(hint.IsVisible);
        row.IsHintVisible = false;
        context.Flush();
        Assert.False(hint.IsVisible);
        row.IsHintVisible = true;
        row.Hint = string.Empty;
        context.Flush();
        Assert.False(hint.IsVisible);
    }

    [AvaloniaFact]
    public void Visual_SettingRow_NarrowThenWide_ReflowsWithoutChangingSelection()
    {
        using var context = CreateContext();
        var select = new ComboBox { ItemsSource = new[] { "System", "Light", "Dark" }, SelectedIndex = 2, Classes = { "setting-control" } };
        var row = new SettingRow { Title = "Theme", Description = "A longer description that must remain readable", Action = select, Width = 360 };
        context.Window.Content = row;
        context.ShowAndFlush();

        var action = row.FindControl<ContentPresenter>("ActionPresenter")!;
        var title = row.FindControl<TextBlock>("RowTitle")!;
        Assert.Equal(1, Grid.GetRow(action));
        Assert.True(action.Bounds.Y >= title.Bounds.Bottom);
        Assert.True(action.Bounds.Right <= row.Bounds.Width);

        row.Width = 700;
        context.Flush();
        Assert.Equal(0, Grid.GetRow(action));
        Assert.Equal(1, Grid.GetColumn(action));
        Assert.Equal(2, select.SelectedIndex);
    }

    public static TheoryData<string, double, bool> StackedSettingRowCases
    {
        get
        {
            var cases = new TheoryData<string, double, bool>();
            foreach (var copyState in new[] { "title", "description", "hint" })
                foreach (var scale in new[] { 1d, 1.5d })
                {
                    cases.Add(copyState, scale, false);
                    cases.Add(copyState, scale, true);
                }
            return cases;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(StackedSettingRowCases))]
    public void Visual_SettingRow_StackedActionKeepsBottomInsetAcrossReflow(string copyState, double scale, bool groupedAction)
    {
        using var context = CreateContext();
        var select = new ComboBox { ItemsSource = new[] { "System", "Light", "Dark" }, SelectedIndex = 2, Classes = { "setting-control" } };
        var button = new Button { Content = "Choose Image", Classes = { "flat-action" } };
        Control action = groupedAction
            ? new WrapPanel { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Children = { button, new Button { Content = "Choose Folder", Classes = { "flat-action" } } } }
            : select;
        var row = new SettingRow
        {
            Width = 700, Title = "Theme",
            Description = copyState == "title" ? null : "Choose how the launcher looks. This explanation must remain readable when the row becomes narrow.",
            Hint = "This additional hint appears for the selected option and must also wrap without clipping.",
            IsHintVisible = copyState == "hint", Action = action
        };
        var nextRow = new SettingRow { Title = "Next setting" };
        context.Window.Content = new StackPanel { Children = { row, nextRow } };
        context.ShowAndFlush();
        using var typography = new TypographyScaleSnapshot(context.Window, scale);
        context.Flush();

        var presenter = row.FindControl<ContentPresenter>("ActionPresenter")!;
        var copy = row.FindControl<TextBlock>("RowTitle")!.GetVisualAncestors().OfType<StackPanel>().First();
        var divider = nextRow.FindControl<Border>("TopDivider")!;
        Control focusTarget = groupedAction ? button : select;
        Assert.True(focusTarget.Focus(NavigationMethod.Tab));
        context.Flush();
        var horizontalHeight = row.Bounds.Height;

        foreach (var width in new[] { 360, 700, 360 })
        {
            row.Width = width;
            context.Flush();
            Assert.Same(action, presenter.Content);
            Assert.True(focusTarget.IsFocused);
            if (!groupedAction) Assert.Equal(2, select.SelectedIndex);
            var actionPosition = action.TranslatePoint(default, row)!.Value;
            if (width == 700)
            {
                Assert.Equal(0, Grid.GetRow(presenter));
                Assert.Equal(horizontalHeight, row.Bounds.Height);
                Assert.InRange(Math.Abs(actionPosition.Y + action.Bounds.Height / 2 - row.Bounds.Height / 2), 0, 1);
                continue;
            }

            Assert.Equal(1, Grid.GetRow(presenter));
            var actionBottom = action.GetVisualDescendants().Prepend(action).OfType<Control>()
                .Where(c => c.IsEffectivelyVisible && c is Button or ComboBox)
                .Max(c => c.TranslatePoint(default, row)!.Value.Y + c.Bounds.Height);
            var expectedInset = copy.Margin.Bottom;
            Assert.True(expectedInset > 0);
            Assert.InRange(row.Bounds.Height - actionBottom, expectedInset - 1, expectedInset + 1);
            Assert.InRange(divider.TranslatePoint(default, row)!.Value.Y - actionBottom, expectedInset - 1, expectedInset + 1);
        }
    }

    [AvaloniaFact]
    public void Visual_SettingRowAndActionRow_KeepAlignmentPaddingAndTypography()
    {
        using var context = CreateContext();
        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        OpenSettings(context);
        context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.Advanced;
        context.Flush();

        var section = context.Single<SettingsAdvancedSection>();
        var dataDirectoryRow = section.GetVisualDescendants().OfType<SettingActionRow>().Single();
        var preferencesRow = section.GetVisualDescendants().OfType<SettingRow>()
            .Single(r => r.Title == context.ViewModel.Shell.I18n[LocalizationKeys.PreferencesTitle]);
        var card = dataDirectoryRow.GetVisualAncestors().OfType<Border>()
            .First(b => b.Classes.Contains("settings-section-card"));

        // SettingActionRow 与 SettingRow 在卡片内保持相同 16 DIP 左内缩，不受 2 DIP 焦点环影响。
        var actionIcon = dataDirectoryRow.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>()
            .Single(icon => icon.Classes.Contains("settings-action-row-icon"));
        var preferencesTitle = preferencesRow.FindControl<TextBlock>("RowTitle")!;
        var iconLeft = actionIcon.TranslatePoint(default, card)!.Value.X;
        var rowTitleLeft = preferencesTitle.TranslatePoint(default, card)!.Value.X;
        Assert.InRange(Math.Abs(iconLeft - rowTitleLeft), 0, 0.5);
        Assert.InRange(iconLeft, 15.5, 16.5);

        // SettingActionRow 标题字号与字重与 SettingRow 保持一致。
        var actionTitle = dataDirectoryRow.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Classes.Contains("settings-action-row-title"));
        Assert.Equal(preferencesTitle.FontSize, actionTitle.FontSize);
        Assert.Equal(FontWeight.Normal, actionTitle.FontWeight);

        // 未显式声明 VerticalAlignment 的操作容器（如导入/导出 WrapPanel）在 SettingRow 内垂直居中。
        var preferencesPresenter = preferencesRow.FindControl<ContentPresenter>("ActionPresenter")!;
        var presenterCenterY = preferencesPresenter.TranslatePoint(default, preferencesRow)!.Value.Y + preferencesPresenter.Bounds.Height / 2;
        Assert.InRange(Math.Abs(presenterCenterY - preferencesRow.Bounds.Height / 2), 0, 1);

        // 换行阈值扣除 SettingRow 的左右 Padding，避免卡片内文案被额外挤窄 32 DIP。
        var probeAction = new Border { Width = 220, Height = 36 };
        var paddedRow = new SettingRow
        {
            Title = "Probe",
            Padding = new Thickness(16, 0),
            Action = probeAction,
            Width = 220 + 12 + 220 + 16 // outer width fits without padding, but inner width (436) < 452
        };
        context.Window.Content = paddedRow;
        context.Flush();
        Assert.Equal(1, Grid.GetRow(paddedRow.FindControl<ContentPresenter>("ActionPresenter")!));
    }

    public static TheoryData<string, bool> VisualSettingsCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            foreach (var lang in new[] { LauncherLanguages.English, LauncherLanguages.SimplifiedChinese, LauncherLanguages.TraditionalChinese, LauncherLanguages.Japanese })
            {
                cases.Add(lang, false);
                cases.Add(lang, true);
            }
            return cases;
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(VisualSettingsCases))]
    public void Visual_Settings_AllCategoriesKeepCopyAndActionsSeparate(string language, bool isDark)
    {
        var theme = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        using var variant = ThemeVariantSnapshot.Capture(theme);
        using var context = CreateContext();
        var sizes = new[] { (Width: 1300, Height: 754), (Width: 1024, Height: 640) };
        context.SetSize(sizes[0].Width, sizes[0].Height);
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#2E7DF6"), isDark: isDark);
        OpenSettings(context);
        Assert.Equal(theme, context.Window.ActualThemeVariant);

        var overlay = context.Single<MainWindowSettingsOverlay>();
        foreach (var (category, sectionType) in SettingsSections)
        {
            context.ViewModel.Settings.SelectedCategory = category;
            context.Flush();
            var section = Assert.Single(overlay.GetVisualDescendants().OfType<UserControl>(), c => c.GetType() == sectionType && c.IsEffectivelyVisible);

            foreach (var scale in new[] { 1d, 1.25, 1.5 })
            {
                using var typography = new TypographyScaleSnapshot(context.Window, scale);
                foreach (var (width, height) in sizes)
                {
                    context.SetSize(width, height);
                    context.Flush();
                    Assert.Equal(new Size(width, height), context.Window.ClientSize);
                    AssertSettingsLayout(overlay, section, scale, $"{category}, {width}×{height}, scale {scale}");
                }
                Array.Reverse(sizes);
            }
        }
    }

    private static void AssertSettingsLayout(MainWindowSettingsOverlay overlay, UserControl section, double scale, string scenario)
    {
        var footerActions = overlay.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("dialog-action")).ToArray();
        Assert.Equal(2, footerActions.Length);
        Assert.Equal(footerActions[0].Bounds.Height, footerActions[1].Bounds.Height);
        foreach (var row in section.GetVisualDescendants().OfType<SettingRow>().Where(r => r.IsEffectivelyVisible))
        {
            var title = row.FindControl<TextBlock>("RowTitle")!;
            var action = row.FindControl<ContentPresenter>("ActionPresenter")!;
            Assert.Equal(14 * scale, title.FontSize);
            var copy = title.GetVisualAncestors().OfType<StackPanel>().First();
            Assert.True(copy.Bounds.Width > 0, $"{scenario}: {row.Title}");
            Assert.True(action.Bounds.Right <= row.Bounds.Width + 1, $"{scenario}: {row.Title} action overflows");
            foreach (var control in action.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is Button or ComboBox or TextBox or ToggleSwitch))
            {
                var pt = control.TranslatePoint(default, row)!.Value;
                Assert.True(pt.X >= -1 && pt.X + control.Bounds.Width <= row.Bounds.Width + 1, $"{scenario}: {row.Title} {control.GetType().Name} overflows");
            }
            Assert.True(Grid.GetRow(action) == 1 ? action.Bounds.Top >= copy.Bounds.Bottom : action.Bounds.Left >= copy.Bounds.Right, $"{scenario}: {row.Title} overlaps");
            foreach (var text in copy.Children.OfType<TextBlock>().Where(t => t.IsVisible))
                Assert.True(text.TextLayout.Height <= text.Bounds.Height + 1, $"{scenario}: {text.Text} is clipped");
        }
    }

    [AvaloniaFact]
    public void Golden_SettingsDarkChineseScaled_MatchesBaseline()
    {
        using var variant = ThemeVariantSnapshot.Capture(ThemeVariant.Dark);
        using var context = CreateContext();
        PrepareGoldenWindow(context, ThemeVariant.Dark);
        context.SetSize(1024, 640);
        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.SimplifiedChinese, hasSnapshot: false);
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#2E7DF6"), isDark: true);
        OpenSettings(context);
        using var typography = new TypographyScaleSnapshot(context.Window, 1.5);
        context.Flush();
        GoldenScreenshot.Compare(context.Window, "settings-dark-zh-scaled");
    }

    [AvaloniaFact]
    public void Golden_SettingsAppearanceDynamicDarkScaled_MatchesBaseline()
    {
        using var variant = ThemeVariantSnapshot.Capture(ThemeVariant.Dark);
        using var context = CreateContext();
        PrepareGoldenWindow(context, ThemeVariant.Dark);
        context.SetSize(1024, 640);
        OpenSettings(context, SettingsCategoryCodes.Appearance);
        var settings = context.ViewModel.Settings;
        settings.Editor.Current.ThemeMode = ThemeModes.Dark;
        settings.Appearance.SelectedCustomThemeColor = Color.Parse("#00FF00");
        settings.Editor.Current.ThemeColorMode = ThemeColorModes.Custom;
        settings.Editor.Current.ThemeColorVariant = ThemeColorVariants.Fidelity;
        settings.Editor.Current.NeutralColorStrategy = NeutralColorStrategies.SeedFollowing;
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#00FF00"), ThemeColorVariants.Fidelity, isDark: true, neutralStrategy: NeutralColorStrategies.SeedFollowing);
        context.Flush();
        using var typography = new TypographyScaleSnapshot(context.Window, 1.5);
        context.Flush();
        Assert.All(context.All<SettingRow>().Where(r => r.IsEffectivelyVisible), row => Assert.Equal(21, row.FindControl<TextBlock>("RowTitle")!.FontSize));
        GoldenScreenshot.Compare(context.Window, "settings-appearance-dynamic-dark-scaled");
    }

    [AvaloniaFact]
    public void Visual_UninstallScopeDetail_LongCopyWrapsWithoutClipping()
    {
        using var context = CreateContext();
        PrepareUninstallGolden(context);
        context.Flush();
        var detail = context.Single<TextBlock>(t => t.Text == context.ViewModel.Operations.Uninstall.ScopeDetailText);
        Assert.Equal(TextWrapping.Wrap, detail.TextWrapping);
        Assert.True(detail.TextLayout.TextLines.Count > 1);
        Assert.True(detail.TextLayout.Width <= detail.Bounds.Width + 1);
        Assert.True(detail.TextLayout.Height <= detail.Bounds.Height + 1);
    }

    [AvaloniaTheory]
    [InlineData("install", 1d)]
    [InlineData("install", 1.5)]
    [InlineData("control", 1d)]
    [InlineData("control", 1.5)]
    [InlineData("progress", 1d)]
    [InlineData("progress", 1.5)]
    public void Visual_LoadedOperationMetadata_StaysInsideWindow(string mode, double scale)
    {
        using var context = CreateContext();
        context.SetSize(scale > 1 ? 1024 : 1300, scale > 1 ? 640 : 754);
        context.ViewModel.IsMotionReduced = true;
        var ops = context.ViewModel.Operations;
        var shell = context.ViewModel.Shell;
        ops.PanelMode = mode switch
        {
            "install" => GameOperationPanelMode.Install,
            "control" => GameOperationPanelMode.Control,
            "progress" => GameOperationPanelMode.Progress,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        shell.DiskSpaceText = "Required 38.5 GB / Available 128.6 GB";
        shell.NetworkText = "Network: connected (automatic system proxy)";
        shell.DownloadSourceText = "Download source: Official";
        shell.VersionText = "Version: 1.92.382472";
        shell.LaunchCheckText = "Launch verification: local manifest";
        shell.PathText = @"D:\Games\BlueArchive_JP";
        ops.ProgressTitle = "Downloading";
        ops.ProgressDetail = "Processed files: 19000 / 38472";
        ops.ProgressSpeed = "Download speed: 24.8 MB/s";
        ops.ProgressSize = "Downloaded: 18.5 GB / 38.5 GB";
        context.ShowAndFlush();
        using var typography = new TypographyScaleSnapshot(context.Window, scale);
        context.Flush();

        var samples = new[]
        {
            shell.DiskSpaceText, shell.NetworkText, shell.DownloadSourceText, shell.VersionText, shell.LaunchCheckText,
            ops.ProgressDetail, ops.ProgressSpeed, ops.ProgressSize
        };
        var metadata = context.All<TextBlock>().Where(t => t.IsEffectivelyVisible && samples.Contains(t.Text)).ToArray();
        Assert.NotEmpty(metadata);
        foreach (var text in metadata)
        {
            AssertControlInsideWindow(text, context.Window);
            Assert.True(text.TextLayout.Width <= text.Bounds.Width + 1, $"{mode}: {text.Text} is clipped");
        }
    }

    private static double CenterY(Control control, Visual relativeTo) =>
        control.TranslatePoint(default, relativeTo)!.Value.Y + control.Bounds.Height / 2;
}
