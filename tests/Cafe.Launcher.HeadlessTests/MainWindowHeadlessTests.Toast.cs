using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Models;
using Material.Icons.Avalonia;
using Microsoft.Extensions.DependencyInjection;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    [AvaloniaFact]
    public async Task Toast_WithActions_RendersTitlePrimaryFirstAndDisablesControlsWhileExecuting()
    {
        using var context = CreateContext();
        var release = new TaskCompletionSource<ToastActionResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var toastService = context.Provider.GetRequiredService<ToastService>();
        context.Window.Show();
        toastService.Show(new ToastOptions
        {
            Title = "Install failed",
            Message = "Offline",
            Severity = ToastSeverity.Error,
            PrimaryAction = new ToastAction("Retry", _ => release.Task),
            SecondaryAction = new ToastAction(
                "View log",
                _ => Task.FromResult(ToastActionResult.Success()))
        });
        Dispatcher.UIThread.RunJobs();

        var title = context.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(control => control.Classes.Contains("toast-title"));
        var actionButtons = context.Window.GetVisualDescendants().OfType<Button>()
            .Where(control =>
                control.Classes.Contains("toast-primary-action")
                || control.Classes.Contains("toast-secondary-action"))
            .ToArray();
        var closeButton = context.Window.GetVisualDescendants().OfType<Button>()
            .Single(control => control.Classes.Contains("toast-close"));
        var actionProgress = context.Window.GetVisualDescendants().OfType<ProgressBar>()
            .Single(control => control.Classes.Contains("toast-progress"));

        Assert.Equal("Install failed", title.Text);
        Assert.Equal(2, actionButtons.Length);
        Assert.Contains("toast-primary-action", actionButtons[0].Classes);
        Assert.Contains("toast-secondary-action", actionButtons[1].Classes);
        Assert.Equal("Retry", AutomationProperties.GetName(actionButtons[0]));
        Assert.Equal("View log", AutomationProperties.GetName(actionButtons[1]));
        Assert.True(actionProgress.IsIndeterminate);
        Assert.False(actionProgress.IsVisible);

        var executeTask = context.ViewModel.Toasts.ExecutePrimaryToastActionCommand.ExecuteAsync(
            context.ViewModel.Toasts.ActiveToasts.Single().Id);
        Dispatcher.UIThread.RunJobs();

        Assert.All(actionButtons, button => Assert.False(button.IsEffectivelyEnabled));
        Assert.True(closeButton.IsEffectivelyEnabled);
        Assert.True(actionProgress.IsEffectivelyVisible);

        release.SetResult(ToastActionResult.Failure("Still offline", "Retry failed"));
        await executeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Toast_WithoutActions_ShowsNoProgressBar()
    {
        using var context = CreateContext();
        var toastService = context.Provider.GetRequiredService<ToastService>();
        context.Window.Show();
        toastService.Show(new ToastOptions
        {
            Title = "Updated",
            Message = "You are up to date.",
            Duration = ToastDuration.Extended
        });
        Dispatcher.UIThread.RunJobs();

        var visibleProgress = context.Window.GetVisualDescendants().OfType<ProgressBar>()
            .Where(control => control.Classes.Contains("toast-progress") && control.IsVisible)
            .ToArray();

        Assert.Empty(visibleProgress);
    }

    [AvaloniaFact]
    public void Toast_WhilePointerRestsOnTheCard_SuspendsDisplayCountdown()
    {
        using var context = CreateContext();
        var toastService = context.Provider.GetRequiredService<ToastService>();
        context.Window.Show();
        toastService.Show(new ToastOptions
        {
            Title = "Updated",
            Message = "You are up to date.",
            Duration = ToastDuration.Extended
        });
        Dispatcher.UIThread.RunJobs();

        var card = context.Window.GetVisualDescendants().OfType<Border>()
            .Single(control => control.Classes.Contains("toast-card"));
        var toastId = context.ViewModel.Toasts.ActiveToasts.Single().Id;
        var cardTopLeft = card.TranslatePoint(default, context.Window);
        Assert.NotNull(cardTopLeft);
        Assert.False(context.ViewModel.Toasts.IsCountdownSuspended(toastId));

        context.Window.MouseMove(
            cardTopLeft.Value + new Point(card.Bounds.Width / 2, card.Bounds.Height / 2),
            RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.True(context.ViewModel.Toasts.IsCountdownSuspended(toastId));
        Assert.Single(context.ViewModel.Toasts.ActiveToasts);

        context.Window.MouseMove(new Point(0, 0), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.False(context.ViewModel.Toasts.IsCountdownSuspended(toastId));
        Assert.Single(context.ViewModel.Toasts.ActiveToasts);
    }

    [AvaloniaFact]
    public async Task ToastCommands_AfterHostDisposal_DoNotThrow()
    {
        using var context = CreateContext();
        var toastService = context.Provider.GetRequiredService<ToastService>();
        context.Window.Show();
        toastService.Show(new ToastOptions
        {
            Title = "Install failed",
            Message = "Offline",
            Severity = ToastSeverity.Error,
            PrimaryAction = new ToastAction(
                "Retry",
                _ => Task.FromResult(ToastActionResult.Success()))
        });
        Dispatcher.UIThread.RunJobs();

        var toasts = context.ViewModel.Toasts;
        var toastId = toasts.ActiveToasts.Single().Id;

        // 关闭顺序不保证命令都先于宿主结束：已排队的迟到命令不得再读释放后的令牌源。
        toasts.Dispose();

        await toasts.ExecutePrimaryToastActionCommand.ExecuteAsync(toastId);
        await toasts.DismissToastCommand.ExecuteAsync(toastId);
        toasts.Dispose();
    }

    [AvaloniaFact]
    public void Toast_WhenThemeVariantChanges_UpdatesSuccessIconAndProgressForegroundDynamically()
    {
        using var theme = ThemeVariantSnapshot.Capture(ThemeVariant.Light);
        using var context = CreateContext();
        var toastService = context.Provider.GetRequiredService<ToastService>();
        context.Window.Show();
        toastService.Show(new ToastOptions
        {
            Title = "Updated",
            Message = "You are up to date.",
            Severity = ToastSeverity.Success,
            Duration = ToastDuration.Extended
        });
        Dispatcher.UIThread.RunJobs();

        var icon = context.Window.GetVisualDescendants().OfType<MaterialIcon>()
            .Single(control => control.Classes.Contains("toast-icon"));
        var progress = context.Window.GetVisualDescendants().OfType<ProgressBar>()
            .Single(control => control.Classes.Contains("toast-progress"));

        var app = Application.Current!;
        var lightSuccess = Assert.IsType<SolidColorBrush>(
            app.FindResource(ThemeVariant.Light, "Launcher.Color.Success"));
        var darkSuccess = Assert.IsType<SolidColorBrush>(
            app.FindResource(ThemeVariant.Dark, "Launcher.Color.Success"));
        Assert.NotEqual(lightSuccess.Color, darkSuccess.Color);

        Assert.Same(lightSuccess, icon.Foreground);
        Assert.Same(lightSuccess, progress.Foreground);

        app.RequestedThemeVariant = ThemeVariant.Dark;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(darkSuccess, icon.Foreground);
        Assert.Same(darkSuccess, progress.Foreground);

        app.RequestedThemeVariant = ThemeVariant.Light;
        Dispatcher.UIThread.RunJobs();

        Assert.Same(lightSuccess, icon.Foreground);
        Assert.Same(lightSuccess, progress.Foreground);
    }
}
