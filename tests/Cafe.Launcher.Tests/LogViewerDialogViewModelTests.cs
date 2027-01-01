using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LogViewerDialogViewModelTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly UnifiedLogger logger;

    public LogViewerDialogViewModelTests()
    {
        logger = new UnifiedLogger(tempDir);
    }

    [Fact]
    public async Task FilterText_WhenNoEntryMatches_ExposesEmptyState()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "Launcher started");
        logger.Dispose(); // 读取前释放 Serilog 文件句柄
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        // 先证明确实读到了条目再断言「过滤后为空」：否则读取失败时后半段也成立，用例空转通过。
        Assert.NotEmpty(viewModel.FilteredEntries);

        viewModel.FilterText = "text-that-does-not-exist";
        await viewModel.PendingFilterTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(viewModel.FilteredEntries);
        Assert.True(viewModel.IsEmpty);
    }

    [Fact]
    public async Task SeverityFilter_AfterInitialLoad_DoesNotReadLogFileAgain()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "Launcher started");
        await logger.LogAsync(LogEntrySeverity.Error, "Launcher failed");
        logger.Dispose(); // 读取前释放 Serilog 文件句柄
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);
        File.Delete(logger.LogFilePath);

        viewModel.SetFilterErrorCommand.Execute(null);

        var entry = Assert.Single(viewModel.FilteredEntries);
        Assert.Equal(LogEntrySeverity.Error, entry.Severity);
    }

    [Fact]
    public async Task OpenCommand_ShowsDialogBeforeEntryLoadingCompletes()
    {
        var entriesLoaded = new TaskCompletionSource<IReadOnlyList<LogEntryDisplay>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new LogViewerDialogViewModel(
            logger,
            new LocalizationService(),
            new LocalDiagnostics(),
            _ => entriesLoaded.Task);

        var openTask = viewModel.OpenCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsVisible);

        entriesLoaded.SetResult([]);
        await openTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(viewModel.IsVisible);
        Assert.False(viewModel.HasFilteredEntries);
    }

    [Fact]
    public async Task CloseCommand_HidesDialog()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "Launcher started");
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsVisible);

        viewModel.CloseCommand.Execute(null);

        Assert.False(viewModel.IsVisible);
    }

    [Fact]
    public async Task OpenCommand_WhenTextLogIsOpenForWriting_ShowsEntry()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            [
                "2026-06-22T00:27:57.4750472+08:00 [ERR] Launcher failed",
                "text failure"
            ]);
        using var activeWriter = new FileStream(
            logger.LogFilePath,
            FileMode.Open,
            FileAccess.Write,
            FileShare.ReadWrite);
        var viewModel = CreateViewModel();

        await viewModel.OpenCommand.ExecuteAsync(null);

        var entry = Assert.Single(viewModel.FilteredEntries);
        Assert.Equal("Launcher failed", entry.Title);
        Assert.Equal("text failure", entry.Details);
        Assert.Equal(LogEntrySeverity.Error, entry.Severity);
    }

    [Fact]
    public async Task OpenCommand_ShowsFirstLineMessageInDetailsNotInTitle()
    {
        await logger.LogAsync(LogEntrySeverity.Info, "GameLaunch", "Game launched");
        logger.Dispose();

        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        var entry = Assert.Single(viewModel.FilteredEntries);
        Assert.Equal("GameLaunch", entry.Title);
        Assert.Equal("Game launched", entry.Details);
    }

    [Fact]
    public async Task OpenCommand_WithInfoEntries_ShowsThemIncludingSessionBoundaries()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            [
                "2026-06-22T00:27:57.4750472+08:00 [INF] Session started",
                "Version: 1.0.0  CommitSha: abc1234",
                "2026-06-22T00:28:00.0000000+08:00 [INF] Wallpaper applied",
                "2026-06-22T00:29:00.0000000+08:00 [INF] Session ended"
            ]);
        var viewModel = CreateViewModel();

        await viewModel.OpenCommand.ExecuteAsync(null);
        viewModel.SetFilterInfoCommand.Execute(null);

        Assert.Equal(3, viewModel.FilteredEntries.Count);
        Assert.All(viewModel.FilteredEntries, e => Assert.Equal(LogEntrySeverity.Info, e.Severity));
        Assert.Contains(viewModel.FilteredEntries, e => e.Title == "Session started");
        Assert.Contains(viewModel.FilteredEntries, e => e.Title == "Wallpaper applied");
        Assert.Contains(viewModel.FilteredEntries, e => e.Title == "Session ended");
    }

    [Fact]
    public async Task OpenCommand_WithSixHundredEntries_LoadsLatestFiveHundred()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            Enumerable.Range(0, 600).Select(index =>
                $"2026-06-22T00:27:57.4750472+08:00 [INF] Entry {index:D3}"));
        var viewModel = CreateViewModel();

        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.Equal(500, viewModel.FilteredEntries.Count);
        Assert.Equal("Entry 100", viewModel.FilteredEntries[0].Title);
        Assert.Equal("Entry 599", viewModel.FilteredEntries[^1].Title);
        Assert.True(viewModel.HasEarlierEntries);
    }

    [Fact]
    public async Task LoadEarlierCommand_AfterInitialPage_LoadsPreviousFiveHundred()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            Enumerable.Range(0, 600).Select(index =>
                $"2026-06-22T00:27:57.4750472+08:00 [INF] Entry {index:D3}"));
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        await viewModel.LoadEarlierCommand.ExecuteAsync(null);

        Assert.Equal(600, viewModel.FilteredEntries.Count);
        Assert.Equal("Entry 000", viewModel.FilteredEntries[0].Title);
        Assert.False(viewModel.HasEarlierEntries);
    }

    [Fact]
    public async Task LoadEarlierCommand_AfterInitialOpen_UsesCachedEntriesWithoutReloading()
    {
        var entries = Enumerable.Range(0, 600)
            .Select(index => new LogEntryDisplay
            {
                TimestampText = "2026-06-22 00:27:57",
                SeverityLabel = "INFO",
                Title = $"Entry {index:D3}",
                Details = "",
                Severity = LogEntrySeverity.Info
            })
            .ToArray();
        var loadCount = 0;
        var viewModel = new LogViewerDialogViewModel(
            logger,
            new LocalizationService(),
            new LocalDiagnostics(),
            _ =>
            {
                loadCount++;
                return Task.FromResult<IReadOnlyList<LogEntryDisplay>>(entries);
            });

        await viewModel.OpenCommand.ExecuteAsync(null);
        await viewModel.LoadEarlierCommand.ExecuteAsync(null);

        Assert.Equal(1, loadCount);
        Assert.Equal(600, viewModel.FilteredEntries.Count);
        Assert.Equal("Entry 000", viewModel.FilteredEntries[0].Title);
        Assert.False(viewModel.HasEarlierEntries);

        // 关闭会清空缓存，使下次打开重新加载最新条目。
        viewModel.CloseCommand.Execute(null);
        await viewModel.OpenCommand.ExecuteAsync(null);
        Assert.Equal(2, loadCount);
    }

    [Fact]
    public async Task FilterText_WhenChangedAgainBeforeDebounce_CompletesLatestSearchOnly()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            [
                "2026-06-22T00:27:57.4750472+08:00 [INF] First entry",
                "2026-06-22T00:28:57.4750472+08:00 [INF] Second entry"
            ]);
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        viewModel.FilterText = "First";
        viewModel.FilterText = "Second";
        await viewModel.PendingFilterTask.WaitAsync(TimeSpan.FromSeconds(5));

        var entry = Assert.Single(viewModel.FilteredEntries);
        Assert.Equal("Second entry", entry.Title);
    }

    [Fact]
    public async Task OpenCommand_AfterLogFileGrows_IncludesNewEntry()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            ["2026-06-22T00:27:57.4750472+08:00 [INF] Existing entry"]);
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);
        await File.AppendAllLinesAsync(
            logger.LogFilePath,
            ["2026-06-22T00:28:57.4750472+08:00 [INF] Appended entry"]);

        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.FilteredEntries.Count);
        Assert.Equal("Appended entry", viewModel.FilteredEntries[^1].Title);
    }

    [Fact]
    public void SetFilterAll_ResetsSeverityFilter()
    {
        var viewModel = CreateViewModel();
        viewModel.SetFilterErrorCommand.Execute(null);

        viewModel.SetFilterAllCommand.Execute(null);

        Assert.Null(viewModel.SeverityFilter);
        Assert.True(viewModel.IsFilterAllActive);
    }

    [Fact]
    public async Task Dispose_CancelsPendingDebouncedFilterWithoutApplyingIt()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            ["2026-06-22T00:27:57.4750472+08:00 [INF] Kept entry"]);
        var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);
        Assert.Single(viewModel.FilteredEntries);

        viewModel.FilterText = "no-match";
        var pending = viewModel.PendingFilterTask;
        viewModel.Dispose();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Single(viewModel.FilteredEntries);
    }

    [Fact]
    public async Task FilterText_WhenWhitespaceOnly_ShowsAllLoadedEntries()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            [
                "2026-06-22T00:27:57.4750472+08:00 [INF] First entry",
                "2026-06-22T00:28:57.4750472+08:00 [WRN] Second entry"
            ]);
        using var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        viewModel.FilterText = "   \t  ";
        await viewModel.PendingFilterTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, viewModel.FilteredEntries.Count);
        Assert.False(viewModel.IsEmpty);
    }

    [Fact]
    public async Task FilterText_MatchesCaseInsensitivelyAcrossTitleAndDetails()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            [
                "2026-06-22T00:27:57.4750472+08:00 [ERR] [Download] Timeout on MirrorAlpha",
                "2026-06-22T00:28:57.4750472+08:00 [INF] [Startup] Normal startup"
            ]);
        using var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        viewModel.FilterText = "mirroralpha";
        await viewModel.PendingFilterTask.WaitAsync(TimeSpan.FromSeconds(5));

        var entry = Assert.Single(viewModel.FilteredEntries);
        Assert.Contains("MirrorAlpha", entry.Title + entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilterAndCopy_IncludeLinesBeyondTheCollapsedPreview()
    {
        var details = string.Join('\n', Enumerable.Range(1, 16).Select(i => $"Line {i}"));
        await File.WriteAllTextAsync(logger.LogFilePath,
            $"2026-06-22T00:27:57.4750472+08:00 [ERR] [Download] {details}\n2026-06-22T00:28:57.4750472+08:00 [INF] Another entry");
        using var vm = CreateViewModel();
        await vm.OpenCommand.ExecuteAsync(null);
        vm.FilterText = "Line 16";
        await vm.PendingFilterTask.WaitAsync(TimeSpan.FromSeconds(5));
        var entry = Assert.Single(vm.FilteredEntries);
        Assert.False(entry.IsExpanded);
        string? copied = null;
        await vm.CopyDetailsAsync(entry, text => { copied = text; return Task.CompletedTask; });
        Assert.Equal(details, copied);
    }

    [Fact]
    public async Task LoadEarlierCommand_WhenAllEntriesAlreadyLoaded_CannotExecute()
    {
        await File.WriteAllLinesAsync(
            logger.LogFilePath,
            ["2026-06-22T00:27:57.4750472+08:00 [INF] Only entry"]);
        using var viewModel = CreateViewModel();
        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasEarlierEntries);
        Assert.False(viewModel.LoadEarlierCommand.CanExecute(null));
    }

    [Fact]
    public void SeverityFilters_ExposeAllSevenFiltersAndRefreshOnLanguageAndSelectionChange()
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.English);
        using var viewModel = new LogViewerDialogViewModel(
            logger, localizer, new LocalDiagnostics());

        Assert.Equal(7, viewModel.SeverityFilters.Count);
        Assert.Equal(
            [null, LogEntrySeverity.Verbose, LogEntrySeverity.Debug, LogEntrySeverity.Info,
                LogEntrySeverity.Warn, LogEntrySeverity.Error, LogEntrySeverity.Fatal],
            viewModel.SeverityFilters.Select(f => f.Severity).ToArray());
        Assert.True(viewModel.SeverityFilters[0].IsActive);
        Assert.All(viewModel.SeverityFilters.Skip(1), f => Assert.False(f.IsActive));

        var englishAllLabel = viewModel.SeverityFilters[0].Label;
        viewModel.SeverityFilters[5].SelectCommand.Execute(null);
        Assert.Equal(LogEntrySeverity.Error, viewModel.SeverityFilter);
        Assert.False(viewModel.SeverityFilters[0].IsActive);
        Assert.True(viewModel.SeverityFilters[5].IsActive);

        localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
        viewModel.RefreshLocalizedText();
        Assert.NotEqual(englishAllLabel, viewModel.SeverityFilters[0].Label);
        Assert.Equal(localizer.T(LocalizationKeys.LogFilterAll), viewModel.SeverityFilters[0].Label);
    }

    private LogViewerDialogViewModel CreateViewModel() =>
        new(logger, new LocalizationService(), new LocalDiagnostics());

    public void Dispose()
    {
        logger.Dispose();
        tempDir.Dispose();
    }
}
