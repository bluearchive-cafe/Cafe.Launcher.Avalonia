using System.Globalization;
using Avalonia.Controls.ApplicationLifetimes;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

public sealed class CrashReportAppHeadlessTests
{
    [AvaloniaFact]
    public void OnFrameworkInitializationCompleted_WithDesktopLifetime_CreatesCrashReportWindowFromSnapshot()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        using var dir = TestDirectory.Create();
        var dataRoot = new LauncherDataRoot(dir.Path);
        var store = new CrashReportStore(dataRoot);
        var saved = store.TryPersistTransient(new CrashReport
        {
            Id = "CR-APP-TEST",
            OccurredAt = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero),
            Source = "Startup",
            AppVersion = "1.0.0",
            BuildSha = "abc1234",
            OperatingSystem = "Windows",
            UiCulture = "ja-JP",
            ExceptionType = nameof(InvalidOperationException),
            TechnicalDetails = "Simulated crash stack trace"
        });
        Assert.False(string.IsNullOrWhiteSpace(saved.SnapshotPath));

        var desktop = new ClassicDesktopStyleApplicationLifetime();
        var app = new CrashReportApp(() => saved.SnapshotPath, () => dataRoot)
        {
            ApplicationLifetime = desktop
        };

        try
        {
            app.OnFrameworkInitializationCompleted();

            var window = Assert.IsType<CrashReportWindow>(desktop.MainWindow);
            var viewModel = Assert.IsType<CrashReportWindowViewModel>(window.DataContext);
            Assert.Equal("CR-APP-TEST", viewModel.ReportId);
            Assert.Contains("Simulated crash stack trace", viewModel.TechnicalDetails, StringComparison.Ordinal);
            Assert.Equal("ja-JP", CultureInfo.CurrentUICulture.Name);
        }
        finally
        {
            desktop.MainWindow?.Close();
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [AvaloniaFact]
    public void OnFrameworkInitializationCompleted_WithoutDesktopLifetime_DoesNotThrow()
    {
        using var dir = TestDirectory.Create();
        var app = new CrashReportApp(() => null, () => new LauncherDataRoot(dir.Path))
        {
            ApplicationLifetime = null
        };

        app.OnFrameworkInitializationCompleted();
        Assert.Null(app.ApplicationLifetime);
    }
}
