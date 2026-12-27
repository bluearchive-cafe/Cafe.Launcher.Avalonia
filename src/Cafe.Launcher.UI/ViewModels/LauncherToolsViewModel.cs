using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>Local activity, connectivity checks and portable settings for the settings pages.</summary>
internal sealed partial class LauncherToolsViewModel : ObservableObject, IDisposable, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly GameOperationsViewModel operations;
    private readonly IGameSessionMonitor monitor;
    private readonly PresentationEnvironment environment;
    private readonly LauncherDataRoot root;
    private readonly LocalizationService text;
    private readonly SettingsEditor editor;
    private readonly IFilePickerService picker;
    private readonly IRemoteHttpTransport transport;
    private readonly string userAgent;
    private readonly LauncherProductProfile product;
    private readonly YostarGameProfile game;
    private readonly Lock gate = new();
    private Task pending = Task.CompletedTask;
    private DateTime? started;
    private bool disposed;
    private bool recording;
    private ActivityData? savedActivity;
    [ObservableProperty] private PlayTimeChart? chart;
    [ObservableProperty] private string playRange = PlayTimeChart.Week;
    [ObservableProperty] private string rangeAverageLabel = "";
    [ObservableProperty] private string lifetimeSummary = "";
    [ObservableProperty] private string taskHistory = "";

    partial void OnPlayRangeChanged(string value) => RefreshPlayTime();
    [ObservableProperty] private bool showPlayTime;
    [ObservableProperty] private bool playTimeHoverExpanded;
    [ObservableProperty] private bool isReportPanelVisible;

    /// <summary>今日游玩时长，主界面时钟入口悬停时显示。</summary>
    public string TodayPlayTimeText
    {
        get
        {
            var now = environment.GetLocalNow();
            var start = PlayInterval.Timestamp(now.Date);
            var end = PlayInterval.Timestamp(now);
            ActivityData? data;
            DateTime? liveStart;
            lock (gate)
            {
                data = savedActivity;
                liveStart = started;
            }
            var seconds = data?.Intervals.Sum(item => item.Overlap(start, end)) ?? 0;
            if (liveStart is { } time) seconds += new PlayInterval(PlayInterval.Timestamp(time), end).Overlap(start, end);
            return text.F(LocalizationKeys.PlayTimeToday, seconds / 3600, seconds / 60 % 60);
        }
    }

    /// <summary>历史累计游玩时长，未加载时回退为活动标题。</summary>
    public string PlayTimeText
    {
        get
        {
            lock (gate)
            {
                if (savedActivity?.Seconds is not { } seconds) return text.T(LocalizationKeys.ActivityTitle);
                if (started is { } start) seconds += Math.Max(0, PlayInterval.Timestamp(environment.GetLocalNow()) - PlayInterval.Timestamp(start));
                return text.F(LocalizationKeys.PlayTimeTotal, seconds / 3600, seconds / 60 % 60);
            }
        }
    }

    /// <summary>刷新主界面时长文本；报告已加载时一并重建当前区间的图表与任务摘要。</summary>
    public void RefreshPlayTime()
    {
        OnPropertyChanged(nameof(PlayTimeText));
        OnPropertyChanged(nameof(TodayPlayTimeText));
        if (!ActivityVisible) return;
        ActivityData? data;
        DateTime? start;
        lock (gate)
        {
            data = savedActivity;
            start = started;
        }
        if (data is null) return;
        var now = environment.GetLocalNow();
        PlayInterval? live = start is { } time
            ? new PlayInterval(PlayInterval.Timestamp(time), PlayInterval.Timestamp(now)) : null;
        Chart = PlayTimeChart.Build(PlayRange, now, data.Intervals, live);
        RangeAverageLabel = text.T(PlayRange == PlayTimeChart.Day ? LocalizationKeys.PlayHourlyAverage : LocalizationKeys.PlayDailyAverage);
        var total = data.Seconds + (live is { } span ? Math.Max(0, span.End - span.Start) : 0);
        LifetimeSummary = text.F(LocalizationKeys.PlaySummary, total / 3600, total / 60 % 60,
            data.Sessions + (live.HasValue ? 1 : 0));
        TaskHistory = string.Join(Environment.NewLine, data.Recent.Select(item =>
            $"{item.At:g}   "
            + text.T(item.Repair ? LocalizationKeys.Repair : LocalizationKeys.ActivityDownload)
            + "   "
            + text.T(item.Success ? LocalizationKeys.ActivitySuccess :
                item.Stopped ? LocalizationKeys.OperationStopped : LocalizationKeys.ActivityFailed)));
        ActivitySummary = LifetimeSummary + (TaskHistory.Length == 0 ? "" : Environment.NewLine + TaskHistory);
    }

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    public void RefreshLocalizedText()
    {
        RefreshPlayTime();
        ToolTipText = text.T(LocalizationKeys.PlayTimeTodayTooltip);
        OnPropertyChanged(nameof(ToolTipText));
    }

    /// <summary>主界面时钟图标的本地化工具提示。</summary>
    public string ToolTipText { get; private set; } = "";

    [ObservableProperty] private bool confirmingClear;
    [ObservableProperty] private bool activityVisible;

    [ObservableProperty] private string activitySummary = "";
    [ObservableProperty] private string networkResult = "";
    [ObservableProperty] private string transferResult = "";

    /// <summary>初始化本地活动、网络诊断与便携偏好呈现模型并订阅会话与任务事件。</summary>
    public LauncherToolsViewModel(GameOperationsViewModel operations, IGameSessionMonitor monitor,
        PresentationEnvironment environment, LauncherDataRoot root, LocalizationService text,
        SettingsEditor editor, IFilePickerService picker, IRemoteHttpTransport transport,
        LauncherProductProfile product, YostarGameProfile game, LauncherBuildIdentity build)
    {
        this.operations = operations;
        this.monitor = monitor;
        this.environment = environment;
        this.root = root;
        this.text = text;
        this.editor = editor;
        this.picker = picker;
        this.transport = transport;
        this.product = product;
        this.game = game;
        userAgent = build.UserAgent;
        ToolTipText = text.T(LocalizationKeys.PlayTimeTodayTooltip);
        recording = editor.GetSavedSnapshot().RecordActivity;
        editor.PropertyChanged += SettingsChanged;
        UpdatePlayTimeVisibility();
        monitor.StateChanged += SessionChanged;
        operations.TaskFinished += RecordTask;
    }

    private void UpdatePlayTimeVisibility()
    {
        var show = editor.HasSnapshot && recording;
        if (show == ShowPlayTime) return;
        ShowPlayTime = show;
        if (show)
        {
            lock (gate) _ = LoadActivityAsync();
        }
    }

    private void SettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(SettingsEditor.Current)) return;
        lock (gate)
        {
            var enabled = editor.GetSavedSnapshot().RecordActivity;
            if (enabled != recording)
            {
                recording = enabled;
                started = enabled && monitor.State == GameSessionState.Running ? environment.GetLocalNow() : null;
            }
        }
        UpdatePlayTimeVisibility();
    }

    private void SessionChanged()
    {
        lock (gate)
        {
            if (disposed || !recording) return;
            if (monitor.State == GameSessionState.Running)
                started ??= environment.GetLocalNow();
            else
                EndSession();
        }
    }

    private void EndSession()
    {
        if (started is not { } start) return;
        started = null;
        var interval = new PlayInterval(PlayInterval.Timestamp(start), PlayInterval.Timestamp(environment.GetLocalNow()));
        Queue(data => data with
        {
            Seconds = data.Seconds + Math.Max(0, interval.End - interval.Start),
            Sessions = data.Sessions + 1,
            Intervals = interval.End > interval.Start ? [.. data.Intervals, interval] : data.Intervals
        });
    }

    private void RecordTask(bool repair, GameOperationResult result)
    {
        var entry = new ActivityEntry(environment.GetLocalNow(), repair, result.Success,
            result.ErrorCode == GameOperationErrorCode.Stopped);
        lock (gate)
        {
            if (!disposed && recording) Queue(data => data with { Recent = data.Recent.Prepend(entry).Take(10).ToArray() });
        }
    }

    private Task<ActivityData?> LoadActivityAsync() => Queue(change: null);

    // Process events can arrive on worker threads. Chain read/modify/write under one lock.
    private Task<ActivityData?> Queue(Func<ActivityData, ActivityData>? change, bool reset = false)
    {
        var previous = pending;
        var cutoff = PlayInterval.Timestamp(environment.GetLocalNow().Date.AddDays(-29));
        var task = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            try
            {
                var type = UiStorageJsonContext.Default.ActivityData;
                var data = !reset && File.Exists(root.ActivityPath)
                    ? await AtomicJsonFileStore.ReadAsync(root.ActivityPath, type).ConfigureAwait(false)
                    : new ActivityData();
                if (data?.Recent is null || data.Recent.Any(item => item is null)) return null;
                if (change is not null) data = change(data);
                if (change is not null || data.Intervals.Any(item => item.Start < cutoff))
                {
                    data = data with
                    {
                        Intervals = data.Intervals.Where(item => item.End > cutoff && item.End > item.Start)
                            .Select(item => item with { Start = Math.Max(cutoff, item.Start) }).ToArray()
                    };
                    await AtomicJsonFileStore.WriteAsync(root.ActivityPath, data, type).ConfigureAwait(false);
                }
                bool refresh;
                lock (gate)
                {
                    refresh = !disposed && (savedActivity?.Seconds != data.Seconds || change is not null);
                    savedActivity = data;
                }
                // The storage queue must drain even when the window dispatcher is shutting down.
                if (refresh) _ = environment.InvokeOnUiAsync(() =>
                {
                    if (!disposed) RefreshPlayTime();
                });
                return data;
            }
            catch (Exception ex) when (StorageFailure.IsRecoverableOrInvalidJson(ex))
            {
                return null;
            }
        });
        pending = task;
        return task;
    }

    [RelayCommand]
    private void RequestClear() => ConfirmingClear = true;

    [RelayCommand]
    private void CancelClear() => ConfirmingClear = false;

    [RelayCommand]
    private async Task ClearActivityAsync()
    {
        if (!ConfirmingClear) return;
        ConfirmingClear = false;
        Task<ActivityData?> reset;
        lock (gate)
        {
            if (started.HasValue) started = environment.GetLocalNow();
            reset = Queue(_ => new ActivityData(), reset: true);
        }
        if (await reset is null) ActivitySummary = text.T(LocalizationKeys.ToolsFailed);
        else await ShowActivityAsync();
    }

    [RelayCommand]
    private async Task OpenReportPanelAsync()
    {
        if (disposed) return;
        PlayTimeHoverExpanded = false;
        IsReportPanelVisible = true;
        await ShowActivityAsync();
    }

    [RelayCommand]
    private void CloseReportPanel()
    {
        if (disposed) return;
        IsReportPanelVisible = false;
        ConfirmingClear = false;
    }

    [RelayCommand]
    private async Task ShowActivityAsync()
    {
        ActivityVisible = true;
        Task<ActivityData?> read;
        lock (gate) read = LoadActivityAsync();
        if (await read is null)
        {
            lock (gate) savedActivity = null;
            Chart = null;
            TaskHistory = "";
            LifetimeSummary = ActivitySummary = text.T(LocalizationKeys.ToolsFailed);
            return;
        }
        RefreshPlayTime();
    }

    [RelayCommand]
    private async Task DiagnoseAsync(CancellationToken cancellationToken)
    {
        NetworkResult = text.T(LocalizationKeys.Diagnosing);
        var proxy = editor.Current.ProxyMode;
        var results = await Task.WhenAll(
            ProbeAsync(new Uri(game.OfficialWebsiteUrl), proxy, cancellationToken),
            ProbeAsync(new Uri(new Uri(product.LauncherApiBaseUrl), product.LauncherReleasesPath), proxy, cancellationToken),
            ProbeAsync(new Uri(product.GitHubReleasesApiUrl), proxy, cancellationToken));
        if (!disposed) NetworkResult = string.Join(Environment.NewLine, results);
    }

    private async Task<string> ProbeAsync(Uri target, string proxy, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var watch = Stopwatch.StartNew();
        try
        {
            var body = await transport.GetStreamAsync(target, new RemoteRequestOptions
            {
                ProxyMode = proxy,
                ConfigureRequest = request => request.Headers.UserAgent.ParseAdd(userAgent)
            }, timeout.Token);
            await using var stream = body.Content;
            return $"{target.Host}   {watch.ElapsedMilliseconds} ms";
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or OperationCanceledException)
        {
            var status = ex is HttpRequestException { StatusCode: { } code } ? $"HTTP {(int)code}"
                : text.T(ex is OperationCanceledException ? LocalizationKeys.ProbeTimeout : LocalizationKeys.ProbeFailed);
            return $"{target.Host}   {status}";
        }
    }

    [RelayCommand]
    private Task ExportPreferencesAsync() => TransferPreferencesAsync(import: false);

    [RelayCommand]
    private Task ImportPreferencesAsync() => TransferPreferencesAsync(import: true);

    private async Task TransferPreferencesAsync(bool import)
    {
        TransferResult = "";
        try
        {
            var folder = await picker.PickFolderAsync(text.T(import ? LocalizationKeys.ImportPreferences : LocalizationKeys.ExportPreferences));
            if (folder is null || disposed) return;
            var path = Path.Combine(folder, "Cafe.preferences.json");
            var type = UiStorageJsonContext.Default.PortablePreferences;
            if (import)
            {
                if (new FileInfo(path).Length > 65536) throw new JsonException();
                var value = await AtomicJsonFileStore.ReadAsync(path, type);
                if (disposed) return;
                if (value is null || !value.TryApply(editor.Current)) throw new JsonException();
                TransferResult = text.T(LocalizationKeys.PreferencesImported);
            }
            else
            {
                await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await JsonSerializer.SerializeAsync(file, PortablePreferences.From(editor.GetSavedSnapshot()), type);
                TransferResult = text.F(LocalizationKeys.PreferencesExported, path);
            }
        }
        catch (Exception ex) when (StorageFailure.IsRecoverableOrInvalidJson(ex))
        {
            TransferResult = text.T(LocalizationKeys.TransferFailed);
        }
    }

    /// <summary>结算当前进行中的游戏会话并等待在途的本地活动存储队列写完。</summary>
    public Task FlushAsync()
    {
        lock (gate)
        {
            EndSession();
            return pending;
        }
    }

    /// <summary>退订运行期事件并取消在途的网络诊断请求。</summary>
    public void Dispose()
    {
        lock (gate) disposed = true;
        editor.PropertyChanged -= SettingsChanged;
        monitor.StateChanged -= SessionChanged;
        operations.TaskFinished -= RecordTask;
        DiagnoseCommand.Cancel();
    }
}
