using System.ComponentModel;
using Avalonia.Data;
using Avalonia.Layout;
using Cafe.Launcher.UI.Converters;

namespace Cafe.Launcher.HeadlessTests;

public sealed class SegmentedControlHeadlessTests
{
    [AvaloniaFact]
    public void SegmentedGroup_OwnsSegmentedChromeAndInsertsDividersBetweenOptions()
    {
        var group = new SegmentedGroup();
        var first = CreateOption("Auto", "Automatic");
        var second = CreateOption("Custom", "Custom value");

        group.Options.Add(first);
        group.Options.Add(second);

        Assert.Contains("segmented", group.Classes);
        var clip = Assert.IsType<Border>(group.Child);
        Assert.Contains("segmented-clip", clip.Classes);
        var panel = Assert.IsType<StackPanel>(clip.Child);
        Assert.Equal(Orientation.Horizontal, panel.Orientation);
        Assert.Equal(3, panel.Children.Count);
        Assert.Same(first, panel.Children[0]);
        var firstDivider = Assert.IsType<Border>(panel.Children[1]);
        Assert.Contains("segmented-divider", firstDivider.Classes);
        Assert.Same(second, panel.Children[2]);

        // Growing Options after construction rebuilds dividers without touching caller options.
        var third = CreateOption("Other", "Third");
        group.Options.Add(third);
        Assert.Equal(5, panel.Children.Count);
        Assert.Equal(2, panel.Children.OfType<Border>().Count(b => b.Classes.Contains("segmented-divider")));
        Assert.Same(third, panel.Children[4]);
    }

    [AvaloniaFact]
    public void SegmentedGroup_TwoWayConverterBindingAndMutualExclusion_WorkInsideWindow()
    {
        var vm = new ChoiceViewModel { Choice = "Auto" };
        var group = new SegmentedGroup();
        var auto = CreateOption("Auto", "Automatic");
        var custom = CreateOption("Custom", "Custom value");
        auto.GroupName = "HeadlessSegmentGroup";
        custom.GroupName = "HeadlessSegmentGroup";
        BindOption(auto, vm, "Auto");
        BindOption(custom, vm, "Custom");
        group.Options.Add(auto);
        group.Options.Add(custom);

        var window = new Window { Width = 600, Height = 200, Content = group };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(auto.IsChecked);
            Assert.False(custom.IsChecked ?? true);

            custom.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Custom", vm.Choice);
            Assert.False(auto.IsChecked ?? true);

            // External model updates must flow back into RadioButtons owned via Options.
            vm.Choice = "Auto";
            Dispatcher.UIThread.RunJobs();
            Assert.True(auto.IsChecked);
            Assert.False(custom.IsChecked ?? true);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SegmentedGroup_PropagatesDisabledAndDrawsKeyboardFocusRingWithoutLayoutShift()
    {
        var group = new SegmentedGroup();
        var first = CreateOption("One", "First option");
        var second = CreateOption("Two", "Second option");
        first.GroupName = "FocusGroup";
        second.GroupName = "FocusGroup";
        group.Options.Add(first);
        group.Options.Add(second);

        var window = new Window { Width = 600, Height = 200, Content = group };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            group.IsEnabled = false;
            Dispatcher.UIThread.RunJobs();
            Assert.False(first.IsEffectivelyEnabled);
            Assert.False(second.IsEffectivelyEnabled);
            group.IsEnabled = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(first.IsEffectivelyEnabled);

            Assert.Equal("First option", AutomationProperties.GetName(first));
            var groupBounds = group.Bounds;
            Assert.True(first.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(":focus-visible", first.Classes);
            Assert.Equal(groupBounds, group.Bounds);
            var focusRing = Assert.Single(first.GetVisualDescendants().OfType<Border>(), b => b.Name == "SegmentFocus");
            Assert.Equal(255, Assert.IsAssignableFrom<ISolidColorBrush>(focusRing.BorderBrush).Color.A);
            var otherRing = Assert.Single(second.GetVisualDescendants().OfType<Border>(), b => b.Name == "SegmentFocus");
            Assert.Equal(0, Assert.IsAssignableFrom<ISolidColorBrush>(otherRing.BorderBrush).Color.A);
        }
        finally
        {
            window.Close();
        }
    }

    private static RadioButton CreateOption(string tag, string automationName)
    {
        var button = new RadioButton
        {
            Content = tag,
            Classes = { "segment-option" }
        };
        AutomationProperties.SetName(button, automationName);
        return button;
    }

    private static void BindOption(RadioButton button, ChoiceViewModel vm, string parameter) =>
        button.Bind(RadioButton.IsCheckedProperty, new Binding(nameof(ChoiceViewModel.Choice))
        {
            Source = vm,
            Converter = SegmentOptionConverter.Instance,
            ConverterParameter = parameter,
            Mode = BindingMode.TwoWay
        });

    private sealed class ChoiceViewModel : INotifyPropertyChanged
    {
        private string? choice;

        public string? Choice
        {
            get => choice;
            set
            {
                if (choice == value)
                {
                    return;
                }

                choice = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choice)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
