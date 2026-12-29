using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Automation.Peers;
using Avalonia.Data;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static SetupWizardViewModel OpenSetupWizard(TestContext context, int advanceSteps = 0, bool acceptAgreement = false)
    {
        context.Window.Show();
        context.ViewModel.Dialogs.ShowSetupWizard();
        var wizard = context.ViewModel.Dialogs.SetupWizard;
        if (acceptAgreement) AcceptAgreement(wizard);
        for (var i = 0; i < advanceSteps; i++) wizard.NextCommand.Execute(null);
        context.Flush();
        return wizard;
    }

    [AvaloniaFact]
    public void SetupWizard_AgreementStep_ShowsEmbeddedDocumentsAndGatesCheckbox()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context, advanceSteps: 2);
        Assert.True(wizard.IsAgreementStep);

        var viewer = context.Single<RemoteMarkdownView>(c => c.IsEffectivelyVisible);
        Assert.True(string.Equals(wizard.AgreementMarkdown, viewer.Markdown, StringComparison.Ordinal), "协议阅读器未绑定内嵌协议正文。");

        var checkbox = context.ByAutomationName<CheckBox>(context.ViewModel.Shell.I18n["agreementCheckbox"]);
        Assert.False(checkbox.IsEnabled);
        Assert.False(GetWizardNextButton(context.Window, context.ViewModel).IsEnabled);

        wizard.MarkAgreementRead();
        context.Flush();
        Assert.True(checkbox.IsEnabled);

        checkbox.IsChecked = true;
        context.Flush();
        Assert.True(wizard.IsAgreementAccepted);
        Assert.True(GetWizardNextButton(context.Window, context.ViewModel).IsEnabled);
    }

    [AvaloniaFact]
    public void SetupWizard_WhenShown_AppliesSettingsDefaultScheme()
    {
        using var variant = ThemeVariantSnapshot.Capture(ThemeVariant.Light);
        using var context = CreateContext();
        context.Provider.GetRequiredService<ThemeApplier>().ApplyScheme(Color.Parse("#00FF00"));
        OpenSetupWizard(context);

        var expectedPrimary = MaterialColorMapper.ToAvaloniaColor(
            MaterialSchemeGenerator.CreateScheme(Color.Parse(LauncherConstants.DefaultThemeColor), ThemeColorVariants.TonalSpot, isDark: false).Primary);
        Assert.Equal(expectedPrimary, context.ThemeColor("Launcher.Color.Primary"));
    }

    [AvaloniaFact]
    public void SetupWizard_SkipButton_RendersAsQuietTextButton()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context);
        wizard.IsAgreementAccepted = true;
        context.Flush();

        var skip = context.ByName<Button>("SkipButton");
        Assert.True(skip.IsEffectivelyVisible);
        Assert.Equal(context.ThemeColor("Launcher.Color.Transparent"), Assert.IsAssignableFrom<ISolidColorBrush>(skip.Background).Color);
        Assert.Equal(context.ThemeColor("Launcher.Color.Primary"), Assert.IsAssignableFrom<ISolidColorBrush>(skip.Foreground).Color);

        ((IPseudoClasses)skip.Classes).Set(":pointerover", true);
        context.Flush();
        Assert.Equal(context.ThemeColor("Launcher.Color.Primary.Soft"), Assert.IsAssignableFrom<ISolidColorBrush>(skip.Background).Color);
        Assert.Equal(context.ThemeColor("Launcher.Color.Primary"), Assert.IsAssignableFrom<ISolidColorBrush>(skip.Foreground).Color);
    }

    [AvaloniaFact]
    public void SetupWizard_AgreementScroll_ReachingBottomEnablesCheckbox()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context, advanceSteps: 2);
        Assert.True(wizard.IsAgreementStep);
        Assert.False(wizard.HasReadAgreement);

        var scroll = context.ByName<ScrollViewer>("AgreementScrollViewer");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height, "协议正文需在视口内溢出，才能验证“滚动到底”门禁。");

        scroll.Offset = new Vector(0, scroll.Extent.Height);
        context.Flush();
        Assert.True(wizard.HasReadAgreement);
    }

    [AvaloniaFact]
    public void SetupWizard_InJapaneseAtMinimumWindowSize_KeepsScrollableContentAndNavigationReachable()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        OpenSetupWizard(context);
        context.ViewModel.Shell.ApplyLanguage(LauncherLanguages.Japanese, hasSnapshot: false);
        context.Flush();

        var content = context.Single<SetupWizardOverlay>().GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Classes.Contains("scroll-pad"));
        var next = GetWizardNextButton(context.Window, context.ViewModel);
        Assert.True(content.IsEffectivelyVisible);
        Assert.True(content.Viewport.Height > 0);
        Assert.True(next.IsEffectivelyVisible);
        AssertControlInsideWindow(next, context.Window);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenGamePathStatusChanges_UpdatesStatusLineAndNextAvailability()
    {
        using var context = CreateContext();
        context.ShowAndFlush();
        var wizard = OpenSetupWizard(context);
        Assert.True(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.True(wizard.IsFirstStep);

        var installationBasePath = Path.Combine(context.Directory.Path, "available-installation");
        wizard.GamePath = installationBasePath;
        AcceptAgreement(wizard);
        for (var i = 0; i < 3; i++) wizard.NextCommand.Execute(null);
        context.Flush();
        Assert.Equal(3, wizard.Step);
        Assert.Equal(installationBasePath, wizard.GamePath);
        Assert.True(GetWizardGamePathStatus(context.Window).IsEffectivelyVisible);

        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        context.Flush();
        var statusLine = GetWizardGamePathStatus(context.Window);
        var nextButton = GetWizardNextButton(context.Window, context.ViewModel);
        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePathAvailable"], statusLine.Text);
        Assert.True(wizard.CanGoNext);
        Assert.True(nextButton.IsEnabled);

        var corruptedPath = new GameInstallationPath(LauncherProfiles.BlueArchiveJapan).NormalizeGamePath(
            Path.Combine(context.Directory.Path, "corrupted-installation"));
        Directory.CreateDirectory(corruptedPath);
        await File.WriteAllTextAsync(Path.Combine(corruptedPath, LauncherPaths.ManifestFileName), "{}");
        wizard.GamePath = corruptedPath;
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.CorruptedInstallation);
        context.Flush();

        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePathCorrupted"], statusLine.Text);
        Assert.False(wizard.CanGoNext);
        Assert.False(nextButton.IsEnabled);

        wizard.NextCommand.Execute(null);
        context.Flush();
        Assert.Equal(3, wizard.Step);
    }

    [AvaloniaFact]
    public async Task SetupWizard_ReviewList_EditButtonsNavigateToTheirSteps()
    {
        using var context = CreateContext();
        context.ViewModel.Dialogs.SetupWizard.GamePath = Path.Combine(context.Directory.Path, "available-installation");
        var wizard = OpenSetupWizard(context, advanceSteps: 3, acceptAgreement: true);
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        await AdvanceWizardToLastStepAsync(context, wizard, TimeSpan.FromSeconds(5));

        var editButtons = context.All<Button>().Where(c => c.Classes.Contains("wizard-summary-edit")).ToArray();
        Assert.Equal(4, editButtons.Length);
        Assert.All(editButtons, b => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b))));

        int[] expectedSteps = [1, 4, 3, 5];
        for (var index = 0; index < expectedSteps.Length; index++)
        {
            var editButton = context.All<Button>().Where(c => c.Classes.Contains("wizard-summary-edit")).ElementAt(index);
            new ButtonAutomationPeer(editButton).Invoke();
            context.Flush();
            Assert.Equal(expectedSteps[index], wizard.Step);
            await AdvanceWizardToLastStepAsync(context, wizard, TimeSpan.FromSeconds(10));
        }
    }

    private static async Task AdvanceWizardToLastStepAsync(TestContext context, SetupWizardViewModel wizard, TimeSpan timeout)
    {
        var startedAt = Stopwatch.GetTimestamp();
        while (!wizard.IsLastStep)
        {
            if (Stopwatch.GetElapsedTime(startedAt) >= timeout)
                Assert.Fail($"向导未在 {timeout.TotalSeconds:0} 秒预算内推进到最后一步。");
            if (wizard.Step == 3)
                await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
            wizard.NextCommand.Execute(null);
            context.Flush();
        }
        context.Flush();
    }

    [AvaloniaFact]
    public void SetupWizard_RadioChoices_KeepGroupsIndependent()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context);
        wizard.Step = 4;
        context.Flush();

        var cafe = context.ByAutomationName<RadioButton>(context.ViewModel.Shell.I18n["downloadSourceCafe"]);
        var official = context.ByAutomationName<RadioButton>(context.ViewModel.Shell.I18n["downloadSourceOfficial"]);
        official.IsChecked = true;
        context.Flush();
        Assert.True(wizard.IsPatchUrlGroupOfficial);
        Assert.False(wizard.IsPatchUrlGroupCafe);
        Assert.False(cafe.IsChecked);
        Assert.True(official.IsChecked);

        wizard.NextCommand.Execute(null);
        context.Flush();

        var auto = context.ByAutomationName<RadioButton>(context.ViewModel.Shell.I18n["proxyAuto"]);
        var direct = context.ByAutomationName<RadioButton>(context.ViewModel.Shell.I18n["proxyDirect"]);
        var system = context.ByAutomationName<RadioButton>(context.ViewModel.Shell.I18n["proxySystem"]);
        direct.IsChecked = true;
        context.Flush();
        Assert.True(wizard.IsProxyDirect);
        Assert.False(wizard.IsProxySystem);
        Assert.True(wizard.IsPatchUrlGroupOfficial);
        Assert.False(auto.IsChecked);
        Assert.True(direct.IsChecked);
        Assert.False(system.IsChecked);

        system.IsChecked = true;
        context.Flush();
        Assert.True(wizard.IsProxySystem);
        Assert.False(wizard.IsProxyAuto);
        Assert.False(wizard.IsProxyDirect);
        Assert.True(system.IsChecked);
    }

    [AvaloniaFact]
    public void SetupWizard_OptionRows_StretchToAlignRadioCircles()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context);
        wizard.Step = 4;
        context.Flush();

        var radios = context.All<RadioButton>().Where(c => c.Classes.Contains("wizard-option") && c.IsEffectivelyVisible).ToList();
        Assert.Equal(2, radios.Count);
        Assert.All(radios, r => Assert.Equal(radios[0].Bounds.Width, r.Bounds.Width));
        Assert.All(radios, r => Assert.Equal(radios[0].Bounds.X, r.Bounds.X));

        var circles = radios.Select(r => r.GetVisualDescendants().OfType<Border>().First(c => c.Name == "WizardRadioRing")).ToList();
        Assert.Equal(
            radios[0].TranslatePoint(circles[0].Bounds.Position, radios[0])!.Value.X,
            radios[1].TranslatePoint(circles[1].Bounds.Position, radios[1])!.Value.X);
        Assert.All(circles, c => { Assert.Equal(new Size(20, 20), c.Bounds.Size); Assert.Equal(new Thickness(2), c.BorderThickness); });

        var dots = radios.Select(r => r.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "WizardRadioDot")).ToList();
        radios[1].IsChecked = true;
        context.Flush();
        Assert.False(dots[0].IsVisible);
        Assert.True(dots[1].IsVisible);
        Assert.Equal(circles[1].Bounds.Center, dots[1].Bounds.Center);
    }

    private static List<Panel> GetWizardSteps(TestContext context) =>
        context.Window.GetVisualDescendants().First(c => c.Classes.Contains("setup-wizard-overlay"))
            .GetVisualDescendants().OfType<Panel>().Where(c => c.Classes.Contains("wizard-step")).ToList();

    [AvaloniaFact]
    public void SetupWizard_StepSwitch_LeavesOnlyFinalStepVisible()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        var wizard = OpenSetupWizard(context);
        var steps = GetWizardSteps(context);
        Assert.Equal(7, steps.Count);

        foreach (var stepIndex in new[] { 3, 1, 4, 5 })
        {
            wizard.Step = stepIndex;
            context.Flush();
            var visibleStep = Assert.Single(steps, c => c.IsVisible);
            Assert.Equal(stepIndex, steps.IndexOf(visibleStep));
            Assert.Equal(1d, visibleStep.Opacity);
            Assert.Equal(0d, Assert.IsType<TranslateTransform>(visibleStep.RenderTransform).X);
        }
    }

    [AvaloniaFact]
    public async Task SetupWizard_StepSwitchWithMotion_SequentialSwapSettlesOnFinalStep()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        var wizard = OpenSetupWizard(context);
        var steps = GetWizardSteps(context);
        Assert.Equal(7, steps.Count);

        foreach (var stepIndex in new[] { 2, 0, 4, 5 })
        {
            await AssertEntranceIsAnimatedAsync(wizard, steps, stepIndex);
            var visibleStep = Assert.Single(steps, c => c.IsVisible);
            Assert.Equal(stepIndex, steps.IndexOf(visibleStep));
            Assert.Equal(1d, visibleStep.Opacity);
        }
    }

    [AvaloniaFact]
    public async Task SetupWizard_StepRevertedMidTransition_SettlesContentAndChromeOnModelStep()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = false;
        var wizard = OpenSetupWizard(context);
        var overlay = context.Single<SetupWizardOverlay>();
        var steps = overlay.GetVisualDescendants().OfType<Panel>().Where(c => c.Classes.Contains("wizard-step")).ToList();
        Assert.Equal(7, steps.Count);

        await Dispatcher.UIThread.InvokeAsync(() => { wizard.Step = 2; wizard.Step = 0; });
        await WaitUntilStepSettledAsync(steps, 0, "回退后的步骤 0");
        await Task.Delay(MotionTokens.SpatialDuration * 2 + MotionTokens.FasterDuration);
        await Dispatcher.UIThread.InvokeAsync(() => { });

        var visible = Assert.Single(steps, c => c.IsVisible);
        Assert.Equal(0, steps.IndexOf(visible));
        Assert.Equal(1d, visible.Opacity);
        Assert.Equal(0d, Assert.IsType<TranslateTransform>(visible.RenderTransform).X);
        Assert.Equal(wizard.StepProgress, overlay.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == "StepProgressText").Text);
        Assert.Equal(wizard.CanGoPrevious, overlay.GetVisualDescendants().OfType<Button>().Single(c => c.Name == "PreviousButton").IsVisible);
    }

    private static async Task AssertEntranceIsAnimatedAsync(SetupWizardViewModel wizard, List<Panel> steps, int stepIndex)
    {
        var sawFade = false;
        var sawSlide = false;
        void Observe(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Priority != BindingPriority.Animation) return;
            if (e.Property == Visual.OpacityProperty && e.NewValue is double opacity && opacity < 0.95) sawFade = true;
            if (e.Property == TranslateTransform.XProperty && e.NewValue is double x && Math.Abs(x) > 0.5) sawSlide = true;
        }

        var target = steps[stepIndex];
        var transform = Assert.IsType<TranslateTransform>(target.RenderTransform);
        target.PropertyChanged += Observe;
        transform.PropertyChanged += Observe;
        try
        {
            wizard.Step = stepIndex;
            await WaitUntilStepSettledAsync(steps, stepIndex, $"步骤 {stepIndex}");
        }
        finally
        {
            target.PropertyChanged -= Observe;
            transform.PropertyChanged -= Observe;
        }

        Assert.True(sawFade && sawSlide,
            $"步骤 {stepIndex} 的入场未由过渡机制承载（fade={sawFade} slide={sawSlide}），未观察到 Animation 优先级的非终值写入，疑似瞬切换面回归。");
    }

    private static Task WaitUntilStepSettledAsync(List<Panel> steps, int stepIndex, string phase) =>
        HeadlessTestHost.WaitUntilAsync(() =>
        {
            var panel = steps[stepIndex];
            return panel.IsVisible && panel.Opacity == 1d && panel.RenderTransform is TranslateTransform t && t.X == 0d;
        }, TimeSpan.FromSeconds(5), $"{phase} 的入场动画");

    [AvaloniaFact]
    public void SetupWizard_StepSwitch_ResetsScrollToTop()
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context);
        var scroll = context.Window.GetVisualDescendants().First(c => c.Classes.Contains("setup-wizard-overlay"))
            .GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Classes.Contains("scroll-pad"));
        scroll.MaxHeight = 120;
        context.Flush();
        scroll.Offset = new Vector(0, 80);
        context.Flush();
        Assert.True(scroll.Offset.Y > 0, "测试前置：内容需在压缩视口内溢出以产生非零滚动偏移。");

        wizard.Step = 5;
        context.Flush();
        Assert.Equal(0d, scroll.Offset.Y);
    }

    [AvaloniaTheory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public async Task SetupWizard_WhenLanguageChanges_LocalizesStatusLineAndStepTitle(string language)
    {
        using var context = CreateContext();
        context.ViewModel.Dialogs.SetupWizard.GamePath = Path.Combine(context.Directory.Path, "available-installation");
        var wizard = OpenSetupWizard(context);
        wizard.Language = language;
        context.Flush();
        AcceptAgreement(wizard);
        for (var i = 0; i < 3; i++) wizard.NextCommand.Execute(null);
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        context.Flush();

        var statusLine = GetWizardGamePathStatus(context.Window);
        var stepHeadline = context.Single<TextBlock>(c => c.Classes.Contains("wizard-step-title") && c.IsEffectivelyVisible);
        var progress = context.Single<TextBlock>(c => c.Text == wizard.StepProgress && c.IsEffectivelyVisible);

        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePathAvailable"], statusLine.Text);
        Assert.Equal(statusLine.Text, AutomationProperties.GetName(statusLine));
        Assert.Equal(context.ViewModel.Shell.I18n["setupWizardGamePath"], stepHeadline.Text);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.InvariantCulture, context.ViewModel.Shell.I18n["setupWizardStepProgress"], 4, 7), progress.Text);
    }

    [AvaloniaTheory]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void SetupWizard_WhenLanguageChangesAtLanguageStep_RefreshesStepCounter(string language)
    {
        using var context = CreateContext();
        var wizard = OpenSetupWizard(context);
        wizard.Language = language;
        context.Flush();

        Assert.Equal(
            string.Format(System.Globalization.CultureInfo.InvariantCulture, context.ViewModel.Shell.I18n["setupWizardStepProgress"], 1, 7),
            context.ByName<TextBlock>("StepProgressText").Text);
        Assert.Equal(0, wizard.Step);
    }

    [AvaloniaFact]
    public void SetupWizard_WhenEscapeIsPressed_RequiresExitConfirmation()
    {
        using var context = CreateContext();
        OpenSetupWizard(context);

        Assert.True(context.ViewModel.TryHandleEscape());
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.True(context.ViewModel.Dialogs.SetupWizardExitConfirm.IsVisible);

        Assert.True(context.ViewModel.TryHandleEscape());
        context.Flush();
        Assert.True(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.False(context.ViewModel.Dialogs.SetupWizardExitConfirm.IsVisible);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenExitIsConfirmed_AppliesSkipAndClosesWizard()
    {
        using var context = CreateContext();
        OpenSetupWizard(context, acceptAgreement: true);
        context.ViewModel.TryHandleEscape();
        context.Flush();

        await context.ViewModel.Dialogs.SetupWizardExitConfirm.ConfirmCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.SetupWizardExitConfirm.IsVisible);
        Assert.False(context.ViewModel.Dialogs.IsSetupWizardVisible);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenSkipped_HidesOverlay()
    {
        using var context = CreateContext();
        LauncherSettings? applied = null;
        context.ViewModel.Dialogs.SetupWizard.SettingsApplied += settings =>
        {
            applied = settings;
            context.ViewModel.Dialogs.IsSetupWizardVisible = false;
            return Task.CompletedTask;
        };
        var wizard = OpenSetupWizard(context, acceptAgreement: true);

        await wizard.SkipCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.NotNull(applied);
        Assert.Equal("auto", applied!.Language);
        Assert.Equal(LauncherAgreement.CurrentVersion, applied.AcceptedAgreementVersion);
    }

    [AvaloniaFact]
    public async Task SetupWizard_WhenCompleted_BuildsSettingsAndHidesOverlay()
    {
        using var context = CreateContext();
        LauncherSettings? applied = null;
        context.ViewModel.Dialogs.SetupWizard.SettingsApplied += settings =>
        {
            applied = settings;
            context.ViewModel.Dialogs.IsSetupWizardVisible = false;
            return Task.CompletedTask;
        };
        var wizard = OpenSetupWizard(context, advanceSteps: 3, acceptAgreement: true);

        wizard.GamePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "YostarGames", "BlueArchive_JP");
        await WaitForGamePathStatusAsync(wizard, SetupWizardGamePathStatus.AvailableForInstallation);
        for (var i = 0; i < 3; i++) { wizard.NextCommand.Execute(null); context.Flush(); }
        Assert.True(wizard.IsLastStep);

        await wizard.CompleteCommand.ExecuteAsync(null);
        context.Flush();
        Assert.False(context.ViewModel.Dialogs.IsSetupWizardVisible);
        Assert.NotNull(applied);
        Assert.Contains(@"BlueArchive_JP", applied!.GamePath);
        Assert.Equal(LauncherAgreement.CurrentVersion, applied.AcceptedAgreementVersion);
    }

    [AvaloniaFact]
    public void SetupWizardOverlay_DetachReattachAndAgreementRead_ManageSubscriptionsWithoutLeaks()
    {
        using var context = CreateContext();
        context.ViewModel.IsMotionReduced = true;
        context.ViewModel.Dialogs.ShowSetupWizard();
        var wizard = context.ViewModel.Dialogs.SetupWizard;
        wizard.Step = 0;

        var overlay = new SetupWizardOverlay { DataContext = context.ViewModel };
        Assert.False(overlay.IsAgreementLayoutSubscribed);

        var host = new Window { Width = 960, Height = 640, Content = overlay };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            // 非协议步骤不订阅 LayoutUpdated。
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            // 进入未读协议步骤后订阅 LayoutUpdated；离开后立即退订。
            wizard.Step = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.False(wizard.HasReadAgreement);
            Assert.True(overlay.IsAgreementLayoutSubscribed);

            wizard.Step = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            // 再次进入未读协议步骤后重新订阅；从视觉树卸载时应解除所有订阅。
            wizard.Step = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsAgreementLayoutSubscribed);

            var step2 = overlay.FindControl<Control>("WizardStep2")!;
            var step4 = overlay.FindControl<Control>("WizardStep4")!;
            Assert.True(step2.IsVisible);

            host.Content = null;
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            // 卸载后 ViewModel 步骤变更不得再驱动已卸载视图。
            wizard.Step = 4;
            Dispatcher.UIThread.RunJobs();
            Assert.True(step2.IsVisible);
            Assert.False(step4.IsVisible);

            // 重新挂载后同步当前步骤并恢复响应，且不重复订阅。
            host.Content = overlay;
            Dispatcher.UIThread.RunJobs();
            Assert.True(step4.IsVisible);
            Assert.False(overlay.IsAgreementLayoutSubscribed);

            wizard.Step = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.True(overlay.IsAgreementLayoutSubscribed);

            // 协议标记已读后立即退订 LayoutUpdated。
            wizard.MarkAgreementRead();
            Dispatcher.UIThread.RunJobs();
            Assert.False(overlay.IsAgreementLayoutSubscribed);
        }
        finally
        {
            host.Close();
        }
    }

    private static void AcceptAgreement(SetupWizardViewModel wizard) { wizard.MarkAgreementRead(); wizard.IsAgreementAccepted = true; }

    private static TextBlock GetWizardGamePathStatus(MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Classes.Contains("wizard-game-path-status"));

    private static Button GetWizardNextButton(MainWindow window, MainWindowViewModel viewModel) =>
        window.GetVisualDescendants().OfType<Button>().Single(c => ReferenceEquals(c.Command, viewModel.Dialogs.SetupWizard.NextCommand));

    private static async Task WaitForGamePathStatusAsync(SetupWizardViewModel viewModel, SetupWizardGamePathStatus expectedStatus)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(SetupWizardViewModel.GamePathStatus) && viewModel.GamePathStatus == expectedStatus)
                completion.TrySetResult();
        };
        viewModel.PropertyChanged += handler;
        try
        {
            if (viewModel.GamePathStatus != expectedStatus)
                await completion.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { viewModel.PropertyChanged -= handler; }
    }
}
