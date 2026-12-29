using System.Collections.Specialized;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task MainWindow_WhenPanelModeChanges_TaskSurfaceKeepsItsHeight()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        var installedHeight = surface.Bounds.Height;
        Assert.True(installedHeight > 0);

        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        Assert.Equal(installedHeight, await WaitUntilOperationSurfaceSettledAsync(surface));
    }

    [AvaloniaFact]
    public void MainWindow_WhenMotionReduced_TaskSurfaceSwitchesWithoutAnimation()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        Assert.True(surface.Bounds.Height > 0);

        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        context.Flush();
        Assert.True(double.IsNaN(surface.Height));
        Assert.Equal(1d, surface.Opacity);
    }

    [AvaloniaFact]
    public async Task MainWindow_BackgroundThreadSwitchAndRuntimeMotionReduction_KeepTaskSurfaceConsistent()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ShowAndFlush();

        await Task.Run(() => context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control);
        Border? controlState = null;
        await HeadlessTestHost.WaitUntilAsync(() =>
        {
            controlState = context.All<Border>().FirstOrDefault(c => c.Classes.Contains("operation-state") && c.Classes.Contains("control-panel"));
            return controlState?.IsVisible == true;
        }, TimeSpan.FromSeconds(3), "Control state did not surface after background switch.");
        Assert.NotNull(controlState);

        context.ViewModel.IsMotionReduced = true;
        context.Flush();
        var surface = context.ByClass<Border>("operation-surface");
        Assert.True(double.IsNaN(surface.Height));
        Assert.Equal(1d, surface.Opacity);
        Assert.True(controlState.IsVisible);

        context.Window.Close();
        context.Flush();
    }

    [AvaloniaFact]
    public async Task MainWindow_WhenWallpaperCrossFadeEnds_CrossFadeSourceIsCleared()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var crossFade = context.ByName<Image>("BackgroundCrossFade");

        var wallpaperPath = Path.Combine(context.Directory.Path, "wallpaper.png");
        await File.WriteAllBytesAsync(wallpaperPath, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="));
        await context.ViewModel.Background.UpdateBackgroundImageAsync(
            new LauncherSettings { BackgroundSource = BackgroundSources.Custom, CustomBackgroundPath = wallpaperPath, BackgroundFit = BackgroundFits.UniformToFill, ThemeColorMode = ThemeColorModes.Default },
            snapshot: null, CancellationToken.None);

        await HeadlessTestHost.WaitUntilAsync(() => crossFade.Source is null, TimeSpan.FromSeconds(3));
        Assert.Null(crossFade.Source);
    }

    [AvaloniaFact]
    public async Task MainWindow_WhenPanelModeSwitchesRapidly_SurfaceSettlesAtLatestStateNaturalHeight()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        var installHeight = surface.Bounds.Height;
        Assert.True(installHeight > 0);

        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        var controlHeight = await WaitUntilOperationSurfaceSettledAsync(surface);
        Assert.Equal(installHeight, controlHeight);

        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        Assert.True(Math.Abs(await WaitUntilOperationSurfaceSettledAsync(surface) - installHeight) < 0.5);

        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        Assert.True(Math.Abs(await WaitUntilOperationSurfaceSettledAsync(surface) - controlHeight) < 0.5);
    }

    [AvaloniaFact]
    public async Task MainWindow_FirstSettingsOpen_ShowsSelectedSectionAtFullOpacity()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        await WaitForEntranceWindowToRetireAsync(context);
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.Flush();

        var section = context.Single<UserControl>(c => c.Classes.Contains("motion-content") && c.IsVisible);
        await HeadlessTestHost.WaitUntilAsync(() => section.Opacity >= 1d && !section.Classes.Contains("motion-enter"),
            TimeSpan.FromSeconds(3), "First settings open left the selected section hidden.");
    }

    [AvaloniaFact]
    public async Task MainWindow_FirstSettingsOpen_RealizesSurfaceBeforeAttachingEntranceAnchor()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        var overlay = context.ByClass<Grid>("settings-overlay");
        var surface = overlay.GetVisualDescendants().OfType<DialogSurface>().Single();
        var (arrangedWhenAnchorAttached, anchorAttached) = (false, false);
        overlay.Classes.CollectionChanged += (_, args) =>
        {
            if (anchorAttached || args.Action != NotifyCollectionChangedAction.Add || !Equals(args.NewItems?[0], "motion-enter"))
                return;
            anchorAttached = true;
            arrangedWhenAnchorAttached = surface.Bounds.Width > 0 && surface.Bounds.Height > 0;
        };

        await WaitForEntranceWindowToRetireAsync(context);
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.Flush();

        Assert.True(anchorAttached, "First settings open did not attach the entrance anchor.");
        Assert.True(arrangedWhenAnchorAttached, "Entrance anchor was attached before the settings surface was laid out.");
        var translate = Assert.IsType<TranslateTransform>(surface.RenderTransform);
        await HeadlessTestHost.WaitUntilAsync(() => surface.Opacity >= 1d && translate.Y == 0d,
            TimeSpan.FromSeconds(3), "Settings surface entrance did not settle at full opacity.");
    }

    private static async Task WaitForEntranceWindowToRetireAsync(TestContext context)
    {
        var surface = context.ByClass<Border>("operation-surface");
        var shellRoot = context.ByName<Grid>("ShellRoot");
        await HeadlessTestHost.WaitUntilAsync(
            () => !surface.Classes.Contains("motion-enter") && !shellRoot.Classes.Contains("motion-enter"),
            TimeSpan.FromSeconds(3),
            "Main window entrance anchors did not retire.");
    }

    [AvaloniaFact]
    public async Task MainWindow_AfterEntranceWindow_EntranceAnchorsAreRetired()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        var shellRoot = context.ByName<Grid>("ShellRoot");
        Assert.Contains("motion-enter", surface.Classes);
        Assert.Contains("motion-enter", shellRoot.Classes);

        await HeadlessTestHost.WaitUntilAsync(() => !surface.Classes.Contains("motion-enter") && !shellRoot.Classes.Contains("motion-enter"), TimeSpan.FromSeconds(3));
        Assert.DoesNotContain("motion-enter", surface.Classes);
        Assert.DoesNotContain("motion-enter", shellRoot.Classes);
        Assert.Equal(1d, surface.Opacity);
        Assert.Equal(1d, shellRoot.Opacity);
        Assert.Equal(0, Assert.IsType<TranslateTransform>(surface.RenderTransform).Y);
    }

    [AvaloniaFact]
    public void MainWindow_WhenMotionDisabledDuringEntranceWindow_ShellAnchorRetiresAndOpacityRestores()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        var shellRoot = context.ByName<Grid>("ShellRoot");
        Assert.Contains("motion-enter", shellRoot.Classes);
        context.ViewModel.IsMotionReduced = true;
        context.Flush();

        Assert.DoesNotContain("motion-enter", shellRoot.Classes);
        Assert.Equal(1d, shellRoot.Opacity);
    }

    [AvaloniaFact]
    public async Task MainWindow_SettingsSectionEntrance_RetiresAnchor_AndMotionToggleDoesNotReplay()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        OpenSettings(context, SettingsCategoryCodes.Game);

        var section = context.Single<UserControl>(c => c.Classes.Contains("motion-content") && c.IsVisible);
        Assert.Contains("motion-enter", section.Classes);
        await HeadlessTestHost.WaitUntilAsync(() => !section.Classes.Contains("motion-enter"),
            TimeSpan.FromSeconds(3), "Settings section entrance anchor did not retire.");

        context.ViewModel.IsMotionReduced = true;
        context.Flush();
        context.ViewModel.IsMotionReduced = false;
        context.Flush();

        Assert.DoesNotContain("motion-enter", section.Classes);
        Assert.DoesNotContain("motion-enter", context.ByClass<Grid>("settings-overlay").Classes);
    }

    [AvaloniaFact]
    public async Task MainWindow_AfterAnchorsRetired_MotionPreferenceToggleDoesNotRestoreEntranceClasses()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        var shellRoot = context.ByName<Grid>("ShellRoot");
        await HeadlessTestHost.WaitUntilAsync(() => !surface.Classes.Contains("motion-enter") && !shellRoot.Classes.Contains("motion-enter"), TimeSpan.FromSeconds(3));

        context.ViewModel.IsMotionReduced = true;
        context.Flush();
        context.ViewModel.IsMotionReduced = false;
        context.Flush();

        Assert.DoesNotContain("motion-enter", surface.Classes);
        Assert.DoesNotContain("motion-enter", shellRoot.Classes);
        Assert.Equal(1d, surface.Opacity);
        Assert.Equal(1d, shellRoot.Opacity);
    }

    [AvaloniaFact]
    public async Task MainWindow_WhenPanelModeChangesDuringEntranceWindow_AnchorRetiresEarlyAndSurfaceSettles()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        Assert.Contains("motion-enter", surface.Classes);
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        context.Flush();

        Assert.DoesNotContain("motion-enter", surface.Classes);
        await WaitUntilOperationSurfaceSettledAsync(surface);
        Assert.Equal(1d, surface.Opacity);
    }

    [AvaloniaFact]
    public async Task MainWindow_BackgroundThreadSwitch_KeepsStablePanelHeight()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Install;
        context.ShowAndFlush();

        var surface = context.ByClass<Border>("operation-surface");
        var installHeight = surface.Bounds.Height;
        Assert.True(installHeight > 0);

        await Task.Run(() => context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control);
        Assert.Equal(installHeight, await WaitUntilOperationSurfaceSettledAsync(surface));
    }

    [AvaloniaFact]
    public void ShellLifecycle_FirstLaunchMotionPreference_AppliesSystemResolution()
    {
        using var context = CreateContext();
        var runtime = context.Provider.GetRequiredService<Cafe.Launcher.UI.Features.Shell.ShellLifecycle>();
        var expectedReduced = Cafe.Launcher.UI.Helpers.MotionSettingsResolver.ShouldReduceMotion(
            MotionModes.System, new SystemAnimationSettingsProvider().GetSystemAnimationsEnabled());

        runtime.ApplyFirstLaunchMotionPreference();
        context.Flush();

        Assert.Equal(expectedReduced, runtime.IsMotionReduced);
        Assert.Equal(!expectedReduced, context.ViewModel.IsMotionEnabled);
    }

    [AvaloniaFact]
    public void MainWindow_ComponentM3Transitions_FollowMotionEnabledPreference()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        OpenSettings(context, SettingsCategoryCodes.Appearance);

        var button = context.All<Button>().First(b => b.Classes.Contains("primary-action") && b.IsVisible);
        var navItem = context.ByClass<ListBox>("settings-navigation").GetVisualDescendants().OfType<ListBoxItem>().First();
        var segment = context.All<RadioButton>().First(r => r.Classes.Contains("segment-option") && r.IsVisible);
        var expander = context.ByName<Expander>("AdvancedColorsExpander");
        var expanderChevron = expander.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>()
            .Single(icon => icon.Name == "SettingsExpanderChevron");
        var combo = context.All<ComboBox>().First(c => c.IsEffectivelyVisible);
        var comboGlyph = combo.GetVisualDescendants().OfType<PathIcon>()
            .Single(icon => icon.Name == "DropDownGlyph");

        Assert.NotNull(button.Transitions);
        Assert.NotEmpty(button.Transitions);
        Assert.NotNull(navItem.Transitions);
        Assert.NotEmpty(navItem.Transitions);
        Assert.NotNull(segment.Transitions);
        Assert.NotEmpty(segment.Transitions);
        Assert.NotNull(expander.ContentTransition);
        Assert.NotNull(expanderChevron.Transitions);
        Assert.NotEmpty(expanderChevron.Transitions);
        Assert.NotNull(combo.Transitions);
        Assert.NotEmpty(combo.Transitions);
        Assert.NotNull(comboGlyph.Transitions);
        Assert.NotEmpty(comboGlyph.Transitions);

        OpenSettings(context, SettingsCategoryCodes.General);
        var toggle = context.All<ToggleSwitch>().First(t => t.Classes.Contains("setting-toggle") && t.IsVisible);
        var switchTrack = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SwitchTrack");
        var switchThumb = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SwitchThumb");
        var checkIcon = toggle.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>()
            .Single(icon => icon.Name == "SwitchCheckIcon");

        Assert.NotNull(toggle.KnobTransitions);
        Assert.NotEmpty(toggle.KnobTransitions);
        Assert.NotNull(switchTrack.Transitions);
        Assert.NotEmpty(switchTrack.Transitions);
        Assert.NotNull(switchThumb.Transitions);
        Assert.NotEmpty(switchThumb.Transitions);
        Assert.NotNull(checkIcon.Transitions);
        Assert.NotEmpty(checkIcon.Transitions);

        context.ViewModel.IsMotionReduced = true;
        context.Flush();

        Assert.True(button.Transitions is null or { Count: 0 });
        Assert.True(navItem.Transitions is null or { Count: 0 });
        Assert.True(segment.Transitions is null or { Count: 0 });
        Assert.Null(expander.ContentTransition);
        Assert.True(expanderChevron.Transitions is null or { Count: 0 });
        Assert.True(toggle.KnobTransitions is null or { Count: 0 });
        Assert.True(switchTrack.Transitions is null or { Count: 0 });
        Assert.True(switchThumb.Transitions is null or { Count: 0 });
        Assert.True(checkIcon.Transitions is null or { Count: 0 });
    }

    [AvaloniaFact]
    public void MainWindow_ComponentM3Transitions_CoverPopupsToggleKnobAndChevronOrigins()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        OpenSettings(context, SettingsCategoryCodes.Appearance);

        // Rotating chevrons must use relative 50%,50% origin so 180deg rotation stays centered.
        var expander = context.ByName<Expander>("AdvancedColorsExpander");
        var expanderChevron = expander.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>()
            .Single(icon => icon.Name == "SettingsExpanderChevron");
        Assert.Equal(RelativePoint.Center, expanderChevron.RenderTransformOrigin);

        var combo = context.All<ComboBox>().First(c => c.IsEffectivelyVisible);
        var comboGlyph = combo.GetVisualDescendants().OfType<PathIcon>()
            .Single(icon => icon.Name == "DropDownGlyph");
        Assert.Equal(RelativePoint.Center, comboGlyph.RenderTransformOrigin);

        // ComboBox popup items and settings choice parts must receive transitions when motion is enabled.
        var popup = combo.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().First();
        popup.ShouldUseOverlayLayer = true;
        combo.BringIntoView();
        context.Flush();
        combo.IsDropDownOpen = true;
        context.Flush();
        var firstItem = popup.Child!.GetVisualDescendants().OfType<ComboBoxItem>().First();
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(firstItem.Transitions));
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(
            firstItem.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsChoiceSurface").Transitions));
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(
            firstItem.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsChoiceState").Transitions));
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(
            firstItem.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SettingsChoiceFocus").Transitions));
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(
            firstItem.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>().Single(i => i.Name == "SettingsChoiceCheck").Transitions));
        combo.IsDropDownOpen = false;
        context.Flush();

        // ColorPicker DropDownButton must receive transitions when realized in Custom theme color mode.
        context.ViewModel.Settings.Editor.Current.ThemeColorMode = ThemeColorModes.Custom;
        context.Flush();
        var colorPicker = context.All<ColorPicker>().First(c => c.IsEffectivelyVisible);
        var dropDownBtn = colorPicker.GetVisualDescendants().OfType<DropDownButton>().First();
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(dropDownBtn.Transitions));

        // ToggleSwitch PART_MovingKnobs must inherit KnobTransitions, clear them on reduced motion, and slide cleanly.
        context.ViewModel.Settings.SelectedCategory = SettingsCategoryCodes.General;
        context.Flush();
        var toggle = context.All<ToggleSwitch>().First(t => t.Classes.Contains("setting-toggle") && t.IsEffectivelyVisible);
        var movingKnobs = toggle.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "PART_MovingKnobs");
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(movingKnobs.Transitions));

        context.ViewModel.IsMotionReduced = true;
        context.Flush();
        Assert.True(movingKnobs.Transitions is null or { Count: 0 });
        var leftBefore = Canvas.GetLeft(movingKnobs);
        toggle.IsChecked = !(toggle.IsChecked ?? false);
        context.Flush();
        var leftAfter = Canvas.GetLeft(movingKnobs);
        Assert.False(double.IsNaN(leftAfter));
        Assert.NotEqual(leftBefore, leftAfter);

        context.ViewModel.IsMotionReduced = false;
        context.Flush();
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(movingKnobs.Transitions));

        // SplitButton MenuFlyout and TitleBar ContextMenu items must receive transitions.
        context.ViewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        context.Flush();
        var splitButton = context.All<SplitButton>().First(s => s.Classes.Contains("launcher-control"));
        var menuFlyout = Assert.IsType<MenuFlyout>(splitButton.Flyout);
        menuFlyout.ShowAt(splitButton);
        context.Flush();
        var flyoutItem = menuFlyout.Items.OfType<MenuItem>().First();
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(flyoutItem.Transitions));
        menuFlyout.Hide();
        context.Flush();

        var titleBar = context.ByName<Grid>("TitleBar");
        var ctxMenu = Assert.IsType<ContextMenu>(titleBar.ContextMenu);
        ctxMenu.Open(titleBar);
        context.Flush();
        var ctxItem = ctxMenu.Items.OfType<MenuItem>().First();
        Assert.NotEmpty(Assert.IsAssignableFrom<Avalonia.Animation.Transitions>(ctxItem.Transitions));
        ctxMenu.Close();
        context.Flush();
    }

    private static async Task<double> WaitUntilOperationSurfaceSettledAsync(Border surface)
    {
        await HeadlessTestHost.WaitUntilAsync(() => double.IsNaN(surface.Height) && surface.Opacity >= 1d,
            TimeSpan.FromSeconds(3), "Operation surface did not settle back to auto height and full opacity.");
        return surface.Bounds.Height;
    }
}
