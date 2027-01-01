using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Features.Diagnostics;

/// <summary>
/// 收集诊断日志导出选项（时间范围与可选内容）并负责导出流程，使所有导出入口共享同一实现。
/// </summary>
internal sealed partial class LogExportDialogViewModel : ObservableObject, IModalContentViewModel, ILanguageAwarePresentation, IDisposable
{
    private static readonly TimeSpan RangeProbeDebounceDelay = TimeSpan.FromMilliseconds(200);

    private readonly LogExportService exportService;
    private readonly IFilePickerService filePickerService;
    private readonly LocalizationService localizer;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Action<string> openDirectory;
    private readonly LatestRefresh rangeProbeRefresh = new();
    private CancellationTokenSource? exportCancellationTokenSource;
    private bool isEmptyRangeWarningVisible;
    private bool disposed;

    /// <summary>获取当前防抖后的范围探测任务，便于确定性协调与测试等待。</summary>
    internal Task PendingRangeProbeTask => rangeProbeRefresh.Pending;

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private string selectedRangeCode = LogExportRangePreset.All.ToString();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private bool isExporting;

    [ObservableProperty]
    private bool includeCrashReports;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUserDataWarningVisible))]
    private bool includeUserData;

    public LogExportDialogViewModel(
        LogExportService exportService,
        IFilePickerService filePickerService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics)
        : this(
            exportService,
            filePickerService,
            localizer,
            diagnostics,
            static path => ShellFolderOpener.OpenInFileManager(path))
    {
    }

    internal LogExportDialogViewModel(
        LogExportService exportService,
        IFilePickerService filePickerService,
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics,
        Action<string> openDirectory)
    {
        this.exportService = exportService;
        this.filePickerService = filePickerService;
        this.localizer = localizer;
        this.diagnostics = diagnostics;
        this.openDirectory = openDirectory;

        RangeOptions =
        [
            new() { Code = LogExportRangePreset.All.ToString() },
            new() { Code = LogExportRangePreset.LastHour.ToString() },
            new() { Code = LogExportRangePreset.Last24Hours.ToString() },
            new() { Code = LogExportRangePreset.Last7Days.ToString() },
            new() { Code = LogExportRangePreset.Last30Days.ToString() }
        ];
        RefreshDisplayNames();
    }

    /// <summary>获取按弹窗展示顺序排列的时间范围选项。</summary>
    public ObservableCollection<SettingOption> RangeOptions { get; }

    /// <summary>
    /// 获取是否勾选了包含用户数据（可能包含本地路径与玩家 UID）。
    /// </summary>
    public bool IsUserDataWarningVisible => IncludeUserData;

    /// <summary>
    /// 获取所选时间范围内是否没有日志条目（导出包中的日志文件将为空）。
    /// 仅作提示：崩溃报告与用户数据仍可能值得导出。
    /// </summary>
    public bool IsEmptyRangeWarningVisible
    {
        get => isEmptyRangeWarningVisible;
        private set => SetProperty(ref isEmptyRangeWarningVisible, value);
    }

    /// <summary>获取当前是否可以发起新的导出。</summary>
    public bool CanExport => !IsExporting && !HasResult;
    public CopyFeedback Copy { get; } = new();
    [ObservableProperty] private string? error;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResult), nameof(CanExport), nameof(Title))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private string? exportedPath;
    public bool HasResult => ExportedPath is not null;
    public string Title => localizer.T(HasResult ? LocalizationKeys.LogExportComplete : LocalizationKeys.LogExportTitle);

    /// <summary>在界面语言切换后刷新选项的显示名称。</summary>
    public void RefreshLocalizedText() => RefreshDisplayNames();

    private void RefreshDisplayNames()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var option in RangeOptions)
        {
            option.DisplayName = option.Code switch
            {
                nameof(LogExportRangePreset.LastHour) => localizer.T(LocalizationKeys.LogExportRangeLastHour),
                nameof(LogExportRangePreset.Last24Hours) => localizer.T(LocalizationKeys.LogExportRangeLast24Hours),
                nameof(LogExportRangePreset.Last7Days) => localizer.T(LocalizationKeys.LogExportRangeLast7Days),
                nameof(LogExportRangePreset.Last30Days) => localizer.T(LocalizationKeys.LogExportRangeLast30Days),
                _ => localizer.T(LocalizationKeys.LogExportRangeAll)
            };
        }
    }

    /// <summary>以默认选项打开弹窗，避免上次的选择残留到下一次导出。</summary>
    [RelayCommand]
    private void Open()
    {
        rangeProbeRefresh.Cancel();
        Copy.Reset();
        Error = ExportedPath = null;
        SelectedRangeCode = LogExportRangePreset.All.ToString();
        IncludeCrashReports = false;
        IncludeUserData = false;
        IsEmptyRangeWarningVisible = false;
        IsVisible = true;
        QueueRangeProbe();
    }

    [RelayCommand]
    private void Close()
    {
        if (IsExporting)
        {
            exportCancellationTokenSource?.Cancel();
            return;
        }

        rangeProbeRefresh.Cancel();
        IsVisible = false;
    }

    partial void OnSelectedRangeCodeChanged(string value) => QueueRangeProbe();

    /// <summary>
    /// 重新探测所选时间范围内是否存在日志条目。会取消上一次探测以确保仅由最新选择决定结果，
    /// 并通过短防抖避免快速切换选项时频繁读取日志文件。
    /// </summary>
    private void QueueRangeProbe()
    {
        if (disposed)
        {
            return;
        }

        rangeProbeRefresh.Run(RangeProbeDebounceDelay, ProbeRangeAsync);
    }

    private async Task ProbeRangeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var hasEntries = await exportService.HasLogEntriesAsync(
                BuildOptions(),
                cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                IsEmptyRangeWarningVisible = !hasEntries;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // 该提示仅供参考：探测失败时隐藏提示，不阻断导出流程。
            if (cancellationToken.IsCancellationRequested) return;
            IsEmptyRangeWarningVisible = false;
            await diagnostics.WarningAsync(
                LogExportService.LogTitle,
                $"Probing the export range failed: {ErrorDiagnostics.Describe(exception)}",
                CancellationToken.None);
        }
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        Error = null;
        var options = BuildOptions();
        rangeProbeRefresh.Cancel();
        var exportCts = new CancellationTokenSource();
        exportCancellationTokenSource?.Dispose();
        exportCancellationTokenSource = exportCts;
        var cancellationToken = exportCts.Token;
        IsExporting = true;
        try
        {
            Directory.CreateDirectory(exportService.DefaultExportDirectory);
            var destination = await filePickerService.PickFolderAsync(
                localizer.T(LocalizationKeys.LogExportFolderPickerTitle),
                exportService.DefaultExportDirectory);
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(destination))
            {
                return;
            }

            ExportedPath = await exportService.ExportAsync(destination, options, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            IsVisible = false;
            return;
        }
        catch (Exception exception)
        {
            Error = localizer.T(exception switch
            {
                UnauthorizedAccessException => LocalizationKeys.LogExportAccessDenied,
                ArgumentException or DirectoryNotFoundException or PathTooLongException => LocalizationKeys.LogExportPathInvalid,
                _ => LocalizationKeys.LogExportFailed
            });
            await ErrorDiagnostics.RecordAsync(diagnostics, LogExportService.LogTitle,
                "Exporting to the selected folder failed.", exception);
        }
        finally
        {
            IsExporting = false;
            if (ReferenceEquals(exportCancellationTokenSource, exportCts))
            {
                exportCancellationTokenSource = null;
            }

            exportCts.Dispose();
        }
    }

    [RelayCommand]
    private async Task OpenDirectoryAsync()
    {
        if (ExportedPath is null || Path.GetDirectoryName(ExportedPath) is not { } destination) return;
        Error = null;
        try
        {
            openDirectory(destination);
        }
        catch (Exception exception)
        {
            Error = localizer.T(LocalizationKeys.OpenDirectoryFailed);
            await ErrorDiagnostics.RecordAsync(diagnostics, LogExportService.LogTitle,
                "Opening the export folder failed.", exception);
        }
    }

    private LogExportOptions BuildOptions()
    {
        var range = Enum.TryParse<LogExportRangePreset>(SelectedRangeCode, out var parsed)
            ? parsed
            : LogExportRangePreset.All;
        return new LogExportOptions
        {
            Range = range,
            IncludeCrashReports = IncludeCrashReports,
            IncludeUserData = IncludeUserData
        };
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        rangeProbeRefresh.Cancel();
        var exportCts = exportCancellationTokenSource;
        exportCancellationTokenSource = null;
        if (exportCts is not null)
        {
            try
            {
                exportCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            exportCts.Dispose();
        }
    }
}
