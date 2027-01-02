using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.HeadlessTests;

public sealed class DisabledStateStyleHeadlessTests
{
    [AvaloniaFact]
    public void CheckBox_WhenCheckedAndDisabled_UsesNeutralM3DisabledTokensWithoutWholeControlOpacity()
    {
        var checkBox = new CheckBox
        {
            Classes = { "setting-checkbox" },
            Content = "Logs",
            IsChecked = true,
            IsEnabled = false
        };
        var window = new Window { Content = checkBox };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var disabledContent = ResolveBrush(window, "Launcher.Color.Disabled.Content");
        var surface = ResolveBrush(window, "Launcher.Color.Surface");
        var normalRect = FindDescendant<Border>(checkBox, "NormalRectangle");
        var checkIcon = FindDescendant<MaterialIcon>(checkBox, "CheckMarkIcon");

        Assert.Equal(1d, checkBox.Opacity);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(checkBox.Foreground).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(normalRect.Background).Color);
        Assert.Equal(new Thickness(0), normalRect.BorderThickness);
        Assert.Equal(surface.Color, Assert.IsType<SolidColorBrush>(checkIcon.Foreground).Color);

        window.Close();
    }

    [AvaloniaFact]
    public void CheckBox_WhenUncheckedAndDisabled_UsesNeutralOutlineAndTransparentFill()
    {
        var checkBox = new CheckBox
        {
            Classes = { "setting-checkbox" },
            Content = "Optional",
            IsChecked = false,
            IsEnabled = false
        };
        var window = new Window { Content = checkBox };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var disabledContent = ResolveBrush(window, "Launcher.Color.Disabled.Content");
        var normalRect = FindDescendant<Border>(checkBox, "NormalRectangle");

        Assert.Equal(1d, checkBox.Opacity);
        Assert.Equal((byte)0, Assert.IsType<SolidColorBrush>(normalRect.Background).Color.A);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(normalRect.BorderBrush).Color);

        window.Close();
    }

    [AvaloniaFact]
    public void ToggleSwitch_WhenCheckedAndDisabled_UsesNeutralM3TrackAndSurfaceThumb()
    {
        var toggle = new ToggleSwitch
        {
            Classes = { "setting-toggle" },
            IsChecked = true,
            IsEnabled = false
        };
        var window = new Window { Content = toggle };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var disabledContainer = ResolveBrush(window, "Launcher.Color.Disabled.Container");
        var disabledContent = ResolveBrush(window, "Launcher.Color.Disabled.Content");
        var surface = ResolveBrush(window, "Launcher.Color.Surface");
        var track = FindDescendant<Border>(toggle, "SwitchTrack");
        var thumb = FindDescendant<Border>(toggle, "SwitchThumb");
        var checkIcon = FindDescendant<MaterialIcon>(toggle, "SwitchCheckIcon");

        Assert.Equal(1d, toggle.Opacity);
        Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(track.Background).Color);
        Assert.Equal((byte)0, Assert.IsType<SolidColorBrush>(track.BorderBrush).Color.A);
        Assert.Equal(surface.Color, Assert.IsType<SolidColorBrush>(thumb.Background).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(checkIcon.Foreground).Color);

        window.Close();
    }

    [AvaloniaFact]
    public void ActionButtonsAndFields_WhenDisabled_UseM3NeutralContainerAndContentWithoutOpacityDimming()
    {
        var primaryButton = new Button { Classes = { "primary-action" }, Content = "Save", IsEnabled = false };
        var tonalButton = new Button { Classes = { "flat-action" }, Content = "Cancel", IsEnabled = false };
        var textBox = new TextBox { Classes = { "field-input" }, Text = "Path", IsEnabled = false };
        var comboBox = new ComboBox { ItemsSource = new[] { "All" }, SelectedIndex = 0, IsEnabled = false };
        var slider = new Slider { Classes = { "setting-control" }, Minimum = 0, Maximum = 100, Value = 50, IsEnabled = false };

        var panel = new StackPanel
        {
            Children = { primaryButton, tonalButton, textBox, comboBox, slider }
        };
        var window = new Window { Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var disabledContent = ResolveBrush(window, "Launcher.Color.Disabled.Content");
        var disabledContainer = ResolveBrush(window, "Launcher.Color.Disabled.Container");
        var disabledSurface = ResolveBrush(window, "Launcher.Color.Disabled.Surface");

        foreach (var button in new[] { primaryButton, tonalButton })
        {
            Assert.Equal(1d, button.Opacity);
            Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(button.Background).Color);
            Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(button.Foreground).Color);
        }

        Assert.Equal(1d, textBox.Opacity);
        Assert.Equal(disabledSurface.Color, Assert.IsType<SolidColorBrush>(textBox.Background).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(textBox.BorderBrush).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(textBox.Foreground).Color);

        Assert.Equal(1d, comboBox.Opacity);
        Assert.Equal(disabledSurface.Color, Assert.IsType<SolidColorBrush>(comboBox.Background).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(comboBox.BorderBrush).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(comboBox.Foreground).Color);

        var thumb = FindDescendant<Thumb>(slider, "thumb");
        var decrease = FindDescendant<RepeatButton>(slider, "PART_DecreaseButton");
        var increase = FindDescendant<RepeatButton>(slider, "PART_IncreaseButton");
        Assert.Equal(1d, slider.Opacity);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(thumb.Background).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(decrease.Background).Color);
        Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(increase.Background).Color);

        window.Close();
    }

    [AvaloniaFact]
    public void WizardOptionSocialChipAndNewsTab_WhenDisabled_UseNeutralM3TokensInDarkTheme()
    {
        var optionTitle = new TextBlock { Classes = { "value" }, Text = "Cafe Mirror" };
        var optionDesc = new TextBlock { Classes = { "caption" }, Text = "Recommended" };
        var wizardOption = new RadioButton
        {
            Classes = { "wizard-option" },
            IsChecked = true,
            IsEnabled = false,
            Content = new StackPanel { Children = { optionTitle, optionDesc } }
        };
        var socialChip = new Button
        {
            Classes = { "social-chip" },
            Content = "GitHub",
            IsEnabled = false
        };
        var selectedTab = new TabItem
        {
            Header = "Announcements"
        };
        var newsTabs = new TabControl
        {
            Classes = { "news-tabs" },
            ItemsSource = new[] { selectedTab },
            SelectedIndex = 0
        };

        var panel = new StackPanel
        {
            Children = { wizardOption, socialChip, newsTabs }
        };
        var window = new Window
        {
            RequestedThemeVariant = ThemeVariant.Dark,
            Content = panel
        };
        newsTabs.Theme = ResolveTheme(window, "Launcher.RemoteContent.NewsTabControlTheme");
        newsTabs.ItemContainerTheme = ResolveTheme(window, "Launcher.RemoteContent.NewsTabItemTheme");
        window.Show();
        Dispatcher.UIThread.RunJobs();

        newsTabs.IsEnabled = false;
        Dispatcher.UIThread.RunJobs();

        var disabledContent = ResolveBrush(window, "Launcher.Color.Disabled.Content");
        var disabledContainer = ResolveBrush(window, "Launcher.Color.Disabled.Container");

        var radioRing = FindDescendant<Border>(wizardOption, "WizardRadioRing");
        var radioDot = FindDescendant<Border>(wizardOption, "WizardRadioDot");
        Assert.Equal(1d, wizardOption.Opacity);
        Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(wizardOption.Background).Color);
        Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(wizardOption.BorderBrush).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(radioRing.BorderBrush).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(radioDot.Background).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(optionTitle.Foreground).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(optionDesc.Foreground).Color);

        Assert.Equal(1d, socialChip.Opacity);
        Assert.Equal(disabledContainer.Color, Assert.IsType<SolidColorBrush>(socialChip.Background).Color);
        Assert.Equal((byte)0, Assert.IsType<SolidColorBrush>(socialChip.BorderBrush).Color.A);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(socialChip.Foreground).Color);

        var selectedPipe = FindDescendant<Border>(selectedTab, "PART_SelectedPipe");
        Assert.True(selectedTab.IsSelected);
        Assert.Equal(1d, selectedTab.Opacity);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(selectedTab.Foreground).Color);
        Assert.Equal(disabledContent.Color, Assert.IsType<SolidColorBrush>(selectedPipe.Background).Color);

        window.Close();
    }

    private static SolidColorBrush ResolveBrush(Window host, string resourceKey)
    {
        Assert.True(host.TryFindResource(resourceKey, host.ActualThemeVariant, out var resource), $"Missing resource {resourceKey}");
        return Assert.IsType<SolidColorBrush>(resource);
    }

    private static ControlTheme ResolveTheme(Window host, string resourceKey)
    {
        Assert.True(host.TryFindResource(resourceKey, host.ActualThemeVariant, out var resource), $"Missing theme {resourceKey}");
        return Assert.IsType<ControlTheme>(resource);
    }

    private static T FindDescendant<T>(Control root, string name) where T : Control =>
        Assert.IsType<T>(root.GetVisualDescendants().OfType<T>().First(control => control.Name == name));
}
