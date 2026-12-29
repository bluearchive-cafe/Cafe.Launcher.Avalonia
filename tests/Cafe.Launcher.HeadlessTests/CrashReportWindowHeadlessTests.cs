using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Services.Diagnostics;

namespace Cafe.Launcher.HeadlessTests;

public sealed class CrashReportWindowHeadlessTests
{
    /// <summary>崩溃窗口只需要一个数据根；日志目录本身在本组测试里不被读取。</summary>
    private static LauncherDataRoot TestDataRoot() =>
        new(Path.Combine(Path.GetTempPath(), "Cafe.Launcher.HeadlessTests", Guid.NewGuid().ToString("N")));

    [AvaloniaFact]
    public void CrashReportWindow_WhenTechnicalDetailsExpand_GrowsWithContent()
    {
        using var themeVariant = ThemeVariantSnapshot.Capture(ThemeVariant.Light);
        var window = new CrashReportWindow(CreateReport(), TestDataRoot())
        {
            FontFamily = new FontFamily("Segoe UI")
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var collapsedHeight = window.Bounds.Height;
            var expander = window.FindControl<Expander>("TechnicalDetailsExpander");
            Assert.NotNull(expander);
            Assert.True(collapsedHeight > 0, "The content-driven window must size itself before the assertion.");

            expander!.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();

            Assert.True(
                window.Bounds.Height > collapsedHeight,
                $"Expanding the details must grow the window (collapsed {collapsedHeight}, expanded {window.Bounds.Height}).");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CrashReportWindow_DefaultsToFriendlySummaryWithCollapsedDetails()
    {
        using var themeVariant = ThemeVariantSnapshot.Capture(ThemeVariant.Light);
        var window = new CrashReportWindow(CreateReport(), TestDataRoot());

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var expander = window.FindControl<Expander>("TechnicalDetailsExpander");
            var exitButton = window.FindControl<Button>("ExitButton");
            var copyButton = window.FindControl<Button>("CopyDetailsButton");
            var viewModel = Assert.IsType<CrashReportWindowViewModel>(window.DataContext);

            Assert.NotNull(expander);
            Assert.False(expander!.IsExpanded);
            Assert.NotNull(exitButton);
            Assert.NotNull(copyButton);
            Assert.Equal("CR-TEST", viewModel.ReportId);
            Assert.Equal("0123456789abcdef0123456789abcdef01234567", viewModel.Build);
            Assert.Equal("technical details", viewModel.TechnicalDetails);
        }
        finally
        {
            window.Close();
        }
    }

    private static CrashReport CreateReport()
    {
        var wallClock = new DateTime(2026, 9, 8, 21, 47, 2, DateTimeKind.Unspecified);
        return new CrashReport
        {
            Id = "CR-TEST",
            OccurredAt = new DateTimeOffset(wallClock, TimeZoneInfo.Local.GetUtcOffset(wallClock)),
            Source = "Test",
            AppVersion = "1.2.3",
            BuildSha = "0123456789abcdef0123456789abcdef01234567",
            OperatingSystem = "Test OS",
            UiCulture = "en",
            ExceptionType = nameof(InvalidOperationException),
            TechnicalDetails = "technical details"
        };
    }
}
