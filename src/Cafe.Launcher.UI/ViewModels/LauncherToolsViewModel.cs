using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>设置页中的本地活动统计、网络连通性诊断与便携配置导入导出 ViewModel。</summary>
internal sealed partial class LauncherToolsViewModel : ObservableObject, IDisposable, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly GameOperationsViewModel operations;
    private readonly IGameSessionMonitor monitor;
    private readonly IActivityStore activityStore;
    private readonly PresentationEnvironment environment;
    private readonly LocalizationService text;
    private readonly SnackbarService snackbarService;
    private readonly SettingsEditor editor;
    private readonly SettingsViewModel settings;
    private readonly IFilePickerService picker;
    private readonly IRemoteHttpTransport transport;
    private readonly string userAgent;
    private readonly LauncherProductProfile product;
    private readonly YostarGameProfile game;
    private readonly Lock gate = new();
    private Task pendingObservation = Task.CompletedTask;
    private DateTime? started;
    private bool disposed;
    private bool recording;
    private ActivityData? savedActivity;

    /// <summary>一次游戏会话结束并写入最新游玩统计后触发。</summary>
    public event Action<ActivityData>? SessionRecorded;
    [ObservableProperty] private PlayTimeChart? chart;
    [ObservableProperty] private string playRange = PlayTimeChart.Week;
    [ObservableProperty] private string rangeAverageLabel = "";
    [ObservableProperty] private string lifetimeSummary = "";
    [ObservableProperty] private string taskHistory = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActivityError))]
    [NotifyPropertyChangedFor(nameof(CanClearActivity))]
    private string activityError = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClearActivity))]
    private bool hasActivityData;
    [ObservableProperty] private bool isLiveSession;
    [ObservableProperty] private string rangeTotalDisplay = "—";
    [ObservableProperty] private string rangeAverageDisplay = "—";
    [ObservableProperty] private string rangePeakDisplay = "—";
    [ObservableProperty] private string rangePeakCaption = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartReadoutText))]
    private string chartPeakScaleText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartReadoutText))]
    private PlayTimeBar? hoveredBar;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentTasks))]
    private ActivityTaskItem[] recentTasks = [];

    /// <summary>指示活动统计当前是否处于加载或清空失败状态。</summary>
    public bool HasActivityError => !string.IsNullOrEmpty(ActivityError);
    /// <summary>指示是否存在近期安装、更新或修复任务记录。</summary>
    public bool HasRecentTasks => RecentTasks.Length > 0;
    /// <summary>指示底栏「清空记录」按钮是否可用（有已存数据或需重置损坏文件时可用）。</summary>
    public bool CanClearActivity => HasActivityData || HasActivityError;
    /// <summary>图表卡右上角实时读数：悬停或聚焦柱体时显示该桶详情，否则显示峰值刻度。</summary>
    public string ChartReadoutText => HoveredBar is { } bar ? bar.Detail : ChartPeakScaleText;

    partial void OnPlayRangeChanged(string value)
    {
        HoveredBar = null;
        RefreshPlayTime();
    }
    [ObservableProperty] private bool showPlayTime;
    [ObservableProperty] private bool playTimeHoverExpanded;
    [ObservableProperty] private bool isReportPanelVisible;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportPreferencesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportPreferencesCommand))]
    private bool isTransferring;

    private bool CanTransferPreferences => !IsTransferring && !settings.IsSaving;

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

    /// <summary>刷新主界面时长文本；报告已加载时一并重建当前区间的图表与任务摘要。</summary>
    public void RefreshPlayTime()
    {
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
        var built = PlayTimeChart.Build(PlayRange, now, data.Intervals, live);
        Chart = built;
        ActivityError = "";
        IsLiveSession = live.HasValue;
        RangeAverageLabel = text.T(PlayRange == PlayTimeChart.Day ? LocalizationKeys.PlayHourlyAverage : LocalizationKeys.PlayDailyAverage);
        RangeTotalDisplay = FormatNaturalDuration(built.Seconds);
        RangeAverageDisplay = FormatNaturalDuration(built.AverageSeconds);
        if (built.PeakBar is { } peak)
        {
            RangePeakDisplay = FormatNaturalDuration(peak.Seconds);
            RangePeakCaption = peak.Label;
            ChartPeakScaleText = text.F(LocalizationKeys.PlayChartPeakScale, peak.Duration);
        }
        else
        {
            RangePeakDisplay = "—";
            RangePeakCaption = "";
            ChartPeakScaleText = "";
        }
        var total = data.Seconds + (live is { } span ? Math.Max(0, span.End - span.Start) : 0);
        LifetimeSummary = text.F(LocalizationKeys.PlaySummary, total / 3600, total / 60 % 60,
            data.Sessions + (live.HasValue ? 1 : 0));
        HasActivityData = total > 0 || data.Sessions > 0 || data.Recent.Length > 0 || live.HasValue;
        RecentTasks = data.Recent.Select(item =>
        {
            var timestamp = item.At.ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            var operation = text.T(item.Repair ? LocalizationKeys.Repair : LocalizationKeys.ActivityDownload);
            var outcome = text.T(item.Success ? LocalizationKeys.ActivitySuccess :
                item.Stopped ? LocalizationKeys.ActivityStopped : LocalizationKeys.ActivityFailed);
            var icon = item.Repair ? MaterialIconKind.WrenchOutline : MaterialIconKind.DownloadOutline;
            return new ActivityTaskItem(
                timestamp,
                operation,
                outcome,
                icon,
                item.Success,
                !item.Success && item.Stopped,
                !item.Success && !item.Stopped,
                $"{operation} {outcome} {timestamp}");
        }).ToArray();
        TaskHistory = string.Join(Environment.NewLine, data.Recent.Select(item =>
            $"{item.At:g}   "
            + text.T(item.Repair ? LocalizationKeys.Repair : LocalizationKeys.ActivityDownload)
            + "   "
            + text.T(item.Success ? LocalizationKeys.ActivitySuccess :
                item.Stopped ? LocalizationKeys.OperationStopped : LocalizationKeys.ActivityFailed)));
    }

    private string FormatNaturalDuration(long seconds)
    {
        if (seconds <= 0) return "—";
        if (seconds < 60) return text.T(LocalizationKeys.PlayDurationLessThanMinute);
        var hours = seconds / 3600;
        var minutes = seconds / 60 % 60;
        if (hours > 0 && minutes > 0) return text.F(LocalizationKeys.PlayDurationHoursMinutes, hours, minutes);
        if (hours > 0) return text.F(LocalizationKeys.PlayDurationHours, hours);
        return text.F(LocalizationKeys.PlayDurationMinutes, minutes);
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

    [ObservableProperty] private string networkResult = "";
    [ObservableProperty] private string transferResult = "";
    [ObservableProperty] private MessageSeverity networkSeverity = MessageSeverity.Info;
    [ObservableProperty] private MessageSeverity transferSeverity = MessageSeverity.Info;

    /// <summary>初始化本地活动、网络诊断与便携偏好呈现模型并订阅会话与任务事件。</summary>
    public LauncherToolsViewModel(GameOperationsViewModel operations, IGameSessionMonitor monitor,
        IActivityStore activityStore, PresentationEnvironment environment, LocalizationService text,
        SnackbarService snackbarService, SettingsEditor editor, SettingsViewModel settings, IFilePickerService picker,
        IRemoteHttpTransport transport, LauncherProductProfile product, YostarGameProfile game, LauncherBuildIdentity build)
    {
        this.operations = operations;
        this.monitor = monitor;
        this.activityStore = activityStore;
        this.environment = environment;
        this.text = text;
        this.snackbarService = snackbarService;
        this.editor = editor;
        this.settings = settings;
        this.picker = picker;
        this.transport = transport;
        this.product = product;
        this.game = game;
        userAgent = build.UserAgent;
        ToolTipText = text.T(LocalizationKeys.PlayTimeTodayTooltip);
        recording = editor.GetSavedSnapshot().RecordActivity;
        editor.PropertyChanged += SettingsChanged;
        settings.PropertyChanged += SettingsViewModelChanged;
        UpdatePlayTimeVisibility();
        monitor.StateChanged += SessionChanged;
        operations.TaskFinished += RecordTask;
    }

    private void SettingsViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SettingsViewModel.IsSaving))
        {
            ExportPreferencesCommand.NotifyCanExecuteChanged();
            ImportPreferencesCommand.NotifyCanExecuteChanged();
        }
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

    private void SettingsChanged(object? sender, PropertyChangedEventArgs args)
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
        var now = environment.GetLocalNow();
        var interval = new PlayInterval(PlayInterval.Timestamp(start), PlayInterval.Timestamp(now));
        var recordedTask = ObserveAsync(activityStore.UpdateAsync(now, data => data with
        {
            Seconds = data.Seconds + Math.Max(0, interval.End - interval.Start),
            Sessions = data.Sessions + 1,
            Intervals = interval.End > interval.Start ? [.. data.Intervals, interval] : data.Intervals
        }), forceRefresh: true);
        _ = NotifySessionRecordedAsync(recordedTask);
    }

    private async Task NotifySessionRecordedAsync(Task<ActivityData?> recordedTask)
    {
        var data = await recordedTask.ConfigureAwait(false);
        if (data is null || disposed)
        {
            return;
        }

        SessionRecorded?.Invoke(data);
    }

    private void RecordTask(bool repair, GameOperationResult result)
    {
        var now = environment.GetLocalNow();
        var entry = new ActivityEntry(now, repair, result.Success,
            result.ErrorCode == GameOperationErrorCode.Stopped);
        lock (gate)
        {
            if (!disposed && recording)
            {
                _ = ObserveAsync(activityStore.UpdateAsync(now, data => data with
                {
                    Recent = data.Recent.Prepend(entry).Take(10).ToArray()
                }), forceRefresh: true);
            }
        }
    }

    private Task<ActivityData?> LoadActivityAsync() =>
        ObserveAsync(activityStore.ReadAsync(environment.GetLocalNow()), forceRefresh: false);

    private Task<ActivityData?> ObserveAsync(Task<ActivityData?> operation, bool forceRefresh)
    {
        var observed = ObserveCoreAsync(operation, forceRefresh);
        lock (gate)
        {
            pendingObservation = observed;
        }
        return observed;
    }

    private async Task<ActivityData?> ObserveCoreAsync(Task<ActivityData?> operation, bool forceRefresh)
    {
        var data = await operation.ConfigureAwait(false);
        if (data is null) return null;
        bool refresh;
        lock (gate)
        {
            refresh = !disposed && (savedActivity?.Seconds != data.Seconds || forceRefresh);
            savedActivity = data;
        }
        // 即使窗口调度器正在关闭，存储队列也必须继续排空。
        if (refresh)
        {
            _ = environment.InvokeOnUiAsync(() =>
            {
                if (!disposed) RefreshPlayTime();
            });
        }
        return data;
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
            reset = ObserveAsync(activityStore.ResetAsync(environment.GetLocalNow()), forceRefresh: true);
        }
        if (await reset is null)
        {
            ClearReportDisplayWithError();
        }
        else
        {
            await ShowActivityAsync();
            if (!disposed && !HasActivityError)
            {
                snackbarService.Show(text.T(LocalizationKeys.ActivityCleared));
            }
        }
    }

    [RelayCommand]
    private async Task OpenReportPanelAsync()
    {
        if (disposed) return;
        PlayTimeHoverExpanded = false;
        HoveredBar = null;
        IsReportPanelVisible = true;
        await ShowActivityAsync();
    }

    [RelayCommand]
    private void CloseReportPanel()
    {
        if (disposed) return;
        IsReportPanelVisible = false;
        ConfirmingClear = false;
        HoveredBar = null;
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
            ClearReportDisplayWithError();
            return;
        }
        RefreshPlayTime();
    }

    private void ClearReportDisplayWithError()
    {
        Chart = null;
        HoveredBar = null;
        RecentTasks = [];
        TaskHistory = "";
        LifetimeSummary = "";
        IsLiveSession = false;
        HasActivityData = false;
        RangeTotalDisplay = "—";
        RangeAverageDisplay = "—";
        RangePeakDisplay = "—";
        RangePeakCaption = "";
        ChartPeakScaleText = "";
        ActivityError = text.T(LocalizationKeys.ToolsFailed);
    }

    [RelayCommand]
    private async Task DiagnoseAsync(CancellationToken cancellationToken)
    {
        NetworkSeverity = MessageSeverity.Info;
        NetworkResult = text.T(LocalizationKeys.Diagnosing);
        var proxy = editor.Current.ProxyMode;
        var results = await Task.WhenAll(
            ProbeAsync(new Uri(game.OfficialWebsiteUrl), proxy, cancellationToken),
            ProbeAsync(new Uri(new Uri(product.LauncherApiBaseUrl), product.LauncherReleasesPath), proxy, cancellationToken),
            ProbeAsync(new Uri(product.GitHubReleasesApiUrl), proxy, cancellationToken));
        if (disposed) return;
        NetworkSeverity = results.All(r => r.Succeeded) ? MessageSeverity.Success
            : results.Any(r => r.Succeeded) ? MessageSeverity.Warning : MessageSeverity.Error;
        NetworkResult = string.Join(Environment.NewLine, results.Select(r => r.Message));
    }

    private async Task<(bool Succeeded, string Message)> ProbeAsync(Uri target, string proxy, CancellationToken token)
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
            return (true, $"{target.Host}   {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or OperationCanceledException)
        {
            var status = ex is HttpRequestException { StatusCode: { } code } ? $"HTTP {(int)code}"
                : text.T(ex is OperationCanceledException ? LocalizationKeys.ProbeTimeout : LocalizationKeys.ProbeFailed);
            return (false, $"{target.Host}   {status}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanTransferPreferences))]
    private Task ExportPreferencesAsync() => TransferPreferencesAsync(import: false);

    [RelayCommand(CanExecute = nameof(CanTransferPreferences))]
    private Task ImportPreferencesAsync() => TransferPreferencesAsync(import: true);

    private async Task TransferPreferencesAsync(bool import)
    {
        if (!CanTransferPreferences || disposed) return;
        IsTransferring = true;
        TransferResult = "";
        try
        {
            string? folder;
            try
            {
                folder = await picker.PickFolderAsync(text.T(import ? LocalizationKeys.ImportPreferences : LocalizationKeys.ExportPreferences));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception)
            {
                TransferSeverity = MessageSeverity.Error;
                TransferResult = text.T(LocalizationKeys.FilePickerFailed);
                return;
            }
            if (folder is null || disposed || settings.IsSaving) return;
            var path = Path.Combine(folder, LauncherPaths.PortablePreferencesFileName);
            if (import)
            {
                var value = await PortablePreferences.ReadFromFileAsync(path);
                if (disposed || settings.IsSaving) return;
                if (value is null || !value.TryApply(editor.Current)) throw new JsonException();
                TransferSeverity = MessageSeverity.Success;
                TransferResult = text.T(LocalizationKeys.PreferencesImported);
            }
            else
            {
                await PortablePreferences.From(editor.GetSavedSnapshot()).WriteNewFileAsync(path);
                if (disposed) return;
                TransferSeverity = MessageSeverity.Success;
                TransferResult = text.F(LocalizationKeys.PreferencesExported, path);
            }
        }
        catch (Exception ex) when (StorageFailure.IsRecoverableOrInvalidJson(ex))
        {
            if (disposed) return;
            TransferSeverity = MessageSeverity.Error;
            TransferResult = text.T(LocalizationKeys.TransferFailed);
        }
        finally
        {
            IsTransferring = false;
        }
    }

    /// <summary>结算当前进行中的游戏会话并等待在途的本地活动存储队列写完。</summary>
    public async Task FlushAsync()
    {
        Task observed;
        lock (gate)
        {
            EndSession();
            observed = pendingObservation;
        }
        await activityStore.FlushAsync().ConfigureAwait(false);
        await observed.ConfigureAwait(false);
    }

    /// <summary>退订运行期事件并取消在途的网络诊断请求。</summary>
    public void Dispose()
    {
        lock (gate) disposed = true;
        editor.PropertyChanged -= SettingsChanged;
        settings.PropertyChanged -= SettingsViewModelChanged;
        monitor.StateChanged -= SessionChanged;
        operations.TaskFinished -= RecordTask;
        DiagnoseCommand.Cancel();
    }
}
