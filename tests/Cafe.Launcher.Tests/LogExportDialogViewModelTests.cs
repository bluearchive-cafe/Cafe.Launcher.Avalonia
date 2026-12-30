using System.IO.Compression;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LogExportDialogViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly UnifiedLogger logger;

    public LogExportDialogViewModelTests()
    {
        var logDirectory = Path.Combine(tempDir, "logs");
        Directory.CreateDirectory(logDirectory);
        // 在日志器打开前预先创建日志文件：异步 sink 会自行决定何时创建文件，
        // 而导出在日志文件不存在时会拒绝执行，若交给 sink 创建，在机器繁忙时会与导出产生竞态。
        File.WriteAllText(Path.Combine(logDirectory, LauncherPaths.UnifiedLogFileName), "");
        logger = new UnifiedLogger(logDirectory);
    }

    [Fact]
    public void OpenCommand_WhenOptionsWereChanged_ResetsOptionsToDefaults()
    {
        var viewModel = CreateViewModel();
        viewModel.SelectedRangeCode = nameof(LogExportRangePreset.Last7Days);
        viewModel.IncludeCrashReports = true;
        viewModel.IncludeUserData = true;

        viewModel.OpenCommand.Execute(null);

        Assert.True(viewModel.IsVisible);
        Assert.Equal(nameof(LogExportRangePreset.All), viewModel.SelectedRangeCode);
        Assert.DoesNotContain(
            viewModel.RangeOptions,
            option => option.Code.Equals("Custom", StringComparison.Ordinal));
        Assert.False(viewModel.IncludeCrashReports);
        Assert.False(viewModel.IncludeUserData);
        Assert.False(viewModel.IsUserDataWarningVisible);
    }

    [Fact]
    public async Task ExportCommand_WhenFolderPickerCancels_KeepsDialogOpen()
    {
        ToastNotification? toast = null;
        var toastService = new ToastService();
        toastService.ToastRaised += notification => toast = notification;
        var viewModel = CreateViewModel(toastService: toastService);
        viewModel.OpenCommand.Execute(null);

        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsVisible);
        Assert.Null(toast);
    }

    [Fact]
    public async Task CloseCommand_WhenExportIsWaitingForDestination_CancelsWithoutSuccess()
    {
        var pickerResult = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ToastNotification? toast = null;
        var toastService = new ToastService();
        toastService.ToastRaised += notification => toast = notification;
        var viewModel = CreateViewModel(
            toastService: toastService,
            folderPicker: (_, _) => pickerResult.Task);
        viewModel.OpenCommand.Execute(null);

        var exportTask = viewModel.ExportCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsExporting);
        viewModel.CloseCommand.Execute(null);
        pickerResult.SetResult(Path.Combine(tempDir, "cancelled-selected"));
        await exportTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsVisible);
        Assert.False(viewModel.IsExporting);
        Assert.Null(toast);
        Assert.False(Directory.Exists(Path.Combine(tempDir, "cancelled-selected")));
    }

    [Fact]
    public async Task ExportCommand_WhenExportSucceeds_ClosesDialogAndShowsSuccess()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "Launcher started");
        logger.Dispose(); // 导出前将异步 sink 的缓冲刷盘
        ToastNotification? toast = null;
        var toastService = new ToastService();
        toastService.ToastRaised += notification => toast = notification;
        string? openedDirectory = null;
        var exportDirectory = Path.Combine(tempDir, "selected");
        var viewModel = CreateViewModel(
            toastService: toastService,
            exportDirectory: exportDirectory,
            openDirectory: directory => openedDirectory = directory);
        viewModel.OpenCommand.Execute(null);

        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsVisible);
        Assert.NotNull(toast);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        Assert.Equal(exportDirectory, openedDirectory);
        Assert.Single(Directory.GetFiles(exportDirectory, "*.zip"));
    }

    [Fact]
    public async Task ExportCommand_WithPresetRange_CropsEntriesToThatWindow()
    {
        var now = DateTimeOffset.Now;
        // 时间戳相对当前系统时间生成：固定写入的“近期”时间戳会随日期推移落出过滤窗口。
        var content =
            $"{now.AddDays(-40):O} [INF] [Test] Old entry\n" +
            $"{now.AddMinutes(-5):O} [INF] [Test] Recent entry\n";
        logger.Dispose(); // 释放 sink 以用确定性内容替换日志文件
        File.WriteAllText(logger.LogFilePath, content);
        var exportDirectory = Path.Combine(tempDir, "preset-selected");
        var viewModel = CreateViewModel(exportDirectory: exportDirectory);
        viewModel.OpenCommand.Execute(null);
        viewModel.SelectedRangeCode = nameof(LogExportRangePreset.LastHour);

        await viewModel.ExportCommand.ExecuteAsync(null);

        var zipPath = Assert.Single(Directory.GetFiles(exportDirectory, "*.zip"));
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.Single(item => item.FullName == "logs/launcher.log");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        var exported = reader.ReadToEnd();
        Assert.Contains("Recent entry", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("Old entry", exported, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportCommand_WhenOpeningTheFolderFails_StillReportsSuccess()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "Launcher started");
        ToastNotification? toast = null;
        var toastService = new ToastService();
        toastService.ToastRaised += notification => toast = notification;
        var viewModel = CreateViewModel(
            toastService: toastService,
            exportDirectory: Path.Combine(tempDir, "open-failure-selected"),
            openDirectory: _ => throw new IOException("The shell refused to open the folder."));
        viewModel.OpenCommand.Execute(null);

        await viewModel.ExportCommand.ExecuteAsync(null);

        // 压缩包已成功生成，打开目录失败不应将已完成的导出判为失败。
        Assert.False(viewModel.IsVisible);
        Assert.NotNull(toast);
        Assert.Equal(ToastSeverity.Success, toast.Severity);
        logger.Dispose(); // 读取前释放 Serilog 文件句柄
        var diagnostics = File.ReadAllText(logger.LogFilePath);
        Assert.Contains("[LogExport]", diagnostics, StringComparison.Ordinal);
        Assert.Contains("Opening the export folder", diagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportCommand_WhenExportFails_ShowsErrorAndWritesDiagnostic()
    {
        ToastNotification? toast = null;
        var toastService = new ToastService();
        toastService.ToastRaised += notification => toast = notification;
        var viewModel = CreateViewModel(
            toastService: toastService,
            exportDirectory: "\0");

        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.NotNull(toast);
        Assert.Equal(ToastSeverity.Error, toast.Severity);
        Assert.Contains("ArgumentException", toast.Message, StringComparison.Ordinal);
        logger.Dispose(); // 读取前释放 Serilog 文件句柄
        var diagnostics = File.ReadAllText(logger.LogFilePath);
        Assert.Contains("[LogExport]", diagnostics, StringComparison.Ordinal);
        Assert.Contains("Exporting to", diagnostics, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyLanguage_WhenDisplayNamesAreStale_RefreshesRangeOptionDisplayNames()
    {
        var viewModel = CreateViewModel();
        var option = viewModel.RangeOptions.Single(item => item.Code == nameof(LogExportRangePreset.Last24Hours));
        option.DisplayName = "";

        viewModel.RefreshLocalizedText();

        Assert.False(string.IsNullOrWhiteSpace(option.DisplayName));
    }

    [Fact]
    public async Task SelectedRange_WhenTheRangeHoldsNoEntry_ShowsTheEmptyRangeWarning()
    {
        WriteLog("2026-09-01T10:00:00.0000000+08:00 [INF] [Test] Old entry\n");
        var viewModel = CreateViewModel();
        viewModel.OpenCommand.Execute(null);

        viewModel.SelectedRangeCode = nameof(LogExportRangePreset.LastHour);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(viewModel.IsEmptyRangeWarningVisible);
        // 仅作提示：包含崩溃报告或用户数据的导出包仍可能值得导出。
        Assert.True(viewModel.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectedRange_WhenTheRangeHoldsEntries_HidesTheEmptyRangeWarning()
    {
        var now = DateTimeOffset.Now;
        WriteLog($"{now.AddMinutes(-5):O} [INF] [Test] Recent entry\n");
        var viewModel = CreateViewModel();
        viewModel.OpenCommand.Execute(null);

        viewModel.SelectedRangeCode = nameof(LogExportRangePreset.LastHour);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsEmptyRangeWarningVisible);
    }

    [Fact]
    public async Task OpenCommand_AfterAnEmptyRangeHint_ResetsTheWarning()
    {
        WriteLog("2026-09-01T10:00:00.0000000+08:00 [INF] [Test] Old entry\n");
        var viewModel = CreateViewModel();
        viewModel.OpenCommand.Execute(null);
        viewModel.SelectedRangeCode = nameof(LogExportRangePreset.LastHour);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(viewModel.IsEmptyRangeWarningVisible);

        viewModel.OpenCommand.Execute(null);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsEmptyRangeWarningVisible);
    }

    [Fact]
    public async Task OpenCommand_WhenTheLogIsEmpty_ShowsTheEmptyRangeWarningForAllEntries()
    {
        WriteLog("");
        var viewModel = CreateViewModel();

        viewModel.OpenCommand.Execute(null);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(viewModel.IsEmptyRangeWarningVisible);
    }

    [Fact]
    public async Task Dispose_CancelsPendingProbeAndInFlightExport()
    {
        WriteLog("");
        var pickerResult = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = CreateViewModel(folderPicker: (_, _) => pickerResult.Task);
        viewModel.OpenCommand.Execute(null);
        var pendingProbe = viewModel.PendingRangeProbeTask;

        var exportTask = viewModel.ExportCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsExporting);

        viewModel.Dispose();
        await pendingProbe.WaitAsync(TimeSpan.FromSeconds(5));
        pickerResult.SetResult(Path.Combine(tempDir, "disposed-export"));
        await exportTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsExporting);
        Assert.False(Directory.Exists(Path.Combine(tempDir, "disposed-export")));
    }

    [Fact]
    public async Task ExportCommand_WhileExportIsRunning_CannotStartDuplicateExport()
    {
        WriteLog("");
        var pickerResult = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var viewModel = CreateViewModel(folderPicker: (_, _) => pickerResult.Task);
        viewModel.OpenCommand.Execute(null);
        await viewModel.PendingRangeProbeTask.WaitAsync(TimeSpan.FromSeconds(5));

        var exportTask = viewModel.ExportCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsExporting);
        Assert.False(viewModel.CanExport);
        Assert.False(viewModel.ExportCommand.CanExecute(null));

        pickerResult.SetResult(null);
        await exportTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(viewModel.IsExporting);
        Assert.True(viewModel.CanExport);
        Assert.True(viewModel.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void IncludeUserData_TogglesUserDataWarningVisibility()
    {
        using var viewModel = CreateViewModel();
        Assert.False(viewModel.IsUserDataWarningVisible);

        viewModel.IncludeUserData = true;
        Assert.True(viewModel.IsUserDataWarningVisible);

        viewModel.IncludeUserData = false;
        Assert.False(viewModel.IsUserDataWarningVisible);
    }

    /// <summary>
    /// 用确定性内容替换日志文件：先释放 sink，确保导出与范围探测读取到的就是这份文本。
    /// </summary>
    private void WriteLog(string content)
    {
        logger.Dispose();
        File.WriteAllText(logger.LogFilePath, content);
    }

    private LogExportDialogViewModel CreateViewModel(
        ToastService? toastService = null,
        string? exportDirectory = null,
        Action<string>? openDirectory = null,
        Func<string, string?, Task<string?>>? folderPicker = null) =>
        new(
            new LogExportService(new LocalDiagnostics(logger), tempDir.DataRoot, new CrashReportStore(tempDir.DataRoot)),
            new StubFilePickerService
            {
                FolderPicker = folderPicker ?? ((_, _) => Task.FromResult(exportDirectory))
            },
            toastService ?? new ToastService(),
            new LocalizationService(),
            new LocalDiagnostics(logger),
            openDirectory ?? (_ => { }));

    public void Dispose()
    {
        logger.Dispose();
        tempDir.Dispose();
    }
}
