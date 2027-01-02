using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(LauncherLanguages.SimplifiedChinese, false)]
    [InlineData(LauncherLanguages.English, true)]
    [InlineData(LauncherLanguages.TraditionalChinese, true)]
    [InlineData(LauncherLanguages.Japanese, false)]
    public async Task ResourcePanel_AtMinimumSize_ShowsThreeWholeRowCheckboxesAndExpandableVersions(string language, bool dark)
    {
        using var theme = ThemeVariantSnapshot.Capture(dark ? ThemeVariant.Dark : ThemeVariant.Light);
        using var context = CreateResourceContext();
        context.Provider.GetRequiredService<ThemeApplier>().ApplyThemeMode(dark ? ThemeModes.Dark : ThemeModes.Light);
        await OpenResourcesAsync(context, language);
        var panel = context.ViewModel.ResourcePanel;
        var surface = context.ByName<DialogSurface>("ResourceSurface");
        var scroll = surface.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PART_ScrollViewer");
        var rows = context.All<CheckBox>().Where(b => b.Classes.Contains("resource-option") && b.IsEffectivelyVisible).ToArray();
        var save = context.ByCommand(panel.SaveResourcePanelCommand);
        var value = context.ByClass<TextBlock>("uid-value");
        Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, surface.ActualThemeVariant);
        var background = Assert.IsType<SolidColorBrush>(surface.Background).Color;
        var foreground = Assert.IsType<SolidColorBrush>(value.Foreground).Color;
        Assert.Equal(dark, ColorUtils.GetRelativeLuminance(background) < ColorUtils.GetRelativeLuminance(foreground));
        Assert.True(ColorUtils.GetContrastRatio(background, foreground) >= 4.5);
        Assert.Equal("••••••GH", value.Text);
        Assert.Equal(3, rows.Length);
        Assert.True(scroll.Extent.Height <= scroll.Viewport.Height);
        Assert.False(save.IsEffectivelyEnabled);
        Assert.All(rows, row =>
        {
            Assert.True(row.IsEffectivelyEnabled);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(row)));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(row)));
            var mark = row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NormalRectangle");
            Assert.True(mark.TranslatePoint(default, row)!.Value.X > row.Bounds.Width / 2);
        });
        Assert.DoesNotContain(context.All<Grid>(), g => g.Classes.Contains("resource-versions") && g.IsEffectivelyVisible);
        AssertSelectedRowColors(rows[0]);
        var first = rows[0].TranslatePoint(new Point(30, rows[0].Bounds.Height / 2), context.Window)!.Value;
        context.Window.MouseDown(first, MouseButton.Left, RawInputModifiers.None);
        AssertSelectedRowColors(rows[0], ".Pressed");
        context.Window.MouseUp(first, MouseButton.Left, RawInputModifiers.None);
        Assert.False(panel.ResourcePanelItems[0].IsEnabled);
        Assert.True(rows[0].Focus());
        context.PressKey(Key.Space, PhysicalKey.Space);
        var point = rows[2].TranslatePoint(new Point(30, rows[2].Bounds.Height / 2), context.Window)!.Value;
        context.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        context.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        context.Flush();
        Assert.True(panel.ResourcePanelItems[2].IsEnabled);
        Assert.True(save.IsEffectivelyEnabled);
        AssertSelectedRowColors(rows[2], ".Hover");
        Assert.True(rows[2].Focus());
        context.PressKey(Key.Space, PhysicalKey.Space);
        Assert.False(panel.ResourcePanelItems[2].IsEnabled);
        Assert.False(save.IsEffectivelyEnabled);

        panel.ResourcePanelItems[1].LocalizedVersion = new string('a', 160);
        context.ByCommand(panel.ToggleVersionDetailsCommand).Command!.Execute(null);
        context.Flush();
        Assert.Equal(3, context.All<Grid>().Count(g => g.Classes.Contains("resource-versions") && g.IsEffectivelyVisible));
        Assert.Equal(5, context.All<TextBlock>().Count(t => t.Classes.Contains("resource-version") && t.IsEffectivelyVisible));
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width);
        Assert.DoesNotContain(scroll, save.GetVisualAncestors());
    }

    private static void AssertSelectedRowColors(CheckBox row, string state = "")
    {
        Assert.True(row.TryFindResource("Launcher.Color.SecondaryContainer" + state, row.ActualThemeVariant, out var fill));
        Assert.True(row.TryFindResource("Launcher.Color.OnSecondaryContainer" + state, row.ActualThemeVariant, out var ink));
        Assert.Same(fill, row.Background);
        Assert.All(row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible),
            text => Assert.Same(ink, text.Foreground));
        Assert.All(Assert.IsType<Grid>(row.Content).GetVisualDescendants().OfType<MaterialIcon>(),
            icon => Assert.Same(ink, icon.Foreground));
        Assert.True(ColorUtils.GetContrastRatio(Assert.IsType<SolidColorBrush>(fill).Color, Assert.IsType<SolidColorBrush>(ink).Color) >= 4.5);

        var box = row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NormalRectangle");
        var check = box.GetVisualDescendants().OfType<MaterialIcon>().Single(i => i.Name == "CheckMarkIcon");
        var boxColor = Assert.IsType<SolidColorBrush>(box.Background).Color;
        var checkColor = Assert.IsType<SolidColorBrush>(check.Foreground).Color;
        var contrast = ColorUtils.GetContrastRatio(boxColor, checkColor);
        Assert.True(contrast >= 3, $"Check {checkColor} on {boxColor}: {contrast:F2}:1");
        Assert.True(row.TryFindResource("Launcher.Color.OnPrimary", row.ActualThemeVariant, out var onPrimary));
        Assert.Same(onPrimary, check.Foreground);
    }

    [AvaloniaFact]
    public async Task ResourcePanel_UidPageHidesResourceActionsAndEscapeRestoresListFocus()
    {
        using var context = CreateResourceContext();
        await OpenResourcesAsync(context, LauncherLanguages.SimplifiedChinese);
        var panel = context.ViewModel.ResourcePanel;
        panel.ToggleUidVisibilityCommand.Execute(null);
        context.Flush();
        Assert.Equal("ABCDEFGH", context.ByClass<TextBlock>("uid-value").Text);
        var manage = context.ByCommand(panel.BeginEditResourcePanelUidCommand);
        manage.Command!.Execute(null);
        context.Flush();
        var field = context.ByName<TextBox>("ManualUidInput");
        Assert.True(field.IsFocused);
        Assert.False(field.RevealPassword);
        Assert.NotEqual('\0', field.PasswordChar);
        panel.ToggleUidVisibilityCommand.Execute(null);
        context.Flush();
        Assert.True(field.RevealPassword);
        context.ByName<RadioButton>("AutoUidButton").IsChecked = true;
        context.Flush();
        Assert.False(field.IsEffectivelyVisible);
        Assert.False(panel.IsUidRevealed);
        Assert.True(panel.HasUnsavedChanges);
        context.ByName<RadioButton>("CustomUidButton").IsChecked = true;
        context.Flush();
        Assert.False(panel.HasUnsavedChanges);
        Assert.False(context.ByCommand(panel.SaveResourcePanelCommand).IsEffectivelyVisible);
        Assert.True(context.ByCommand(panel.ApplyUidCommand).IsEffectivelyVisible);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(panel.IsUidPage);
        Assert.True(manage.IsFocused);
        Assert.False(panel.IsUidRevealed);
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.False(panel.IsResourcePanelVisible);
    }

    [AvaloniaFact]
    public async Task ResourcePanel_ClosingUidEditor_ProtectsBothDraftsAndReturnsFocusOnCancel()
    {
        using var context = CreateResourceContext();
        await OpenResourcesAsync(context, LauncherLanguages.English);
        var panel = context.ViewModel.ResourcePanel;
        panel.ResourcePanelItems[1].IsEnabled = true;
        panel.BeginEditResourcePanelUidCommand.Execute(null);
        context.Flush();
        var input = context.ByName<TextBox>("ManualUidInput");
        input.Text = "UIDTESTB";
        context.PressKey(Key.Escape, PhysicalKey.Escape);
        Assert.True(panel.DiscardChangesConfirm.IsVisible);
        Assert.True(context.ByCommand(panel.CancelDiscardChangesCommand).IsFocused);
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.False(panel.DiscardChangesConfirm.IsVisible);
        Assert.True(input.IsFocused);
        Assert.Equal("UIDTESTB", input.Text);
        Assert.True(panel.ResourcePanelItems[1].IsEnabled);

        var close = context.ByCommand(panel.CloseResourcePanelCommand);
        Assert.True(close.Focus());
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.True(panel.DiscardChangesConfirm.IsVisible);
        Assert.True(context.Single<Button>(b => b.Command == panel.DiscardChangesConfirm.ConfirmCommand && b.IsEffectivelyVisible).Focus());
        context.PressKey(Key.Enter, PhysicalKey.Enter);
        Assert.False(panel.IsResourcePanelVisible);
        Assert.False(panel.HasUnsavedChanges);
        Assert.False(panel.ResourcePanelItems[1].IsEnabled);
    }

    [AvaloniaFact]
    public async Task ResourcePanel_WithoutUid_ShowsManualEntryAndRedetectOnly()
    {
        using var context = CreateResourceContext();
        await OpenResourcesAsync(context, LauncherLanguages.SimplifiedChinese, hasUid: false);
        var panel = context.ViewModel.ResourcePanel;
        Assert.True(context.ByName<TextBox>("ManualUidInput").IsEffectivelyVisible);
        Assert.True(context.ByCommand(panel.RefreshResourcePanelCommand).IsEffectivelyVisible);
        Assert.False(context.ByCommand(panel.SaveResourcePanelCommand).IsEffectivelyVisible);
        Assert.False(context.ByName<RadioButton>("AutoUidButton").IsEffectivelyVisible);
        Assert.False(context.ByClass<Border>("resource-card").IsEffectivelyVisible);
        await panel.ApplyUidCommand.ExecuteAsync(null);
        context.Flush();
        Assert.Contains(context.All<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == context.ViewModel.Shell.I18n["resourcePanelUidEmpty"]);
        var field = context.ByName<TextBox>("ManualUidInput");
        field.Text = "UIDTESTB";
        context.Flush();
        Assert.Empty(panel.UidError);
        await panel.ApplyUidCommand.ExecuteAsync(null);
        context.Flush();
        var uid = context.ByClass<TextBlock>("uid-value");
        Assert.True(uid.IsEffectivelyVisible);
        Assert.Equal("••••••TB", uid.Text);
        Assert.True(context.ByCommand(panel.BeginEditResourcePanelUidCommand).IsEffectivelyVisible);
        Assert.True(context.ByClass<Border>("resource-card").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task ResourcePanel_FailedRefreshShowsReadOnlyResultsAndRetryRestoresSelection()
    {
        using var context = CreateResourceContext();
        await OpenResourcesAsync(context, LauncherLanguages.English);
        var panel = context.ViewModel.ResourcePanel;
        var transport = Assert.IsType<StubRemoteHttpTransport>(context.Provider.GetRequiredService<IRemoteHttpTransport>());
        var success = transport.Responder;
        transport.Responder = _ => new HttpRequestException("Offline");
        await panel.RefreshResourcePanelCommand.ExecuteAsync(null);
        context.Flush();
        var card = context.ByClass<Border>("resource-card");
        Assert.True(card.IsEffectivelyVisible);
        Assert.False(card.IsEffectivelyEnabled);
        var selected = card.GetVisualDescendants().OfType<CheckBox>().Single(row => row.IsChecked == true);
        var check = selected.GetVisualDescendants().OfType<MaterialIcon>().Single(i => i.Name == "CheckMarkIcon");
        Assert.True(selected.TryFindResource("Launcher.Color.Surface", selected.ActualThemeVariant, out var surface));
        Assert.Same(surface, check.Foreground);
        Assert.Contains(context.All<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == context.ViewModel.Shell.I18n["resourcePanelStale"]);
        Assert.True(context.ByCommand(panel.RefreshResourcePanelCommand).IsEffectivelyEnabled);
        transport.Responder = success;
        await panel.RefreshResourcePanelCommand.ExecuteAsync(null);
        context.Flush();
        Assert.True(card.IsEffectivelyEnabled);
        Assert.False(panel.IsStale);
    }

    private static TestContext CreateResourceContext() => CreateContext(configure: services =>
    {
        services.AddSingleton(sp => new ResourcePanelUidService(LauncherProfiles.BlueArchiveJapan,
            new BestHttpCookieLibraryService(), sp.GetRequiredService<ILauncherSettingsService>(),
            sp.GetRequiredService<ISavedSettingsWriter>(), Path.Combine(sp.GetRequiredService<LauncherDataRoot>().Root, "missing")));
        services.AddSingleton<IRemoteHttpTransport>(new StubRemoteHttpTransport(uri => uri.AbsolutePath switch
        {
            "/status/list" => """{"text":{"official":{"version":"1"},"localized":{"version":"1"}},"voice":{"official":{"version":"2"},"localized":{"version":"1"}}}""",
            "/config/get" => """{"text":"cn","voice":"jp","media":"jp"}""",
            _ => throw new InvalidOperationException("Unexpected request")
        }));
    });

    private static async Task OpenResourcesAsync(TestContext context, string language, bool hasUid = true)
    {
        if (hasUid)
            await context.Provider.GetRequiredService<ResourcePanelUidService>().SaveManualUidAsync("ABCDEFGH");
        context.ViewModel.IsMotionReduced = true;
        context.ViewModel.Shell.ApplyLanguage(language, hasSnapshot: false);
        context.SetSize(1024, 640);
        context.ShowAndFlush();
        await context.ViewModel.ResourcePanel.OpenPanelDirectlyAsync();
        context.Flush();
    }
}
