using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Features.Diagnostics;

internal sealed partial class LogSeverityFilterItem : ObservableObject
{
    public LogSeverityFilterItem(
        LogEntrySeverity? severity,
        LocalizationKeys labelKey,
        string label,
        bool isActive,
        IRelayCommand selectCommand)
    {
        Severity = severity;
        LabelKey = labelKey;
        this.label = label;
        this.isActive = isActive;
        SelectCommand = selectCommand;
    }

    public LogEntrySeverity? Severity { get; }

    public LocalizationKeys LabelKey { get; }

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty]
    private string label;

    [ObservableProperty]
    private bool isActive;
}

internal sealed partial class LogViewerDialogViewModel : ObservableObject, IModalContentViewModel, ILanguageAwarePresentation, IDisposable
{
    private const int PageSize = 500;
    private static readonly TimeSpan FilterDebounceDelay = TimeSpan.FromMilliseconds(200);
    private readonly UnifiedLogger logger;
    private readonly ToastService toastService;
    private readonly LocalizationService localizer;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Func<CancellationToken, Task<IReadOnlyList<LogEntryDisplay>>> entryLoader;
    private IReadOnlyList<LogEntryDisplay>? allLoadedEntries;
    private IReadOnlyList<LogEntryDisplay> allEntries = [];
    private readonly LatestRefresh filterRefresh = new();
    private int loadedPageCount = 1;
    private int totalEntryCount;
    private bool disposed;

    /// <summary>Gets the active debounced filter operation for deterministic coordination.</summary>
    internal Task PendingFilterTask => filterRefresh.Pending;

