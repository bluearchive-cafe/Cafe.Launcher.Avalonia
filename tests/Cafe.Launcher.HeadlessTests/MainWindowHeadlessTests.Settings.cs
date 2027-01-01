using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task PlayTimeReportOverlay_RangeDetailsClearAndEscape_WorkEndToEnd()
    {
        var now = new DateTime(2026, 12, 26, 18, 0, 0);
        using var context = CreateContext(configure: services => services.AddSingleton(
            new PresentationEnvironment { GetLocalNow = () => now }));
        context.SetSize(1024, 640);
        var stamp = PlayInterval.Timestamp(now.AddHours(-2));
        await new Cafe.Launcher.Core.Services.ActivityStore(context.Directory.DataRoot).UpdateAsync(
            now,
            _ => new ActivityData
            {
                Seconds = 3600,
                Sessions = 1,
                Intervals = [new(stamp, stamp + 3600)]
            });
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

        var clearButton = report.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Command == vm.Tools.RequestClearCommand);
        clearButton.Command!.Execute(null);
        context.Flush();
        Assert.True(vm.Tools.ConfirmingClear);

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
    public void SettingsWorkspace_WhenOpened_ShowsOnlyGeneralSection()
    {
        using var context = CreateContext();
        OpenSettings(context);
        Assert.Equal(SettingsCategoryCodes.General, context.ViewModel.Settings.SelectedCategory);
        AssertVisibleSettingsSection(context.Window, typeof(SettingsGeneralSection));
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
    public async Task SaveSettings_FromSettingsPage_ReportsSuccessInsteadOfThreadFailure()
    {
        using var context = CreateContext(configure: services => services.AddSingleton(sp => new ToastHostViewModel(
            sp.GetRequiredService<ToastService>(),
            sp.GetRequiredService<LocalizationService>(),
            sp.GetRequiredService<ILauncherDiagnostics>(),
            async action => await Dispatcher.UIThread.InvokeAsync(action),
            (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token))));
        OpenSettings(context);
        var notifications = new List<ToastNotification>();
        context.Provider.GetRequiredService<ToastService>().ToastRaised += notifications.Add;

        context.ViewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;
        await context.ViewModel.Settings.SaveSettingsCommand.ExecuteAsync(null);
        context.Flush();

        var toast = Assert.Single(notifications);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.Single(context.ViewModel.Toasts.ActiveToasts);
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
        modeSelect.SelectedItem = settings.Options.GameWindowMode.Single(o => o.Code == GameWindowModes.Fullscreen);
        context.Flush();
        Assert.Equal(GameWindowModes.Fullscreen, settings.Editor.Current.GameWindowMode);
        Assert.False(sizeSourceSelect.IsEffectivelyVisible);
        Assert.False(widthInput.IsEffectivelyVisible);
        Assert.True(settings.IsSettingsDirty);

        modeSelect.SelectedItem = settings.Options.GameWindowMode.Single(o => o.Code == GameWindowModes.Windowed);
        context.Flush();
        Assert.True(widthInput.IsEffectivelyVisible);
        widthInput.Text = "1600";
        heightInput.Text = "900";
        context.Flush();
        Assert.Equal(("1600", "900"), (settings.Editor.Current.GameWindowWidth, settings.Editor.Current.GameWindowHeight));

        context.ViewModel.WindowChrome.DiscardSettingsChangesCommand.Execute(null);
        context.Flush();
        Assert.Equal(GameWindowModes.Windowed, settings.Editor.Current.GameWindowMode);
        Assert.Equal(("1280", "720"), (settings.Editor.Current.GameWindowWidth, settings.Editor.Current.GameWindowHeight));
        Assert.False(settings.IsSettingsDirty);
        Assert.True(sizeSourceSelect.IsEffectivelyVisible);
        Assert.True(widthInput.IsEffectivelyVisible);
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
    public void General_MaintenanceNotificationsSwitchUpdatesTheDraft()
    {
        using var context = CreateContext();
        OpenSettings(context, SettingsCategoryCodes.General);
        var settings = context.ViewModel.Settings;
        var section = context.Single<SettingsGeneralSection>();
        var toggle = section.GetVisualDescendants().OfType<SettingSwitch>()
            .Single(s => s.AutomationName == context.ViewModel.Shell.I18n[LocalizationKeys.MaintenanceNotifications]);

        Assert.True(toggle.IsChecked);
        Assert.False(settings.IsSettingsDirty);
        toggle.IsChecked = false;
        context.Flush();
        Assert.False(settings.Editor.Current.MaintenanceNotifications);
        Assert.True(settings.IsSettingsDirty);
    }

    private static ListBox GetSettingsNavigation(MainWindow window) =>
        window.GetVisualDescendants().OfType<ListBox>().Single(c => AutomationProperties.GetAutomationId(c) == "SettingsNavigation");

    private static void AssertVisibleSettingsSection(MainWindow window, Type expectedType)
    {
        var sections = window.GetVisualDescendants()
            .Where(c => SettingsSections.Any(s => s.SectionType == c.GetType())).ToArray();
        Assert.Equal(SettingsSections.Length, sections.Length);
        Assert.Single(sections, c => c.GetType() == expectedType && c.IsEffectivelyVisible);
        Assert.All(sections.Where(c => c.GetType() != expectedType), c => Assert.False(c.IsEffectivelyVisible));
    }
}
