using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task EventCalendar_OpensFromTitleBarAndClosesWithEscape()
    {
        var transport = new StubRemoteHttpTransport(_ => """
            {"activities":[{"name":"Calendar test","kind":"Raid","startTime":"2020-01-01T00:00:00","endTime":"2099-01-01T00:00:00"}]}
            """);
        using var context = CreateContext(configure: services => services.AddSingleton<IRemoteHttpTransport>(transport));
        context.SetSize(1024, 640);
        context.Window.Show();
        context.Flush();
        var button = context.Window.FindControl<Button>("EventCalendarButton")!;
        AssertControlInsideWindow(button, context.Window);
        var vm = context.ViewModel;
        Assert.Same(vm.Tools.Calendar.OpenCommand, button.Command);
        Assert.Empty(transport.RequestedUris);
        await vm.Tools.Calendar.OpenCommand.ExecuteAsync(null);
        context.Flush();
        Assert.True(vm.ModalHost.IsEventCalendarInteractive);
        Assert.False(vm.ModalHost.IsBaseLayerInteractive);
        var overlay = context.Single<EventCalendarOverlay>();
        var title = overlay.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Calendar test");
        Assert.True(title.IsEffectivelyVisible);
        AssertControlInsideWindow(title, context.Window);
        Assert.True(vm.TryHandleEscape());
        context.Flush();
        Assert.False(vm.Tools.Calendar.IsVisible);
        Assert.True(vm.ModalHost.IsBaseLayerInteractive);
    }

    [AvaloniaFact]
    public async Task EventCalendar_ShowsCalendarAndListTogetherWithEventCountTooltips()
    {
        var transport = new StubRemoteHttpTransport(_ => """
            {"activities":[{"name":"Calendar test","kind":"Raid","startTime":"2020-01-01T00:00:00","endTime":"2099-01-01T00:00:00"}]}
            """);
        using var context = CreateContext(configure: services => services.AddSingleton<IRemoteHttpTransport>(transport));
        context.SetSize(1024, 640);
        context.Window.Show();
        context.Flush();
        var vm = context.ViewModel;
        await vm.Tools.Calendar.OpenCommand.ExecuteAsync(null);
        context.Flush();
        var overlay = context.Single<EventCalendarOverlay>();
        var calendarDays = overlay.GetVisualDescendants().OfType<Border>()
            .Where(border => border.Classes.Contains("event-calendar-day")).ToArray();
        Assert.NotEmpty(calendarDays);
        var eventDays = calendarDays.Where(border => border.Classes.Contains("has-events")).ToArray();
        Assert.NotEmpty(eventDays);
        Assert.All(eventDays, border => Assert.True(border.IsEffectivelyVisible));
        var eventDay = eventDays[0];
        var day = Assert.IsType<CalendarDay>(eventDay.DataContext);
        Assert.True(day.EventCount > 0);
        Assert.Equal(day.Tooltip, ToolTip.GetTip(eventDay));
        var title = overlay.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "Calendar test" && text.IsEffectivelyVisible);
        Assert.True(title.IsEffectivelyVisible);
        Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == vm.Tools.Calendar.MaintenanceTitle);
        Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == vm.Tools.Calendar.MaintenanceCountdown);
        Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == vm.Shell.I18n[LocalizationKeys.EventCalendarMaintenanceSource]);
        Assert.Contains(overlay.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == vm.Shell.I18n[LocalizationKeys.EventCalendarSource]);
        var sraLink = overlay.GetVisualDescendants().OfType<HyperlinkButton>()
            .Single(link => AutomationProperties.GetName(link) == vm.Shell.I18n[LocalizationKeys.EventCalendarOpenSra]);
        Assert.True(sraLink.IsEffectivelyVisible);
        Assert.Same(vm.Tools.Calendar.OpenSraCommand, sraLink.Command);
        Assert.True(vm.TryHandleEscape());
        context.Flush();
        Assert.False(vm.Tools.Calendar.IsVisible);
    }

    private static void AssertControlInsideWindow(Control control, Window window)
    {
        var topLeft = control.TranslatePoint(default, window);
        Assert.NotNull(topLeft);
        Assert.True(control.Bounds.Width > 0);
        Assert.True(control.Bounds.Height > 0);
        Assert.True(topLeft.Value.X >= 0);
        Assert.True(topLeft.Value.Y >= 0);
        Assert.True(topLeft.Value.X + control.Bounds.Width <= window.ClientSize.Width);
        Assert.True(topLeft.Value.Y + control.Bounds.Height <= window.ClientSize.Height);
    }
}