    /// <summary>Gets whether another 500-entry page is available before the loaded entries.</summary>
    public bool HasEarlierEntries => allEntries.Count < totalEntryCount;

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private string filterText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAllActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterVerboseActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterDebugActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterInfoActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterWarnActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterErrorActive))]
    [NotifyPropertyChangedFor(nameof(IsFilterFatalActive))]
    private LogEntrySeverity? severityFilter; // null = show all

    public bool IsFilterAllActive => SeverityFilter is null;
    public bool IsFilterVerboseActive => SeverityFilter == LogEntrySeverity.Verbose;
    public bool IsFilterDebugActive => SeverityFilter == LogEntrySeverity.Debug;
    public bool IsFilterInfoActive => SeverityFilter == LogEntrySeverity.Info;
    public bool IsFilterWarnActive => SeverityFilter == LogEntrySeverity.Warn;
    public bool IsFilterErrorActive => SeverityFilter == LogEntrySeverity.Error;
    public bool IsFilterFatalActive => SeverityFilter == LogEntrySeverity.Fatal;
    public bool HasFilteredEntries => FilteredEntries.Count > 0;
    public bool IsEmpty => FilteredEntries.Count == 0;

    public IReadOnlyList<LogSeverityFilterItem> SeverityFilters { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilteredEntries))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private ObservableCollection<LogEntryDisplay> filteredEntries = [];

    public LogViewerDialogViewModel(
        UnifiedLogger logger,
        ToastService toastService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics)
        : this(logger, toastService, localizer, diagnostics, null)
    {
    }

    internal LogViewerDialogViewModel(
        UnifiedLogger logger,
        ToastService toastService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics,
        Func<CancellationToken, Task<IReadOnlyList<LogEntryDisplay>>>? entryLoader = null)
    {
        this.logger = logger;
        this.toastService = toastService;
        this.localizer = localizer;
        this.diagnostics = diagnostics;
        this.entryLoader = entryLoader ?? LoadEntriesAsync;
        SeverityFilters =
        [
            CreateSeverityFilterItem(null, LocalizationKeys.LogFilterAll, SetFilterAllCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Verbose, LocalizationKeys.LogFilterVerbose, SetFilterVerboseCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Debug, LocalizationKeys.LogFilterDebug, SetFilterDebugCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Info, LocalizationKeys.LogFilterInfo, SetFilterInfoCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Warn, LocalizationKeys.LogFilterWarn, SetFilterWarnCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Error, LocalizationKeys.LogFilterError, SetFilterErrorCommand),
            CreateSeverityFilterItem(LogEntrySeverity.Fatal, LocalizationKeys.LogFilterFatal, SetFilterFatalCommand)
        ];
    }

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    public void RefreshLocalizedText()
    {
        foreach (var item in SeverityFilters)
        {
            item.Label = localizer.T(item.LabelKey);
        }
    }

    private LogSeverityFilterItem CreateSeverityFilterItem(
        LogEntrySeverity? severity,
        LocalizationKeys labelKey,
        IRelayCommand selectCommand) =>
        new(severity, labelKey, localizer.T(labelKey), SeverityFilter == severity, selectCommand);

    partial void OnFilterTextChanged(string value)
    {
        if (disposed)
        {
            return;
        }

        filterRefresh.Run(FilterDebounceDelay, _ =>
        {
            if (disposed)
            {
                return Task.CompletedTask;
            }

            ApplyFilter();
            return Task.CompletedTask;
        });
    }

    partial void OnSeverityFilterChanged(LogEntrySeverity? value)
    {
        foreach (var item in SeverityFilters)
        {
            item.IsActive = item.Severity == value;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        IEnumerable<LogEntryDisplay> filtered = allEntries;
        if (SeverityFilter is not null)
            filtered = filtered.Where(e => e.Severity == SeverityFilter.Value);
        if (!string.IsNullOrWhiteSpace(FilterText))
            filtered = filtered.Where(e =>
                e.Title.Contains(FilterText, StringComparison.OrdinalIgnoreCase) ||
                e.Details.Contains(FilterText, StringComparison.OrdinalIgnoreCase));

        FilteredEntries = new ObservableCollection<LogEntryDisplay>(filtered);
    }

    [RelayCommand]
    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        IsVisible = true;
        loadedPageCount = 1;
        try
        {
            allLoadedEntries = await entryLoader(cancellationToken);
            SetLoadedEntries(allLoadedEntries);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // 日志读取失败正是用户最需要日志的时刻：空列表必须伴随显式的
            // 错误提示与本地日志记录，避免「加载失败」被误读成「没有日志」。
            toastService.ShowError(ErrorHandlingService.FormatToastMessage(
                localizer.T(LocalizationKeys.LogLoadFailed),
                ex,
                localizer.T(LocalizationKeys.ErrorNetworkUnavailable),
                localizer.T(LocalizationKeys.ErrorFakeIpDns)));
            await diagnostics.ErrorAsync(
                "LogViewer",
                "Loading the log entries failed.",
                ex,
                CancellationToken.None);

            allLoadedEntries = null;
            SetLoadedEntries([]);
        }

        ApplyFilter();
    }

    [RelayCommand]
    private void Close()
    {
        filterRefresh.Cancel();
        allLoadedEntries = null;
        IsVisible = false;
    }

    [RelayCommand(CanExecute = nameof(HasEarlierEntries))]
    private async Task LoadEarlierAsync(CancellationToken cancellationToken)
    {
        loadedPageCount++;
        try
        {
            var entries = allLoadedEntries ?? await entryLoader(cancellationToken);
            allLoadedEntries = entries;
            SetLoadedEntries(entries);
            ApplyFilter();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            loadedPageCount--;
        }
        catch (Exception ex)
        {
            loadedPageCount--;
            toastService.ShowError(ErrorHandlingService.FormatToastMessage(
                localizer.T(LocalizationKeys.LogLoadFailed),
                ex,
                localizer.T(LocalizationKeys.ErrorNetworkUnavailable),
                localizer.T(LocalizationKeys.ErrorFakeIpDns)));
            await diagnostics.ErrorAsync(
                "LogViewer",
                "Loading the earlier log entries failed.",
                ex,
                CancellationToken.None);
        }
    }

    [RelayCommand]
    private void SetFilterAll() => SeverityFilter = null;
    [RelayCommand]
    private void SetFilterVerbose() => SeverityFilter = LogEntrySeverity.Verbose;
    [RelayCommand]
    private void SetFilterDebug() => SeverityFilter = LogEntrySeverity.Debug;
    [RelayCommand]
    private void SetFilterInfo() => SeverityFilter = LogEntrySeverity.Info;
    [RelayCommand]
    private void SetFilterWarn() => SeverityFilter = LogEntrySeverity.Warn;
    [RelayCommand]
    private void SetFilterError() => SeverityFilter = LogEntrySeverity.Error;
    [RelayCommand]
    private void SetFilterFatal() => SeverityFilter = LogEntrySeverity.Fatal;

    private void SetLoadedEntries(IReadOnlyList<LogEntryDisplay> entries)
    {
        totalEntryCount = entries.Count;
        var takeCount = Math.Min(entries.Count, checked(loadedPageCount * PageSize));
        var startIndex = entries.Count - takeCount;
        if (startIndex == 0)
        {
            allEntries = entries;
        }
        else
        {
            var slice = new LogEntryDisplay[takeCount];
            for (var i = 0; i < takeCount; i++)
            {
                slice[i] = entries[startIndex + i];
            }

            allEntries = slice;
        }

        OnPropertyChanged(nameof(HasEarlierEntries));
        LoadEarlierCommand.NotifyCanExecuteChanged();
    }

    private async Task<IReadOnlyList<LogEntryDisplay>> LoadEntriesAsync(CancellationToken cancellationToken)
    {
        // 日志按大小轮转后，基名 unified.log 不再被创建，正在写的是 unified_001.log 一类兄弟文件：
        // 直接读 LogFilePath 会在 5 MB 之后长期显示空列表。
        var logPath = UnifiedLogger.ResolveActiveLogFile(logger.LogFilePath);
        if (logPath is null)
            return [];

        using var reader = OpenLogReader(logPath);
        var lines = new List<string>();
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            lines.Add(line);

        return ParseEntries(lines);
    }

    private static StreamReader OpenLogReader(string logPath)
    {
        var stream = new FileStream(
            logPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
    }

    private static IReadOnlyList<LogEntryDisplay> ParseEntries(IEnumerable<string> lines)
    {
        var entries = new List<LogEntryDisplay>();
        foreach (var record in LogEntryReader.Read(lines))
        {
            var (severity, severityLabel) = MapSeverity(record.SeverityCode);
            entries.Add(new LogEntryDisplay
            {
                TimestampText = record.TimestampText,
                SeverityLabel = severityLabel,
                Title = record.Title,
                Details = string.Join(
                    "\n",
                    (record.FirstLineMessage.Length > 0 ? [record.FirstLineMessage] : Array.Empty<string>())
                        .Concat(record.Lines.Skip(1))),
                Severity = severity
            });
        }

        return entries;
    }

    /// <summary>
    /// Maps a Serilog level code to the severity the filter runs on and the label the list shows.
    /// An unrecognised code stays visible as written and filters as informational.
    /// </summary>
    private static (LogEntrySeverity Severity, string Label) MapSeverity(string severityCode) =>
        severityCode switch
        {
            "VRB" => (LogEntrySeverity.Verbose, "VERBOSE"),
            "DBG" => (LogEntrySeverity.Debug, "DEBUG"),
            "INF" => (LogEntrySeverity.Info, "INFO"),
            "WRN" => (LogEntrySeverity.Warn, "WARN"),
            "ERR" => (LogEntrySeverity.Error, "ERROR"),
            "FTL" => (LogEntrySeverity.Fatal, "FATAL"),
            _ => (LogEntrySeverity.Info, severityCode)
        };

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        filterRefresh.Cancel();
        allLoadedEntries = null;
    }
}
