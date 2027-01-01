using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 一次卸载共用同一快照与模态。每次统计都有独立版本，旧结果不能覆盖用户返回后的测量。
/// 所有方法由 UI 线程调用；进度的线程切换在 GameOperationsViewModel 的入口完成。
/// </summary>
internal sealed partial class UninstallDialogViewModel : ObservableObject, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly LocalizationService localizer;
    private readonly Func<LauncherStatusSnapshot, Task<UninstallFootprint?>> measure;
    private long generation;
    private UninstallFootprint? footprint;
    private bool measurementFailed;
    private bool refreshOnReturn;
    private int copyAttempt;
    private GameOperationResult? result;
    private int processedEntries;
    private int totalEntries;
    /// <summary>本次执行实际采用的删除范围；在确认页冻结时捕获，结果页据此回报。</summary>
    private bool includedManagedCompatibility;

    public UninstallDialogViewModel(LocalizationService localizer, Func<Task> confirm, Func<Task> showLogs,
        Func<LauncherStatusSnapshot, bool> openFolder, Func<LauncherStatusSnapshot, Task<UninstallFootprint?>> measure)
    {
        this.localizer = localizer;
        this.measure = measure;
        ConfirmCommand = new AsyncRelayCommand(confirm, () => IsVisible && IsConfirmation);
        CloseCommand = new RelayCommand(Close, () => !IsExecuting);
        OpenFolderCommand = new RelayCommand(() =>
        {
            if (IsVisible && IsConfirmation && Snapshot is { } snapshot && openFolder(snapshot))
            {
                refreshOnReturn = true;
            }
        }, () => IsVisible && IsConfirmation && !string.IsNullOrWhiteSpace(GamePath));
        ViewLogsCommand = new AsyncRelayCommand(async () =>
        {
            Close();
            await showLogs();
        }, () => IsResult && (HasLeftovers || IsFailed));
    }

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private UninstallDialogState state;

    [ObservableProperty]
    private bool isCompatibilitySelected;

    [ObservableProperty]
    private int progressValue;

    [ObservableProperty]
    private bool isLeftoversExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyActionText))]
    private bool isCopied;

    [ObservableProperty]
    private bool copyFailed;

    public IAsyncRelayCommand ConfirmCommand { get; }
    public IRelayCommand CloseCommand { get; }
    public IRelayCommand OpenFolderCommand { get; }
    public IAsyncRelayCommand ViewLogsCommand { get; }
    public LauncherStatusSnapshot? Snapshot { get; private set; }
    public string GamePath => Snapshot?.LocalGame.GamePath ?? "";
    public bool IsConfirmation => State == UninstallDialogState.Confirmation;
    public bool IsExecuting => State is UninstallDialogState.Scanning or UninstallDialogState.Deleting or UninstallDialogState.Cleanup;
    public bool IsResult => State is UninstallDialogState.Completed or UninstallDialogState.Failed;
    public bool IsFailed => State == UninstallDialogState.Failed;
    public bool IsIndeterminate => State == UninstallDialogState.Scanning;
    public bool HasLeftovers => HasMetrics && Leftovers.Count > 0;
    public bool HasLogAction => IsResult && (HasLeftovers || IsFailed);
    public bool IsCleanCompletion => State == UninstallDialogState.Completed && !HasLeftovers;
    public bool HasMetrics => IsResult && result?.Success == true;
    public IReadOnlyList<string> Leftovers => result?.UninstallDetails?.Leftovers ?? [];
    public string? KeptPrefixPath => State switch
    {
        UninstallDialogState.Confirmation => IsCompatibilitySelected ? footprint?.KeptPrefixWithCompatibilityPath : footprint?.KeptPrefixPath,
        UninstallDialogState.Completed => result?.UninstallDetails?.KeptPrefixPath,
        _ => null
    };
    public bool HasKeptPrefix => !string.IsNullOrWhiteSpace(KeptPrefixPath);
    private string SizePlaceholder => localizer.T(measurementFailed ? LocalizationKeys.Unknown : LocalizationKeys.UninstallCalculating);
    public string TotalSizeText => footprint is { } value
        ? FileSizeFormatter.Format(value.InstallDirectoryBytes + (IsCompatibilitySelected ? value.PrefixBytes : 0))
        : SizePlaceholder;
    public string CompatibilitySizeText => footprint is { } value
        ? FileSizeFormatter.Format(value.PrefixBytes) : SizePlaceholder;
    public string RemovedFilesText => localizer.F(LocalizationKeys.UninstallRemovedFilesValue, result?.AffectedFileCount ?? 0);
    public string RemovedSizeText => FileSizeFormatter.Format(result?.AffectedBytes ?? 0);
    private string GameName => localizer.T(LocalizationKeys.GameDisplayName);
    public string Title => State switch
    {
        UninstallDialogState.Confirmation => localizer.F(LocalizationKeys.UninstallConfirmTitle, GameName),
        UninstallDialogState.Failed => localizer.T(LocalizationKeys.UninstallFailureTitle),
        UninstallDialogState.Completed => localizer.T(HasLeftovers ? LocalizationKeys.UninstallLeftoversTitle : LocalizationKeys.UninstallCompletedTitle),
        _ => localizer.F(LocalizationKeys.UninstallRunningTitle, GameName)
    };
    public string ResultMessage => State switch
    {
        UninstallDialogState.Failed => string.IsNullOrWhiteSpace(result?.Message)
            ? localizer.T(LocalizationKeys.UninstallFailureGeneric) : result.Message,
        UninstallDialogState.Completed when HasLeftovers => localizer.T(LocalizationKeys.UninstallLeftoversDescription),
        UninstallDialogState.Completed => localizer.F(LocalizationKeys.UninstallSuccessDescription, GameName),
        _ => ""
    };
    public string LeftoversSummary => localizer.F(LocalizationKeys.UninstallLeftoversCount, Leftovers.Count);
    public string LeftoverPathsText { get; private set; } = "";
    public string CopyActionText => localizer.T(IsCopied ? LocalizationKeys.UninstallCopied : LocalizationKeys.UninstallCopyPaths);
    /// <summary>结果页的「本次删除范围」：说清受管兼容环境这次是否在删除范围内。</summary>
    public string ResultScopeText => localizer.T(includedManagedCompatibility
        ? LocalizationKeys.UninstallResultScopeWithCompatibility
        : LocalizationKeys.UninstallResultScopeGameDirectory);

    public string DoneText => localizer.T(IsFailed ? LocalizationKeys.Close : LocalizationKeys.UninstallDone);
    public string ProgressTitle => localizer.T(State switch
    {
        UninstallDialogState.Scanning => LocalizationKeys.UninstallScanStep,
        UninstallDialogState.Cleanup => LocalizationKeys.UninstallCleanupStep,
        _ => LocalizationKeys.UninstallDeletingStep
    });
    public string ProgressDetail => State switch
    {
        UninstallDialogState.Scanning => localizer.T(LocalizationKeys.UninstallScanning),
        UninstallDialogState.Cleanup => localizer.T(LocalizationKeys.UninstallCleanupDescription),
        _ => localizer.F(LocalizationKeys.UninstallProgress, processedEntries, totalEntries)
    };

    /// <summary>只消费一次成功打开目录的请求。用户核对文件时可能已经改变了目录大小。</summary>
    public async Task RefreshAfterFolderAsync()
    {
        if (!refreshOnReturn || !IsVisible || !IsConfirmation || Snapshot is not { } snapshot)
        {
            return;
        }
        refreshOnReturn = false;
        var version = ++generation;
        footprint = null;
        measurementFailed = false;
        RefreshFootprint();
        ApplyFootprint(version, await measure(snapshot));
    }

    partial void OnIsLeftoversExpandedChanged(bool value)
    {
        // 大量残留时，等用户展开再生成可选中文本；显示和复制使用同一份路径。
        LeftoverPathsText = value ? string.Join(Environment.NewLine, Leftovers) : "";
        OnPropertyChanged(nameof(LeftoverPathsText));
        copyAttempt++;
        IsCopied = CopyFailed = false;
    }

    public async Task CopyLeftoversAsync(Func<string, Task>? writeText)
    {
        if (!IsVisible || !HasLeftovers || !IsLeftoversExpanded) return;
        var attempt = ++copyAttempt;
        IsCopied = CopyFailed = false;
        if (writeText is null)
        {
            CopyFailed = true;
            return;
        }
        try
        {
            await writeText(LeftoverPathsText);
        }
        catch (Exception)
        {
            if (attempt == copyAttempt) CopyFailed = true;
            return;
        }
        if (attempt != copyAttempt) return;
        IsCopied = true;
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (attempt == copyAttempt) IsCopied = false;
    }

    /// <summary>打开确认页并使任何旧统计回调失效。</summary>
    public long Open(LauncherStatusSnapshot snapshot)
    {
        if (IsExecuting)
        {
            return generation;
        }
        generation++;
        Snapshot = snapshot;
        footprint = null;
        measurementFailed = false;
        refreshOnReturn = false;
        result = null;
        IsLeftoversExpanded = false;
        IsCompatibilitySelected = false;
        includedManagedCompatibility = false;
        ProgressValue = 0;
        State = UninstallDialogState.Confirmation;
        IsVisible = true;
        RefreshLocalizedText();
        return generation;
    }

    /// <summary>只有当前确认页允许接受实测大小；不影响已经确认的执行范围。</summary>
    public void ApplyFootprint(long version, UninstallFootprint? value)
    {
        if (generation != version || !IsVisible || !IsConfirmation)
        {
            return;
        }
        footprint = value;
        measurementFailed = value is null;
        RefreshFootprint();
    }

    /// <summary>冻结当前确认页；重复调用不会再次发起卸载。</summary>
    public bool BeginExecution()
    {
        if (!IsVisible || !IsConfirmation || Snapshot is null)
        {
            return false;
        }
        generation++;
        // 结果页要如实回报这次删了什么：范围在此刻冻结，后续勾选变化不得改写它。
        includedManagedCompatibility = IsCompatibilitySelected;
        State = UninstallDialogState.Scanning;
        ProgressValue = 0;
        return true;
    }

    public void ApplyProgress(GameOperationProgress progress)
    {
        if (!IsExecuting)
        {
            return;
        }
        var nextState = progress.Stage switch
        {
            GameOperationStage.UninstallScanning => UninstallDialogState.Scanning,
            GameOperationStage.UninstallCleanup => UninstallDialogState.Cleanup,
            _ => UninstallDialogState.Deleting
        };
        if (nextState < State || (nextState == State && progress.Progress < ProgressValue))
        {
            return;
        }
        processedEntries = progress.ProcessedEntryCount;
        totalEntries = progress.TotalEntryCount;
        State = nextState;
        ProgressValue = Math.Max(ProgressValue, Math.Clamp(progress.Progress, 0, 100));
        OnPropertyChanged(nameof(ProgressDetail));
    }

    /// <summary>终态不改变可见性；结果由用户主动关闭。</summary>
    public void Complete(GameOperationResult value)
    {
        result = value;
        State = value.Success ? UninstallDialogState.Completed : UninstallDialogState.Failed;
        RefreshLocalizedText();
    }

    private void Close()
    {
        if (IsExecuting)
        {
            return;
        }
        generation++;
        IsVisible = false;
        IsLeftoversExpanded = false;
        Snapshot = null;
    }

    partial void OnStateChanged(UninstallDialogState value) => RefreshLocalizedText();
    partial void OnIsVisibleChanged(bool value)
    {
        ConfirmCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
    }
    partial void OnIsCompatibilitySelectedChanged(bool value) => RefreshFootprint();

    private void RefreshFootprint()
    {
        OnPropertyChanged(nameof(KeptPrefixPath));
        OnPropertyChanged(nameof(HasKeptPrefix));
        OnPropertyChanged(nameof(TotalSizeText));
        OnPropertyChanged(nameof(CompatibilitySizeText));
    }

    public void RefreshLocalizedText()
    {
        foreach (string property in new[]
        {
            nameof(GamePath), nameof(IsConfirmation), nameof(IsExecuting), nameof(IsResult), nameof(IsFailed),
            nameof(IsIndeterminate), nameof(HasLeftovers), nameof(HasLogAction), nameof(IsCleanCompletion), nameof(HasMetrics), nameof(Leftovers),
            nameof(RemovedFilesText), nameof(RemovedSizeText), nameof(Title), nameof(CopyActionText),
            nameof(ResultMessage), nameof(LeftoversSummary), nameof(ResultScopeText), nameof(DoneText),
            nameof(ProgressTitle), nameof(ProgressDetail)
        })
        {
            OnPropertyChanged(property);
        }
        RefreshFootprint();
        ConfirmCommand.NotifyCanExecuteChanged();
        OpenFolderCommand.NotifyCanExecuteChanged();
        CloseCommand.NotifyCanExecuteChanged();
        ViewLogsCommand.NotifyCanExecuteChanged();
    }
}
