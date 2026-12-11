using Avalonia.Controls.Presenters;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task UpdateDialog_WhenNotesLoad_ShowsStatusAndKeepsMinimumSize(bool failed, bool minimumWindow)
    {
        using var context = CreateContext();
        if (minimumWindow) context.SetSize(context.Window.MinWidth, context.Window.MinHeight);
        context.Window.Show();
        var dialogs = context.ViewModel.Dialogs;
        dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.Available);
        var service = new ControlledReleaseNotesService();
        var loading = dialogs.LauncherUpdate.LoadReleaseNotesAsync(service);
        context.Flush();

        var viewer = context.Single<RemoteMarkdownView>();
        var surface = viewer.GetVisualAncestors().OfType<DialogSurface>().Single();
        var loadingText = context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateReleaseNotesLoading];
        Assert.Contains(surface.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == loadingText);
        Assert.False(viewer.IsEffectivelyVisible);
        Assert.True(surface.Bounds.Width >= 480);
        Assert.True(surface.Bounds.Height >= 320);
        Assert.True(surface.Bounds.Width <= context.Window.Bounds.Width);
        Assert.True(surface.Bounds.Height <= context.Window.Bounds.Height);

        service.Result.SetResult(failed ? "" : "## Loaded notes");
        await loading;
        context.Flush();

        Assert.Equal(!failed, viewer.IsEffectivelyVisible);
        Assert.DoesNotContain(surface.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == loadingText);
        var failureText = context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateReleaseNotesFailed];
        Assert.Equal(failed, surface.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == failureText));
        var primary = surface.GetVisualDescendants().OfType<Button>().Single(b =>
            b.IsEffectivelyVisible && ReferenceEquals(b.Command, dialogs.LauncherUpdate.ConfirmCommand));
        Assert.True(primary.IsEnabled);
        Assert.True(surface.Bounds.Height >= 320);
        Assert.True(primary.TranslatePoint(default, context.Window)!.Value.Y + primary.Bounds.Height <= context.Window.Bounds.Height);
    }

    private sealed class ControlledReleaseNotesService : ILauncherUpdateService
    {
        public TaskCompletionSource<string> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<LauncherUpdateCheckResult> CheckForUpdateAsync(string updateChannel, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> LoadReleaseNotesAsync(string version, CancellationToken cancellationToken = default) => Result.Task;
    }

    [AvaloniaFact]
    public async Task UpdateDialog_WithBanner_UsesImageCacheAndReleasesImagesWhenClosed()
    {
        byte[] bytes = [];
        var transport = new StubRemoteHttpTransport(_ => bytes);
        using var context = CreateContext(configure: services => services.AddSingleton<IRemoteHttpTransport>(transport));
        var bannerPath = context.Directory.Sub("release-banner.png");
        HeadlessTestHost.WriteSolidPng(bannerPath, Brushes.Blue, 1024, 576);
        bytes = File.ReadAllBytes(bannerPath);
        const string markdown = "![Banner](https://example.com/banner.png)\n\n[Details](https://example.com/release)";

        context.ViewModel.Dialogs.LauncherUpdate.Show("1.4.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported, releaseNotes: markdown);
        context.Window.Show();
        var viewer = Assert.Single(context.All<RemoteMarkdownView>());
        await HeadlessTestHost.WaitUntilAsync(() => viewer.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null), TimeSpan.FromSeconds(5));
        Assert.NotNull(viewer.ImageLoader);
        Assert.True(viewer.IsDocumentActive);
        var firstImage = Assert.Single(viewer.GetVisualDescendants().OfType<Image>());
        var firstBitmap = Assert.IsType<Bitmap>(firstImage.Source);

        context.ViewModel.Dialogs.LauncherUpdate.CancelCommand.Execute(null);
        await HeadlessTestHost.WaitUntilAsync(() => !viewer.IsDocumentActive, TimeSpan.FromSeconds(5));
        Assert.Null(viewer.Content);
        Assert.Null(firstImage.Source);

        context.ViewModel.Dialogs.LauncherUpdate.Show("1.4.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported, releaseNotes: markdown);
        await HeadlessTestHost.WaitUntilAsync(() => viewer.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null), TimeSpan.FromSeconds(5));
        var reopenedBitmap = Assert.IsType<Bitmap>(Assert.Single(viewer.GetVisualDescendants().OfType<Image>()).Source);
        Assert.NotSame(firstBitmap, reopenedBitmap);
        Assert.Equal(new Size(1024, 576), reopenedBitmap.Size);
        Assert.Equal(markdown, viewer.Markdown);
        Assert.Equal(new[] { new Uri("https://example.com/banner.png") }, transport.RequestedUris);
    }

    [AvaloniaFact]
    public void UpdateDialog_WhenClosingWithMotion_KeepsReleaseNotesVisibleDuringExit()
    {
        var originalDuration = AnimationTimings.ExitAnimationDuration;
        try
        {
            AnimationTimings.ExitAnimationDuration = Timeout.InfiniteTimeSpan;
            using var context = CreateContext();
            context.ViewModel.IsMotionReduced = false;
            context.Window.Show();
            context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported, releaseNotes: "## 更新内容");
            context.Flush();

            var viewer = context.Single<RemoteMarkdownView>();
            var overlay = viewer.GetVisualAncestors().OfType<Grid>().First(g => g.Classes.Contains("motion-overlay"));
            Assert.True(viewer.IsEffectivelyVisible);
            Assert.True(MotionVisibility.GetIsOpen(overlay));

            try
            {
                context.ViewModel.Dialogs.LauncherUpdate.CancelCommand.Execute(null);
                context.Flush();
                Assert.False(MotionVisibility.GetIsOpen(overlay));
                Assert.True(overlay.IsVisible);
                Assert.Contains("motion-exit", overlay.Classes);
                Assert.True(viewer.IsEffectivelyVisible);
                Assert.Equal("## 更新内容", viewer.Markdown);
            }
            finally
            {
                context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported, releaseNotes: "## 更新内容");
            }
        }
        finally { AnimationTimings.ExitAnimationDuration = originalDuration; }
    }

    [AvaloniaFact]
    public void UpdateDialog_WhenThisHostHasNoInAppPath_ExplainsTheReleasePageHandOff()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.HelperMissing);
        context.Flush();

        var expectedNotice = context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateInAppUnavailableHelper];
        var notice = context.Single<Border>(b => b.Classes.Contains("dialog-alert") && b.IsEffectivelyVisible
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => string.Equals(t.Text, expectedNotice, StringComparison.Ordinal)));
        var primary = context.Single<Button>(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, context.ViewModel.Dialogs.LauncherUpdate.ConfirmCommand));

        Assert.True(notice.IsEffectivelyVisible);
        Assert.Equal(new CornerRadius(8), notice.CornerRadius);
        Assert.Equal(new Thickness(0), notice.BorderThickness);
        Assert.Equal(context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateOpenReleasePage], AutomationProperties.GetName(primary));
    }

    [AvaloniaFact]
    public void UpdateDialog_WhenInAppUpdateIsAvailable_HidesTheHandOffNotice()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.Available);
        context.Flush();

        var expectedNotice = context.ViewModel.Shell.I18n[LocalizationKeys.LauncherUpdateInAppUnavailableHelper];
        Assert.DoesNotContain(context.All<TextBlock>(), t => t.IsEffectivelyVisible && string.Equals(t.Text, expectedNotice, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void ResourcePanel_HintStrip_IsAPermanentNoteWithoutDismissAffordance()
    {
        using var context = CreateContext();
        context.Window.Show();
        ShowResourcePanel(context);
        var expectedHint = context.ViewModel.Shell.I18n[LocalizationKeys.ResourcePanelUidGenerationHint];

        var hintStrip = context.Single<Border>(b => b.Classes.Contains("info-strip") && !b.Classes.Contains("resource-panel-status")
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => string.Equals(t.Text, expectedHint, StringComparison.Ordinal)));
        Assert.True(hintStrip.IsEffectivelyVisible);
        Assert.Empty(hintStrip.GetVisualDescendants().OfType<Button>());
    }

    [AvaloniaFact]
    public void ResourcePanel_Content_RendersSegmentedSourceSwitchesAndStatusChips()
    {
        using var context = CreateContext();
        context.Window.Show();
        ShowResourcePanel(context);
        var resourcePanel = context.ViewModel.ResourcePanel;

        var uidInputs = context.All<TextBox>().Where(b => b.Classes.Contains("uid-input")).ToArray();
        Assert.Equal(2, uidInputs.Length);
        Assert.All(uidInputs, input => Assert.False(input.IsEffectivelyVisible));

        var segments = Assert.Single(context.All<ResourcePanelOverlay>()).GetVisualDescendants().OfType<RadioButton>()
            .Where(b => b.Classes.Contains("segment-option")).ToArray();
        Assert.Equal(2, segments.Length);
        var autoSegment = Assert.Single(segments, s => AutomationProperties.GetName(s) == context.ViewModel.Shell.I18n[LocalizationKeys.ResourcePanelUidSourceAuto]);
        Assert.True(autoSegment.IsChecked == true);
        Assert.All(segments.Where(s => s != autoSegment), s => Assert.False(s.IsChecked == true));

        var switches = context.All<CheckBox>().Where(b => b.IsEffectivelyVisible && b.DataContext is ResourcePanelItem).ToArray();
        var chips = context.All<Border>().Where(b => b.Classes.Contains("status-chip")).ToArray();
        Assert.Equal(3, switches.Length);
        Assert.Equal(3, chips.Length);
        var items = resourcePanel.ResourcePanelItems;
        for (var i = 0; i < items.Count; i++)
        {
            Assert.Equal(items[i].IsEnabled, switches[i].IsChecked == true);
            Assert.Equal(items[i].IsOperable, switches[i].IsEnabled);
            Assert.Contains("loading", chips[i].Classes);
        }

        items[0].Status = ResourcePanelItemStatus.Ready;
        items[1].IsEnabled = true;
        context.Flush();
        Assert.Contains("ready", chips[0].Classes);
        Assert.DoesNotContain("loading", chips[0].Classes);
        Assert.True(switches[1].IsChecked == true);

        var statusStrip = context.ByClass<Border>("resource-panel-status");
        Assert.False(statusStrip.IsEffectivelyVisible);
        resourcePanel.ResourcePanelMessage = "boom";
        resourcePanel.IsResourcePanelMessageError = true;
        context.Flush();
        Assert.True(statusStrip.IsEffectivelyVisible);
        Assert.Contains("danger", statusStrip.Classes);
    }

    [AvaloniaFact]
    public void LogViewer_EmptyState_KeepsConfiguredHeight()
    {
        using var context = CreateContext();
        context.Window.Show();
        ShowLogViewer(context);

        var dialog = context.Single<DialogSurface>(s => ReferenceEquals(s.CloseCommand, context.ViewModel.LogViewer.CloseCommand));
        var app = Application.Current ?? throw new InvalidOperationException("Headless application is not initialised.");
        Assert.True(app.TryGetResource("Launcher.Layout.LogViewer.Height", app.ActualThemeVariant, out var configuredHeight));
        Assert.Equal(Assert.IsType<double>(configuredHeight), dialog.Bounds.Height);
    }

    [AvaloniaTheory]
    [InlineData("resource-panel")]
    [InlineData("log-viewer")]
    [InlineData("log-export")]
    [InlineData("confirmation")]
    [InlineData("setup-wizard")]
    [InlineData("update")]
    public void SecondaryOverlay_AtMinimumWindowSize_KeepsCriticalActionsReachable(string overlay)
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.Window.Show();

        Button[] actions = overlay switch
        {
            "resource-panel" => ShowResourcePanel(context),
            "log-viewer" => ShowLogViewer(context),
            "log-export" => ShowLogExport(context),
            "confirmation" => ShowLongConfirmation(context),
            "setup-wizard" => ShowSetupWizard(context),
            "update" => ShowUpdateDialog(context),
            _ => throw new ArgumentOutOfRangeException(nameof(overlay))
        };
        context.Flush();

        Assert.NotEmpty(actions);
        Assert.All(actions, action =>
        {
            Assert.True(action.IsEffectivelyVisible);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(action)));
            AssertControlInsideWindow(action, context.Window);
        });
    }

    [AvaloniaFact]
    public void LogExport_WhenOpened_HasTwoAlwaysIncludedContentRows()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.Window.Show();
        context.ViewModel.LogExport.OpenCommand.Execute(null);
        context.Flush();
        Assert.Equal(2, context.All<CheckBox>().Count(b => b.IsChecked == true && !b.IsEnabled));
    }

    [AvaloniaFact]
    public void LogExport_WhenUserDataWarningIsLong_WrapsInsideWarningCard()
    {
        using var context = CreateContext();
        context.SetSize(1024, 640);
        context.Window.Show();
        ShowLogExport(context);
        context.ViewModel.LogExport.IncludeUserData = true;
        context.Flush();

        var expectedWarning = context.ViewModel.Shell.I18n[LocalizationKeys.LogExportUserDataWarning];
        var warning = context.Single<Border>(b => b.Classes.Contains("log-export-warning") && b.IsEffectivelyVisible
            && b.GetVisualDescendants().OfType<TextBlock>().Any(t => string.Equals(t.Text, expectedWarning, StringComparison.Ordinal)));
        var warningText = warning.GetVisualDescendants().OfType<TextBlock>().Single();
        warningText.Text = string.Concat(Enumerable.Repeat("Wrap this deliberately long warning line. ", 5));
        context.Flush();

        var textTopLeft = warningText.TranslatePoint(default, warning);
        Assert.NotNull(textTopLeft);
        Assert.True(warningText.Bounds.Height > warningText.FontSize * 1.5);
        Assert.True(textTopLeft.Value.X + warningText.Bounds.Width <= warning.Bounds.Width);
    }

    [AvaloniaFact]
    public void ModalIsolation_WhenConfirmationIsVisible_DisablesBackgroundAndRestoresItAfterClose()
    {
        using var context = CreateContext();
        context.ViewModel.Operations.PanelMode = GameOperationPanelMode.Control;
        context.ViewModel.Shell.IsBusy = false;
        context.Window.Show();
        context.ViewModel.Dialogs.ResourcePanelSourceConfirm.Show("switch source");
        context.Flush();

        var settingsButton = context.Single<Button>(b => b.Classes.Contains("settings") && ReferenceEquals(b.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand));
        var startButton = context.All<SplitButton>().First(b => b.Classes.Contains("primary-operation") && ReferenceEquals(b.Command, context.ViewModel.Operations.PrimaryActionCommand));
        var cancelButton = context.All<Button>().First(b => b.IsEffectivelyVisible && ReferenceEquals(b.Command, context.ViewModel.Dialogs.ResourcePanelSourceConfirm.CancelCommand));

        Assert.False(settingsButton.IsEffectivelyEnabled);
        Assert.False(startButton.IsEffectivelyEnabled);
        Assert.True(cancelButton.IsEffectivelyEnabled);

        cancelButton.Command!.Execute(cancelButton.CommandParameter);
        context.Flush();
        Assert.True(settingsButton.IsEffectivelyEnabled);
        Assert.True(startButton.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void ModalIsolation_WhenConfirmationCoversSettings_DisablesSettingsLayer()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.WindowChrome.IsSettingsVisible = true;
        context.ViewModel.Dialogs.RepairConfirm.Show("repair confirmation");
        context.Flush();

        var settingsCancel = context.Single<Button>(b => b.Classes.Contains("dialog-action") && ReferenceEquals(b.Command, context.ViewModel.WindowChrome.ToggleSettingsCommand));
        var confirmDialog = context.Single<ConfirmDialog>(c => c.IsOpen);
        Assert.False(settingsCancel.IsEffectivelyEnabled);
        Assert.True(confirmDialog.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void DialogOverlay_WhenRepairIsRequested_BecomesVisible()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.RepairConfirm.Show("repair confirmation");
        context.Flush();

        Assert.Contains(context.All<Grid>(), g => g.Classes.Contains("dialog-overlay") && g.IsEffectivelyVisible);
        Assert.Contains(context.All<TextBlock>(), t => t.Text == "repair confirmation");
    }

    [AvaloniaFact]
    public void RepairConfirm_WithLongMessage_DoesNotExceedDefaultMaximumWidth()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.RepairConfirm.Show(
            "下载源已切换。Cafe 下载源与官方下载源使用不同的文件清单，因此必须根据当前下载源修复已安装的游戏，才能得到可靠的启动校验结果。现在开始修复吗？");
        context.Flush();

        var surface = context.Single<ConfirmDialog>(c => c.IsOpen).GetVisualDescendants().OfType<DialogSurface>().Single();
        Assert.True(surface.Bounds.Width <= 540);
        Assert.True(surface.Bounds.Height < 480);
    }

    [AvaloniaFact]
    public void DesignGallery_WhenOpened_EnumeratesTokenGroupsFromResources()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.Gallery.OpenCommand.Execute(null);
        context.Flush();

        var gallery = context.ViewModel.Dialogs.Gallery;
        Assert.True(gallery.IsVisible);
        Assert.True(gallery.Groups.Count >= 12, $"Expected 12+ families, got {gallery.Groups.Count}.");
        var totalItems = gallery.Groups.Sum(g => g.Items.Count);
        Assert.True(totalItems >= 130, $"Expected 130+ tokens, got {totalItems}.");
        Assert.Contains(gallery.Groups, g => g.Family == "Color");
        Assert.Contains(gallery.Groups, g => g.Family == "Component");
        Assert.Contains(gallery.Groups.SelectMany(g => g.Items), item => item.Key == "Launcher.Text.Primary");

        var surface = context.Single<DialogSurface>(s => ReferenceEquals(s.CloseCommand, gallery.CloseCommand));
        var scrollViewer = surface.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "PART_ScrollViewer");
        var galleryContent = Assert.IsType<StackPanel>(surface.GetVisualDescendants().OfType<ContentPresenter>().Single(c => c.Name == "PART_ScrollContentPresenter").Content);
        Assert.Equal(scrollViewer.TranslatePoint(default, surface)!.Value.X + scrollViewer.Padding.Left,
            galleryContent.TranslatePoint(default, surface)!.Value.X);

        gallery.CloseCommand.Execute(null);
        context.Flush();
        Assert.False(gallery.IsVisible);
    }

    [AvaloniaFact]
    public void OverlayLayers_DeclareZIndexOnSiblingElements()
    {
        using var context = CreateContext();
        context.Window.Show();
        context.ViewModel.Dialogs.ShowSetupWizard();
        context.ViewModel.Dialogs.SetupWizardExitConfirm.Show();
        context.ViewModel.Dialogs.ShowCriticalError("boom", "details");
        context.Flush();

        var settings = context.Single<MainWindowSettingsOverlay>();
        var dialogs = context.Single<MainWindowDialogsOverlay>();
        var toast = context.Single<MainWindowToastOverlay>();
        var shellRoot = dialogs.GetVisualParent();
        Assert.NotNull(shellRoot);
        Assert.Same(shellRoot, settings.GetVisualParent());
        Assert.Same(shellRoot, toast.GetVisualParent());
        Assert.Equal(LauncherConstants.ZIndexSettings, settings.ZIndex);
        Assert.Equal(LauncherConstants.ZIndexDialog, dialogs.ZIndex);
        Assert.Equal(LauncherConstants.ZIndexToast, toast.ZIndex);

        var wizard = context.Single<SetupWizardOverlay>();
        var errorLayer = context.ByName<Grid>("ErrorDialogLayer");
        var exitConfirm = context.ByName<Control>("SetupWizardExitConfirmLayer");
        var dialogsRoot = wizard.GetVisualParent();
        Assert.NotNull(dialogsRoot);
        Assert.Same(dialogsRoot, errorLayer.GetVisualParent());
        Assert.Same(dialogsRoot, exitConfirm.GetVisualParent());
        Assert.True(wizard.IsEffectivelyVisible);
        Assert.True(errorLayer.IsEffectivelyVisible);
        Assert.Equal(LauncherConstants.ZIndexDialog, errorLayer.ZIndex);
        Assert.Equal(LauncherConstants.ZIndexSetupWizard, wizard.ZIndex);
        Assert.Equal(LauncherConstants.ZIndexSetupWizardConfirmation, exitConfirm.ZIndex);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void LogExport_WhenAContentRowIsChecked_KeepsItsGlyphReadable(bool isDark)
    {
        var variant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
        using var context = CreateContext();
        using var themeVariant = ThemeVariantSnapshot.Capture(variant);
        context.ViewModel.Settings.Appearance.ApplyTheme(isDark ? ThemeModes.Dark : ThemeModes.Light);
        context.Flush();

        PrepareGoldenWindow(context, variant);
        context.Window.Show();
        ShowLogExport(context);
        context.ViewModel.LogExport.IncludeCrashReports = true;
        context.Flush();

        var checkedBox = context.Single<CheckBox>(b => b.IsChecked == true && b.IsEnabled);
        var glyph = checkedBox.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>().Single(p => p.Name == "CheckGlyph");
        var rect = checkedBox.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NormalRectangle");
        var glyphColor = ((ISolidColorBrush)glyph.Fill!).Color;
        var fillColor = ((ISolidColorBrush)rect.Background!).Color;
        var ratio = ColorUtils.GetContrastRatio(glyphColor, fillColor);
        Assert.True(ratio >= 3.0, $"[{(isDark ? "Dark" : "Light")}] the checked glyph ({glyphColor}) contrasts {ratio:F2}:1 with its fill ({fillColor}); expected at least 3:1.");
    }

    private static Button[] ShowResourcePanel(TestContext context)
    {
        context.ViewModel.ResourcePanel.IsResourcePanelVisible = true;
        context.Flush();
        var rp = context.ViewModel.ResourcePanel;
        return context.ButtonsFor(false, rp.CloseResourcePanelCommand, rp.RefreshResourcePanelCommand, rp.SaveResourcePanelCommand);
    }

    private static Button[] ShowLogViewer(TestContext context)
    {
        context.ViewModel.LogViewer.IsVisible = true;
        context.Flush();
        return context.ButtonsFor(false, context.ViewModel.LogViewer.CloseCommand, context.ViewModel.LogExport.OpenCommand);
    }

    private static Button[] ShowLogExport(TestContext context)
    {
        context.ViewModel.LogExport.OpenCommand.Execute(null);
        context.Flush();
        return context.ButtonsFor(false, context.ViewModel.LogExport.CloseCommand, context.ViewModel.LogExport.ExportCommand);
    }

    private static Button[] ShowLongConfirmation(TestContext context)
    {
        context.ViewModel.Dialogs.RepairConfirm.Show(string.Concat(Enumerable.Repeat("下载源已切换，修复前需要重新确认本地文件状态。", 30)));
        context.Flush();
        return context.ButtonsFor(true, context.ViewModel.Dialogs.RepairConfirm.CancelCommand, context.ViewModel.Dialogs.RepairConfirm.ConfirmCommand);
    }

    private static Button[] ShowSetupWizard(TestContext context)
    {
        context.ViewModel.Dialogs.ShowSetupWizard();
        context.ViewModel.Dialogs.SetupWizard.IsAgreementAccepted = true;
        context.Flush();
        return context.ButtonsFor(false, context.ViewModel.Dialogs.ShowSetupWizardExitConfirmCommand, context.ViewModel.Dialogs.SetupWizard.NextCommand);
    }

    private static Button[] ShowUpdateDialog(TestContext context)
    {
        context.ViewModel.Dialogs.LauncherUpdate.Show("1.2.0", [], LauncherUpdateInAppAvailability.PlatformUnsupported, releaseNotes: "## 更新内容");
        context.Flush();
        return context.ButtonsFor(true, context.ViewModel.Dialogs.LauncherUpdate.ConfirmCommand, context.ViewModel.Dialogs.LauncherUpdate.CancelCommand);
    }
}
