using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class LauncherToolsViewModelTests
{
    [Fact]
    public async Task ShowActivity_WithLegacyTotalsAndExpiredIntervals_KeepsTotalsAndPrunesExpiredIntervals()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var cutoff = PlayInterval.Timestamp(now.Date.AddDays(-29));
        var store = new ActivityStore(dir.DataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(dir.DataRoot.ActivityPath)!);
        await File.WriteAllTextAsync(dir.DataRoot.ActivityPath, """{"schemaVersion":1,"seconds":3600,"sessions":1,"intervals":[],"recent":[]}""");
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var tools = graph.MainWindow.Tools;
        await tools.ShowActivityCommand.ExecuteAsync(null);
        Assert.True(tools.Chart!.Empty);
        Assert.Equal(0, tools.Chart.Bars[0].Fraction);
        Assert.Equal("—", tools.Chart.Peak);

        await WriteActivityAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 3600,
            Intervals = [new(cutoff - 600, cutoff), new(cutoff - 60, cutoff + 90)]
        });
        await tools.ShowActivityCommand.ExecuteAsync(null);
        tools.PlayRange = PlayTimeChart.Month;
        Assert.Equal(90, tools.Chart.Seconds);
        var saved = await store.ReadAsync(now);
        Assert.Equal(3600, saved!.Seconds);
        Assert.Equal(new PlayInterval(cutoff, cutoff + 90), Assert.Single(saved.Intervals));
    }

    [Fact]
    public async Task TodayPlayTimeText_WhenSessionRuns_CombinesSavedAndLiveDurationWithoutOpeningHistory()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var midnight = PlayInterval.Timestamp(now.Date);
        await WriteActivityAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 3540,
            Intervals = [new(midnight + 60, midnight + 3600)]
        });
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new()
        {
            GetLocalNow = () => now,
            DispatchToUi = action => { action(); return Task.CompletedTask; }
        });
        var vm = graph.MainWindow;
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings());
        await vm.Tools.FlushAsync();
        var localizer = graph.Get<LocalizationService>();
        Assert.True(vm.Tools.ShowPlayTime);
        Assert.Equal(localizer.F(LocalizationKeys.PlayTimeToday, 0L, 59L), vm.Tools.TodayPlayTimeText);
        var monitor = Assert.IsType<FakeGameSessionMonitor>(graph.Get<IGameSessionMonitor>());
        monitor.Transition(GameSessionState.Running);
        now = now.AddMinutes(2);
        Assert.Equal(localizer.F(LocalizationKeys.PlayTimeToday, 1L, 1L), vm.Tools.TodayPlayTimeText);
        monitor.Transition(GameSessionState.Exited);
        await vm.Tools.FlushAsync();
        Assert.Equal(localizer.F(LocalizationKeys.PlayTimeToday, 1L, 1L), vm.Tools.TodayPlayTimeText);
        Assert.False(vm.Tools.ActivityVisible);
    }

    [Fact]
    public async Task TodayPlayTimeText_WithHistoricalAndLiveIntervals_CountsOnlyLocalDay()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 1, 30, 0);
        var midnight = PlayInterval.Timestamp(now.Date);
        await WriteActivityAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 7200,
            Intervals = [new(midnight - 3600, midnight - 1800), new(midnight + 600, midnight + 1800)]
        });
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var tools = graph.MainWindow.Tools;
        await tools.ShowActivityCommand.ExecuteAsync(null);
        var localizer = graph.Get<LocalizationService>();
        tools.RefreshPlayTime();
        Assert.Equal(localizer.F(LocalizationKeys.PlayTimeToday, 0L, 20L), tools.TodayPlayTimeText);
        var monitor = Assert.IsType<FakeGameSessionMonitor>(graph.Get<IGameSessionMonitor>());
        monitor.Transition(GameSessionState.Running);
        now = now.AddMinutes(10);
        tools.RefreshPlayTime();
        Assert.Equal(localizer.F(LocalizationKeys.PlayTimeToday, 0L, 30L), tools.TodayPlayTimeText);
        await tools.FlushAsync();
    }

    [Fact]
    public async Task SessionAndTaskTracking_WhenRecordingEnabledAndDisabled_PersistsOnlyEnabledRecords()
    {
        using var dir = TestDirectory.Create();
        var now = LauncherTestGraph.DefaultLocalNow;
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var vm = graph.MainWindow;
        var monitor = Assert.IsType<FakeGameSessionMonitor>(graph.Get<IGameSessionMonitor>());
        monitor.Transition(GameSessionState.Starting);
        now = now.AddMinutes(1);
        monitor.Transition(GameSessionState.Running);
        now = now.AddMinutes(3);
        monitor.Transition(GameSessionState.Exited);
        vm.Operations.BeginTask(GameOperationKind.Repair, false);
        ((IGameOperationJourneyHost)vm.Operations).Present(new GameOperationPresentation.Completed(new() { Success = true }));
        await vm.Tools.FlushAsync();
        var data = await new ActivityStore(dir.DataRoot).ReadAsync(now);
        Assert.NotNull(data);
        Assert.Equal(180, data.Seconds);
        var interval = Assert.Single(data.Intervals);
        Assert.Equal(180, interval.End - interval.Start);
        Assert.Equal(1, data.Sessions);
        Assert.True(Assert.Single(data.Recent).Repair);
        await vm.Tools.ShowActivityCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.Tools.LifetimeSummary);
        Assert.NotEmpty(vm.Tools.TaskHistory);
        Assert.DoesNotContain("\u00B7", vm.Tools.TaskHistory, StringComparison.Ordinal);

        vm.Tools.RequestClearCommand.Execute(null);
        await vm.Tools.ClearActivityCommand.ExecuteAsync(null);
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { RecordActivity = false });
        monitor.Transition(GameSessionState.Running);
        now = now.AddMinutes(2);
        monitor.Transition(GameSessionState.Exited);
        await vm.Tools.FlushAsync();
        var cleared = await new ActivityStore(dir.DataRoot).ReadAsync(now);
        Assert.NotNull(cleared);
        Assert.Equal(0, cleared.Seconds);
        Assert.Empty(cleared.Recent);
        Assert.Empty(cleared.Intervals);
    }

    [Fact]
    public async Task ShowActivity_WithCorruptFile_PreservesFileUntilExplicitClear()
    {
        using var dir = TestDirectory.Create();
        using var graph = LauncherTestGraph.Create(dir.DataRoot);
        var tools = graph.MainWindow.Tools;
        Directory.CreateDirectory(Path.GetDirectoryName(dir.DataRoot.ActivityPath)!);
        foreach (var broken in new[] { "{", "null", """{"schemaVersion":1,"seconds":0,"sessions":0,"intervals":[],"recent":[null]}""" })
        {
            await File.WriteAllTextAsync(dir.DataRoot.ActivityPath, broken);
            await tools.ShowActivityCommand.ExecuteAsync(null);
            Assert.Equal(graph.Get<LocalizationService>().T(LocalizationKeys.ToolsFailed), tools.ActivityError);
            Assert.True(tools.HasActivityError);
            Assert.True(tools.CanClearActivity);
            Assert.Equal("", tools.LifetimeSummary);
            Assert.Equal("", tools.TaskHistory);
            Assert.Empty(tools.RecentTasks);
            tools.RequestClearCommand.Execute(null);
            tools.CancelClearCommand.Execute(null);
            await tools.ClearActivityCommand.ExecuteAsync(null);
            Assert.Equal(broken, await File.ReadAllTextAsync(dir.DataRoot.ActivityPath));
        }
        tools.RequestClearCommand.Execute(null);
        await tools.ClearActivityCommand.ExecuteAsync(null);
        Assert.NotNull(await new ActivityStore(dir.DataRoot).ReadAsync(LauncherTestGraph.DefaultLocalNow));
    }

    [Fact]
    public async Task ClearActivity_WhenResetFails_ReportsErrorInActivityError()
    {
        using var dir = TestDirectory.Create();
        using var graph = LauncherTestGraph.Create(dir.DataRoot, alterProductionRegistrations:
            services => services.AddSingleton<IActivityStore>(new FailingResetActivityStore()));
        var tools = graph.MainWindow.Tools;
        await tools.ShowActivityCommand.ExecuteAsync(null);
        Assert.NotNull(tools.Chart);

        tools.RequestClearCommand.Execute(null);
        await tools.ClearActivityCommand.ExecuteAsync(null);

        Assert.Equal(graph.Get<LocalizationService>().T(LocalizationKeys.ToolsFailed), tools.ActivityError);
        Assert.True(tools.HasActivityError);
        Assert.Equal("", tools.LifetimeSummary);
        Assert.Null(tools.Chart);
        Assert.Equal("", tools.TaskHistory);
        Assert.Empty(tools.RecentTasks);
    }

    [Fact]
    public async Task ReportPresentation_ComputesNaturalDurationsReadoutTasksAndSnackbar()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 18, 0, 0);
        var stamp = PlayInterval.Timestamp(now.AddHours(-2));
        await WriteActivityAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 5400,
            Sessions = 2,
            Intervals = [new(stamp, stamp + 5400)],
            Recent =
            [
                new(now.AddMinutes(-30), Repair: true, Success: true, Stopped: false),
                new(now.AddMinutes(-20), Repair: false, Success: false, Stopped: true),
                new(now.AddMinutes(-10), Repair: false, Success: false, Stopped: false)
            ]
        });
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var localizer = graph.Get<LocalizationService>();
        var tools = graph.MainWindow.Tools;

        await tools.OpenReportPanelCommand.ExecuteAsync(null);

        Assert.Equal(localizer.F(LocalizationKeys.PlayDurationHoursMinutes, 1L, 30L), tools.RangeTotalDisplay);
        Assert.Equal(localizer.F(LocalizationKeys.PlayDurationMinutes, 12L), tools.RangeAverageDisplay);
        Assert.Equal(localizer.F(LocalizationKeys.PlayDurationHoursMinutes, 1L, 30L), tools.RangePeakDisplay);
        Assert.Equal("12/26", tools.RangePeakCaption);
        Assert.Equal(localizer.F(LocalizationKeys.PlayChartPeakScale, "01:30:00"), tools.ChartReadoutText);
        Assert.True(tools.HasRecentTasks);
        Assert.Equal(3, tools.RecentTasks.Length);
        Assert.True(tools.RecentTasks[0].IsSuccess);
        Assert.True(tools.RecentTasks[1].IsStopped);
        Assert.True(tools.RecentTasks[2].IsFailed);

        var bar = tools.Chart!.Bars[^1];
        tools.HoveredBar = bar;
        Assert.Equal(bar.Detail, tools.ChartReadoutText);

        tools.PlayRange = PlayTimeChart.Month;
        Assert.Null(tools.HoveredBar);
        Assert.Equal(localizer.F(LocalizationKeys.PlayDurationMinutes, 3L), tools.RangeAverageDisplay);

        var snackbar = graph.Get<SnackbarService>();
        string? shownMessage = null;
        snackbar.MessageEnqueued += item => shownMessage = item.Message;

        tools.RequestClearCommand.Execute(null);
        await tools.ClearActivityCommand.ExecuteAsync(null);

        Assert.Equal(localizer.T(LocalizationKeys.ActivityCleared), shownMessage);
        Assert.False(tools.HasActivityData);
        Assert.False(tools.CanClearActivity);
        Assert.Equal("—", tools.RangeTotalDisplay);
        Assert.Equal("—", tools.RangePeakDisplay);
        Assert.Equal("", tools.RangePeakCaption);
    }

    [Fact]
    public async Task ClearAndTaskHistory_DuringLiveSession_ResetsLiveTimeAndKeepsLatestTenOutcomes()
    {
        using var dir = TestDirectory.Create();
        var now = LauncherTestGraph.DefaultLocalNow;
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var vm = graph.MainWindow;
        var monitor = Assert.IsType<FakeGameSessionMonitor>(graph.Get<IGameSessionMonitor>());
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { RecordActivity = false });
        monitor.Transition(GameSessionState.Running);
        now = now.AddHours(2);
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { RecordActivity = true });
        now = now.AddMinutes(4);
        await vm.Tools.ShowActivityCommand.ExecuteAsync(null);
        Assert.Equal(graph.Get<LocalizationService>().F(LocalizationKeys.PlaySummary, 0L, 4L, 1), vm.Tools.LifetimeSummary);
        vm.Tools.RequestClearCommand.Execute(null);
        await vm.Tools.ClearActivityCommand.ExecuteAsync(null);
        for (int i = 0; i < 12; i++)
        {
            now = now.AddMinutes(1);
            vm.Operations.BeginTask(GameOperationKind.Download, false);
            ((IGameOperationJourneyHost)vm.Operations).Present(new GameOperationPresentation.Completed(new()
            {
                ErrorCode = i % 2 == 0 ? GameOperationErrorCode.Stopped : GameOperationErrorCode.System
            }));
        }
        await vm.Tools.FlushAsync();
        await vm.Tools.ShowActivityCommand.ExecuteAsync(null);
        var data = await new ActivityStore(dir.DataRoot).ReadAsync(now);
        Assert.NotNull(data);
        Assert.Equal(720, data.Seconds);
        Assert.Equal(10, data.Recent.Length);
        Assert.Equal(now, data.Recent[0].At);
        Assert.True(data.Recent[1].Stopped);
        Assert.Contains(graph.Get<LocalizationService>().T(LocalizationKeys.ActivityFailed), vm.Tools.TaskHistory);
    }

    [Fact]
    public async Task OpenPlayTimeCommand_WhenExecuted_AwaitsReportDataLoad()
    {
        using var dir = TestDirectory.Create();
        var now = new DateTime(2026, 12, 26, 12, 0, 0);
        var stamp = PlayInterval.Timestamp(now.AddHours(-1));
        await WriteActivityAsync(dir.DataRoot.ActivityPath, new ActivityData
        {
            Seconds = 3600,
            Sessions = 1,
            Intervals = [new(stamp, stamp + 3600)]
        });
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new() { GetLocalNow = () => now });
        var vm = graph.MainWindow;

        await vm.OpenPlayTimeCommand.ExecuteAsync(null);

        Assert.True(vm.Tools.IsReportPanelVisible);
        Assert.NotNull(vm.Tools.Chart);
        Assert.Equal("01:00:00", vm.Tools.Chart.Total);
    }

    [Fact]
    public void ApplyLanguage_WhenLanguageChanges_RefreshesToolsTooltipOnce()
    {
        using var dir = TestDirectory.Create();
        using var graph = LauncherTestGraph.Create(dir.DataRoot);
        var vm = graph.MainWindow;
        var tooltipChanges = 0;
        vm.Tools.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(LauncherToolsViewModel.ToolTipText))
                tooltipChanges++;
        };

        vm.Shell.ApplyLanguage(LauncherLanguages.Japanese, hasSnapshot: false);

        Assert.Equal(1, tooltipChanges);
    }

    [Fact]
    public async Task PreferencesTransfer_WhenExportedAndImported_RoundTripsDraftWithoutPrivateData()
    {
        using var dir = TestDirectory.Create();
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new()
        {
            FilePicker = new StubFilePickerService { FolderPicker = (_, _) => Task.FromResult<string?>(dir.Path) }
        });
        var vm = graph.MainWindow;
        var editor = vm.Settings.Editor;
        editor.ApplySnapshot(new LauncherSettings { ThemeMode = ThemeModes.Dark, ResourcePanelUid = "ABCDEFGH", GamePath = "private-path" });
        await vm.Tools.ExportPreferencesCommand.ExecuteAsync(null);
        var path = dir.Sub(LauncherPaths.PortablePreferencesFileName);
        var json = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("ABCDEFGH", json);
        Assert.DoesNotContain("private-path", json);
        editor.ApplySnapshot(new LauncherSettings { ThemeMode = ThemeModes.Light, GamePath = "original" });
        await vm.Tools.ImportPreferencesCommand.ExecuteAsync(null);
        Assert.Equal(ThemeModes.Dark, editor.Current.ThemeMode);
        Assert.Equal("original", editor.Current.GamePath);
        Assert.True(editor.IsDirty);
        editor.Discard();
        await File.WriteAllTextAsync(path, "{}");
        await vm.Tools.ImportPreferencesCommand.ExecuteAsync(null);
        Assert.False(editor.IsDirty);
        await vm.Tools.ExportPreferencesCommand.ExecuteAsync(null);
        Assert.Equal("{}", await File.ReadAllTextAsync(path));
        foreach (var bad in new[] { "null", new string(' ', PortablePreferences.MaxFileSizeBytes + 1) })
        {
            await File.WriteAllTextAsync(path, bad);
            await vm.Tools.ImportPreferencesCommand.ExecuteAsync(null);
            Assert.False(editor.IsDirty);
            Assert.Equal(graph.Get<LocalizationService>().T(LocalizationKeys.TransferFailed), vm.Tools.TransferResult);
            Assert.Equal(MessageSeverity.Error, vm.Tools.TransferSeverity);
        }
    }

    [Fact]
    public async Task PreferencesTransfer_WhileInProgressOrSettingsSaving_BlocksConcurrentExecutionAndMutation()
    {
        using var dir = TestDirectory.Create();
        var exportedPath = dir.Sub(LauncherPaths.PortablePreferencesFileName);
        await PortablePreferences.From(new LauncherSettings { ThemeMode = ThemeModes.Dark }).WriteNewFileAsync(exportedPath);

        var pickerGate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pickerCalls = 0;
        using var graph = LauncherTestGraph.Create(dir.DataRoot, new()
        {
            FilePicker = new StubFilePickerService
            {
                FolderPicker = (_, _) =>
                {
                    pickerCalls++;
                    return pickerGate.Task;
                }
            }
        });
        var vm = graph.MainWindow;
        vm.Settings.Editor.ApplySnapshot(new LauncherSettings { ThemeMode = ThemeModes.Light });

        var importTask = vm.Tools.ImportPreferencesCommand.ExecuteAsync(null);
        Assert.True(vm.Tools.IsTransferring);
        Assert.False(vm.Tools.ImportPreferencesCommand.CanExecute(null));
        Assert.False(vm.Tools.ExportPreferencesCommand.CanExecute(null));

        await vm.Tools.ExportPreferencesCommand.ExecuteAsync(null);
        Assert.Equal(1, pickerCalls);

        vm.Settings.IsSaving = true;
        pickerGate.SetResult(dir.Path);
        await importTask;

        Assert.False(vm.Tools.IsTransferring);
        Assert.Equal(ThemeModes.Light, vm.Settings.Editor.Current.ThemeMode);
        Assert.False(vm.Settings.Editor.IsDirty);
        Assert.False(vm.Tools.ImportPreferencesCommand.CanExecute(null));
        Assert.False(vm.Tools.ExportPreferencesCommand.CanExecute(null));

        vm.Settings.IsSaving = false;
        Assert.True(vm.Tools.ImportPreferencesCommand.CanExecute(null));
        Assert.True(vm.Tools.ExportPreferencesCommand.CanExecute(null));
    }

    [Fact]
    public async Task DiagnoseCommand_WithMixedEndpointOutcomes_ReportsEachWithoutChangingSource()
    {
        using var dir = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(uri => uri.Host.Contains("github", StringComparison.Ordinal)
            ? new HttpRequestException("private") : "ok");
        using var graph = LauncherTestGraph.Create(dir.DataRoot, alterProductionRegistrations:
            services => services.AddSingleton<IRemoteHttpTransport>(transport));
        var vm = graph.MainWindow;
        var source = vm.Settings.Editor.Current.PatchUrlGroup;
        await vm.Tools.DiagnoseCommand.ExecuteAsync(null);
        Assert.Equal(3, transport.RequestedUris.Count);
        Assert.Contains(" ms", vm.Tools.NetworkResult);
        Assert.Contains(graph.Get<LocalizationService>().T(LocalizationKeys.ProbeFailed), vm.Tools.NetworkResult);
        Assert.Equal(MessageSeverity.Warning, vm.Tools.NetworkSeverity);
        Assert.DoesNotContain("private", vm.Tools.NetworkResult);
        Assert.Equal(source, vm.Settings.Editor.Current.PatchUrlGroup);
        transport.Responder = uri => uri.Host.Contains("github", StringComparison.Ordinal)
            ? new HttpRequestException("internal", null, System.Net.HttpStatusCode.Forbidden)
            : new TaskCanceledException();
        await vm.Tools.DiagnoseCommand.ExecuteAsync(null);
        Assert.Contains("HTTP 403", vm.Tools.NetworkResult);
        Assert.Contains(graph.Get<LocalizationService>().T(LocalizationKeys.ProbeTimeout), vm.Tools.NetworkResult);
        Assert.Equal(MessageSeverity.Error, vm.Tools.NetworkSeverity);

        transport.Responder = _ => "ok";
        await vm.Tools.DiagnoseCommand.ExecuteAsync(null);
        Assert.Equal(MessageSeverity.Success, vm.Tools.NetworkSeverity);
        Assert.DoesNotContain("HTTP 403", vm.Tools.NetworkResult);
        Assert.Equal(source, vm.Settings.Editor.Current.PatchUrlGroup);
    }

    private static Task WriteActivityAsync(string path, ActivityData data)
    {
        var doc = new ActivityStore.ActivityDocument(
            ActivityStore.ActivityDocument.CurrentSchemaVersion,
            data.Seconds,
            data.Sessions,
            data.Intervals
                .Select(i => new ActivityStore.PlayIntervalDocument(
                    DateTimeOffset.FromUnixTimeSeconds(i.Start).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    DateTimeOffset.FromUnixTimeSeconds(i.End).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture)))
                .ToArray(),
            data.Recent
                .Select(e => new ActivityStore.ActivityEntryDocument(
                    new DateTimeOffset(DateTime.SpecifyKind(e.At, DateTimeKind.Local)).ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                    e.Repair,
                    e.Success,
                    e.Stopped))
                .ToArray());
        return AtomicJsonFileStore.WriteAsync(path, doc, CoreStrictStorageJsonContext.Default.ActivityDocument);
    }

    private sealed class FailingResetActivityStore : IActivityStore
    {
        public Task<ActivityData?> ReadAsync(DateTime localNow) => Task.FromResult<ActivityData?>(new ActivityData
        {
            Seconds = 3600,
            Sessions = 1
        });

        public Task<ActivityData?> UpdateAsync(DateTime localNow, Func<ActivityData, ActivityData> change) =>
            Task.FromResult<ActivityData?>(change(new ActivityData()));

        public Task<ActivityData?> ResetAsync(DateTime localNow) => Task.FromResult<ActivityData?>(null);

        public Task FlushAsync() => Task.CompletedTask;
    }
}
