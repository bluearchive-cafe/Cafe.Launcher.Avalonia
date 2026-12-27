namespace Cafe.Launcher.Tests;

// Motion contracts: conditional enter/exit animations, MotionVisibility-driven
// overlays, and transform placement inside the single operation task container.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void ToastMotionAnimation_IsEnabledOnlyByRootMotionPreference()
    {
        var overlayText = File.ReadAllText(TestRepository.FromPresentationRoot("Views/MainWindowToastOverlay.axaml"));
        Assert.Contains("Classes.motion-enabled=\"{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).IsMotionEnabled}\"", overlayText, StringComparison.Ordinal);

        var overlay = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        var controlsNs = overlay.Root?.GetNamespaceOfPrefix("controls");
        Assert.NotNull(controlsNs);
        var toastCard = FindSingle(overlay, "Border", "toast-card");
        AssertAttributes(toastCard, ("Classes.motion-exit", "{Binding IsExiting}"), ("Classes.motion-enter", null));
        Assert.Equal("True", toastCard.Attribute(controlsNs + "MotionEntrance.IsTriggered")?.Value);

        var document = LoadPresentationXaml("Views/Styles/Toast.axaml");
        var toastStyles = document.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute("Selector")?.Value?.StartsWith("Border.toast-card", StringComparison.Ordinal) == true)
            .ToList();
        var baseStyle = Assert.Single(toastStyles, s => s.Attribute("Selector")?.Value == "Border.toast-card");
        var enterStyle = Assert.Single(toastStyles, s => s.Attribute("Selector")?.Value == "Border.toast-card.motion-enabled.motion-enter:not(.motion-exit)");
        var exitStyle = Assert.Single(toastStyles, s => s.Attribute("Selector")?.Value == "Border.toast-card.motion-enabled.motion-exit");

        Assert.DoesNotContain(baseStyle.Elements(), e => e.Name.LocalName == "Style.Animations");
        Assert.Contains(enterStyle.Elements(), e => e.Name.LocalName == "Style.Animations");
        Assert.Contains(exitStyle.Elements(), e => e.Name.LocalName == "Style.Animations");

        var enterAnimations = enterStyle.Descendants().Where(e => e.Name.LocalName == "Animation").ToList();
        Assert.Equal(2, enterAnimations.Count);
        foreach (var anim in enterAnimations)
            AssertAttributes(anim, ("Duration", "{x:Static helpers:MotionTokens.FastDuration}"), ("FillMode", "Forward"), ("Delay", null));

        var opacityKeyFrames = GetAnimationKeyFrames(Assert.Single(enterAnimations, a => a.Attribute("Easing")?.Value == "{StaticResource Launcher.Motion.Easing.Enter}"));
        AssertAnimationProperty(opacityKeyFrames, "Opacity", "0", "1");
        Assert.DoesNotContain(opacityKeyFrames.SelectMany(p => p.Value.Elements()), e => e.Attribute("Property")?.Value == "TranslateTransform.X");

        var slideKeyFrames = GetAnimationKeyFrames(Assert.Single(enterAnimations, a => a.Attribute("Easing")?.Value == "{StaticResource Launcher.Motion.Easing.PointToPoint}"));
        AssertAnimationProperty(slideKeyFrames, "TranslateTransform.X", "{StaticResource Launcher.Motion.Offset.Toast}", "0");
        Assert.DoesNotContain(slideKeyFrames.SelectMany(p => p.Value.Elements()), e => e.Attribute("Property")?.Value == "Opacity");

        AssertExitMotionAnimation(document, "Border.toast-card.motion-enabled.motion-exit",
            expectedEndOffset: "{StaticResource Launcher.Motion.Offset.Toast}", expectedEndAxis: "TranslateTransform.X");
    }

    [Fact]
    public void ToastStack_UsesRootMotionPreference()
    {
        var document = LoadPresentationXaml("Views/MainWindowToastOverlay.axaml");
        var controlsNs = document.Root?.GetNamespaceOfPrefix("controls");
        Assert.NotNull(controlsNs);
        var toastList = FindSingle(document, "StackPanel", "toast-list");
        Assert.Equal("{Binding #ToastOverlayRoot.((vm:MainWindowViewModel)DataContext).IsMotionEnabled}",
            toastList.Attribute(controlsNs! + "ToastStackMotion.IsEnabled")?.Value);
    }

    [Fact]
    public void CoreMotionStyles_DefineExactConditionalAnimations()
    {
        var document = LoadPresentationXaml("Views/MainWindow.Styles.axaml");

        AssertOverlayBrushAnimation(document, "Grid.motion-overlay.motion-enabled.motion-enter", "{x:Static helpers:MotionTokens.FastDuration}");
        AssertMotionAnimation(document, "Grid.motion-shell.motion-enabled.motion-enter", "{x:Static helpers:MotionTokens.FastDuration}", expectedStartOffset: null);
        AssertMotionAnimation(document, "Grid.motion-overlay.motion-enabled.motion-enter > Border.motion-surface", "{x:Static helpers:MotionTokens.NormalDuration}", expectedStartOffset: "{StaticResource Launcher.Motion.Offset.Surface}", expectsOpacity: false);
        AssertMotionAnimation(document, ":is(UserControl).motion-content.motion-enabled.motion-enter", "{x:Static helpers:MotionTokens.FastDuration}", expectedStartOffset: null);
        AssertMotionAnimation(document, "StackPanel.motion-content.motion-enabled.motion-enter", "{x:Static helpers:MotionTokens.FastDuration}", expectedStartOffset: null);
        AssertMotionAnimation(document, "Border.motion-bottom.motion-enabled.motion-enter", "{x:Static helpers:MotionTokens.NormalDuration}", expectedStartOffset: "{StaticResource Launcher.Motion.Offset.Bottom}");
        AssertOverlayBrushExitAnimation(document, "Grid.motion-overlay.motion-enabled.motion-exit");
        AssertExitMotionAnimation(document, "Grid.motion-overlay.motion-enabled.motion-exit > Border.motion-surface", expectedEndOffset: "{StaticResource Launcher.Motion.Offset.Surface}", expectsOpacity: false);

        var styles = new[] { document, LoadPresentationXaml("Views/Styles/Settings.axaml") }
            .SelectMany(d => d.Descendants())
            .Where(e => e.Name.LocalName == "Style")
            .ToList();
        foreach (var removed in new[]
        {
            "Grid.motion-overlay.motion-enabled.motion-enter > Border.motion-surface > Grid.motion-surface-content",
            "Grid.motion-overlay.motion-enabled.motion-exit > Border.motion-surface > Grid.motion-surface-content"
        })
            Assert.DoesNotContain(styles, s => s.Attribute("Selector")?.Value == removed);

        foreach (var selector in new[] { "Grid.motion-overlay", "Border.motion-surface", ":is(UserControl).motion-content", "StackPanel.motion-content", "Border.motion-bottom" })
        {
            var style = styles.Single(s => s.Attribute("Selector")?.Value == selector);
            Assert.DoesNotContain(style.Elements(), e => e.Name.LocalName == "Style.Animations");
        }

        var navItemTheme = GetControlTheme(LoadPresentationXaml("Views/MainWindow.Styles.axaml"), "Launcher.Component.Settings.NavItem.Theme");
        Assert.DoesNotContain(navItemTheme.Descendants(), e => e.Name.LocalName == "Style.Animations");
    }

    [Fact]
    public void CoreMotionOverlays_UseMotionVisibilityWithoutDirectVisibilityBindings()
    {
        var overlays = new List<(string File, XElement Element, XNamespace ControlsNamespace)>();
        foreach (var path in FindXamlFiles("Views", SearchOption.TopDirectoryOnly))
        {
            var document = LoadPresentationXaml(path);
            var targets = document.Descendants().Where(e => HasClass(e, "motion-overlay")).ToArray();
            if (targets.Length == 0) continue;

            var controlsNs = document.Root?.GetNamespaceOfPrefix("controls");
            Assert.NotNull(controlsNs);
            overlays.AddRange(targets.Select(e => (path, e, controlsNs)));
        }

        Assert.Equal(
            new[]
            {
                "Views/GameTaskDialog.axaml",
                "Views/MainWindowDialogsOverlay.axaml",
                "Views/MainWindowLogExportOverlay.axaml", "Views/MainWindowLogViewerOverlay.axaml",
                "Views/MainWindowPlayTimeReportOverlay.axaml", "Views/MainWindowSettingsOverlay.axaml",
                "Views/ResourcePanelOverlay.axaml",
                "Views/SetupWizardOverlay.axaml", "Views/UninstallDialog.axaml"
            },
            overlays.Select(o => o.File).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.Equal(10, overlays.Count);

        Assert.All(overlays, overlay =>
        {
            var el = overlay.Element;
            AssertAttributes(el, ("Classes.motion-enabled", "{Binding IsMotionEnabled}"), ("IsVisible", null), ("Classes.motion-enter", null));
            Assert.Equal("{Binding IsMotionEnabled}", el.Attribute(overlay.ControlsNamespace + "MotionVisibility.IsMotionEnabled")?.Value);
            Assert.StartsWith("{Binding ", el.Attribute(overlay.ControlsNamespace + "MotionVisibility.IsOpen")?.Value);
            var surface = el.Elements().First();
            Assert.True(HasClass(surface, "motion-surface"));
            if (surface.Name.LocalName != "DialogSurface") AssertHasLocalTranslateTransform(surface);
        });

        var firstSurface = new Cafe.Launcher.UI.Controls.DialogSurface();
        var secondSurface = new Cafe.Launcher.UI.Controls.DialogSurface();
        Assert.IsType<Avalonia.Media.TranslateTransform>(firstSurface.RenderTransform);
        Assert.IsType<Avalonia.Media.TranslateTransform>(secondSurface.RenderTransform);
        Assert.NotSame(firstSurface.RenderTransform, secondSurface.RenderTransform);

        var settings = LoadPresentationXaml("Views/MainWindowSettingsOverlay.axaml");
        var settingsControlsNs = settings.Root?.GetNamespaceOfPrefix("controls");
        Assert.NotNull(settingsControlsNs);
        var contentTargets = settings.Descendants().Where(e => HasClass(e, "motion-content")).ToList();
        Assert.Equal(6, contentTargets.Count);
        Assert.All(contentTargets, el =>
        {
            AssertAttributes(el, ("Classes.motion-enabled", "{Binding IsMotionEnabled}"), ("Classes.motion-enter", null), ("RenderTransform", null));
            Assert.Equal(el.Attribute("IsVisible")?.Value, el.Attribute(settingsControlsNs + "MotionEntrance.IsTriggered")?.Value);
        });

        var mainWindow = LoadPresentationXaml("Views/MainWindow.axaml");
        var operationSurface = Assert.Single(mainWindow.Descendants(), e => HasClass(e, "motion-bottom"));
        Assert.Equal("OperationSurface", operationSurface.Attributes().Single(a => a.Name.LocalName == "Name" && a.Name.NamespaceName.EndsWith("/2006/xaml", StringComparison.Ordinal)).Value);
        AssertAttributes(operationSurface, ("Classes.motion-enabled", "{Binding IsMotionEnabled}"), ("Classes.motion-enter", null), ("IsVisible", null));
        Assert.True(HasClass(operationSurface, "motion-enter"));
        AssertHasLocalTranslateTransform(operationSurface);
    }

    [Fact]
    public void MainWindow_OperationSurface_ContainsOnePersistentPanel()
    {
        var surface = Assert.Single(LoadPresentationXaml("Views/MainWindow.axaml").Descendants(), e => HasClass(e, "operation-surface"));
        var panel = Assert.Single(surface.Descendants(), e => HasClass(e, "bottom-panel"));
        Assert.True(HasClass(panel, "control-panel"));
        AssertAttributes(panel, ("IsVisible", null), ("Classes.motion-enter", null));
        AssertHasLocalTranslateTransform(surface);
    }
}
