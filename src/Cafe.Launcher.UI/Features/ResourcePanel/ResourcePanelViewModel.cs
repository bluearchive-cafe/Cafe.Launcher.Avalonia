using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.ResourcePanel;

internal partial class ResourcePanelViewModel : ObservableObject, IDisposable, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly ResourcePanelService resourcePanelService;
    private readonly LocalizationService localizer;
    private readonly ToastService toastService;
    private readonly IErrorHandlingService errorHandling;
    private bool disposed;
    private CancellationTokenSource? operationCts;
    private Task operationTask = Task.CompletedTask;
    private bool saving;
    private Func<Task>? pendingDiscardAction;
    private string patchUrlGroup = PatchUrlGroups.Official;
    private string appliedSource = ResourcePanelUidSources.Auto;
    private string initialManualUid = "";
    private string? lastLoadedUid;
    private IReadOnlyList<bool> savedResourceBaseline = [false, false, false];

    public ResourcePanelViewModel(
        ResourcePanelService resourcePanelService,
        LocalizationService localizer,
        ToastService toastService,
        IErrorHandlingService errorHandling,
        ILauncherDiagnostics diagnostics)
    {
        this.resourcePanelService = resourcePanelService;
        this.localizer = localizer;
        this.toastService = toastService;
        this.errorHandling = errorHandling;
        DiscardChangesConfirm = new ConfirmationDialogViewModel(diagnostics, "Resource panel discard");
        DiscardChangesConfirm.Confirmed += ConfirmDiscardChangesAsync;
        foreach (var item in ResourcePanelItems)
            item.PropertyChanged += OnResourcePanelItemPropertyChanged;
    }

    public event Action? ResourcePanelSourceConfirmRequested;
    public ConfirmationDialogViewModel DiscardChangesConfirm { get; }
    public ObservableCollection<ResourcePanelItem> ResourcePanelItems { get; } =
    [
        new ResourcePanelItem(ResourcePanelResourceCodes.Text),
        new ResourcePanelItem(ResourcePanelResourceCodes.Voice),
        new ResourcePanelItem(ResourcePanelResourceCodes.Media)
    ];

    [ObservableProperty]
    private bool isResourcePanelVisible;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshResourcePanelCommand), nameof(BeginEditResourcePanelUidCommand), nameof(ApplyUidCommand))]
    [NotifyPropertyChangedFor(nameof(ProgressText), nameof(CanEditResources))]
    private bool isResourcePanelBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveResourcePanelCommand))]
    private bool isResourcePanelSaveEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResourcePanelUidPresent), nameof(ResourcePanelUidText))]
    private string resourcePanelUid = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUidPage), nameof(ShowUidInput), nameof(PanelTitle), nameof(RefreshLabel), nameof(IsResourcePanelUidPresent))]
    private bool isResourcePanelUidMissing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUidPage), nameof(IsResourcePanelUidPresent), nameof(PanelTitle))]
    private bool isResourcePanelUidEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string manualResourcePanelUid = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResourcePanelUidSourceCustom), nameof(ShowUidInput), nameof(HasUnsavedChanges))]
    private string selectedResourcePanelUidSource = ResourcePanelUidSources.Auto;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResourcePanelUidText), nameof(UidVisibilityLabel))]
    private bool isUidRevealed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VersionDetailsLabel))]
    private bool showVersionDetails;

    [ObservableProperty]
    private string uidError = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResourcePanelMessageError))]
    private string resourcePanelMessage = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditResources))]
    private bool hasResourceData;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditResources))]
    private bool isStale;

    public bool IsResourcePanelMessageError => ResourcePanelMessage.Length != 0;
    public bool IsUidPage => IsResourcePanelUidEditing || IsResourcePanelUidMissing;
    public bool IsResourcePanelUidPresent => !IsUidPage && ResourcePanelUid.Length != 0;
    public bool IsResourcePanelUidSourceCustom => SelectedResourcePanelUidSource == ResourcePanelUidSources.Custom;
    public bool ShowUidInput => IsResourcePanelUidMissing || IsResourcePanelUidSourceCustom;
    public string ResourcePanelUidText => IsUidRevealed ? ResourcePanelUid
        : ResourcePanelUid.Length == 8 ? "••••••" + ResourcePanelUid[^2..] : "";
    public string PanelTitle => localizer.T(IsUidPage ? LocalizationKeys.ResourcePanelManageUid : LocalizationKeys.ResourcePanel);
    public string UidVisibilityLabel => localizer.T(IsUidRevealed ? LocalizationKeys.ResourcePanelHideUid : LocalizationKeys.ResourcePanelShowUid);
    public string RefreshLabel => localizer.T(IsResourcePanelUidMissing ? LocalizationKeys.ResourcePanelDetect : LocalizationKeys.ResourcePanelRefresh);
    public string ProgressText => localizer.T(saving ? LocalizationKeys.ResourcePanelSaving : LocalizationKeys.ResourcePanelLoading);
    public string VersionDetailsLabel => localizer.T(ShowVersionDetails ? LocalizationKeys.ResourcePanelHideVersions : LocalizationKeys.ResourcePanelVersionDetails);
    public bool CanEditResources => HasResourceData && !IsStale && !IsResourcePanelBusy;
    private bool HasUnsavedResourceChanges => HasResourceData &&
        !savedResourceBaseline.SequenceEqual(ResourcePanelItems.Select(item => item.IsEnabled));
    private bool HasUidChanges => IsUidPage && (SelectedResourcePanelUidSource != appliedSource ||
        ManualResourcePanelUid.Trim() != initialManualUid);
    public bool HasUnsavedChanges => HasUnsavedResourceChanges || HasUidChanges;

    public void ApplySettings(LauncherSettings settings) => patchUrlGroup = settings.PatchUrlGroup;

    public void RefreshLocalizedText()
    {
        RefreshDisplayNames();
        OnPropertyChanged(nameof(PanelTitle));
        OnPropertyChanged(nameof(UidVisibilityLabel));
        OnPropertyChanged(nameof(RefreshLabel));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(VersionDetailsLabel));
    }

    private void RefreshDisplayNames()
    {
        foreach (var item in ResourcePanelItems)
        {
            item.DisplayName = localizer.T(item.Code switch
            {
                ResourcePanelResourceCodes.Text => LocalizationKeys.ResourcePanelGameText,
                ResourcePanelResourceCodes.Voice => LocalizationKeys.ResourcePanelMainVoice,
                _ => LocalizationKeys.ResourcePanelMedia
            });
            item.StatusText = ResolveStatusText(item.Status);
        }
    }

    private string ResolveStatusText(ResourcePanelItemStatus status) => localizer.T(status switch
    {
        ResourcePanelItemStatus.Ready => LocalizationKeys.ResourcePanelReady,
        ResourcePanelItemStatus.Waiting => LocalizationKeys.ResourcePanelWaiting,
        ResourcePanelItemStatus.Unknown => LocalizationKeys.ResourcePanelUnknown,
        ResourcePanelItemStatus.Failed => LocalizationKeys.ResourcePanelFailed,
        _ => LocalizationKeys.ResourcePanelLoading
    });

    [RelayCommand]
    private async Task OpenResourcePanelAsync()
    {
        if (patchUrlGroup != PatchUrlGroups.Cafe)
        {
            ResourcePanelSourceConfirmRequested?.Invoke();
            return;
        }
        await OpenPanelDirectlyAsync();
    }

    public async Task OpenPanelDirectlyAsync()
    {
        if (disposed || IsResourcePanelVisible) return;
        // 在下一次显示前清空上一页，避免退出动效中列表突然塌缩。
        ClearResults();
        ResourcePanelUid = "";
        IsResourcePanelUidEditing = false;
        IsResourcePanelUidMissing = false;
        ShowVersionDetails = false;
        IsUidRevealed = false;
        IsResourcePanelVisible = true;
        await ReloadAsync();
    }

    [RelayCommand]
    private Task EscapeResourcePanelAsync()
    {
        if (!IsResourcePanelUidEditing || IsResourcePanelBusy) return CloseResourcePanelAsync();

        // 仅退出内页，保留外层资源草稿。
        if (HasUidChanges)
            return AskToDiscardAsync(LocalizationKeys.ResourcePanelDiscardUid, () =>
            {
                CancelEditResourcePanelUid();
                return Task.CompletedTask;
            });

        CancelEditResourcePanelUid();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task CloseResourcePanelAsync()
    {
        if (disposed) return Task.CompletedTask;
        return saving || HasUnsavedChanges
            ? AskToDiscardAsync(LocalizationKeys.ResourcePanelUnsavedChangesMessage, ClosePanelCoreAsync)
            : ClosePanelCoreAsync();
    }

    private async Task ClosePanelCoreAsync()
    {
        IsUidRevealed = false;
        operationCts?.Cancel();
        await operationTask;
        if (disposed) return;
        IsResourcePanelVisible = false;
        initialManualUid = "";
        ResetUidDraft();
        RestoreSelections();
        ResourcePanelMessage = "";
        RefreshSaveEnabled();
    }

    private Task AskToDiscardAsync(LocalizationKeys message, Func<Task> action)
    {
        pendingDiscardAction = action;
        DiscardChangesConfirm.Show(localizer.T(message));
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CancelDiscardChanges()
    {
        pendingDiscardAction = null;
        DiscardChangesConfirm.CancelCommand.Execute(null);
    }

    private Task ConfirmDiscardChangesAsync()
    {
        var action = pendingDiscardAction;
        pendingDiscardAction = null;
        return disposed || action is null ? Task.CompletedTask : action();
    }

    [RelayCommand]
    private void ToggleUidVisibility() => IsUidRevealed = !IsUidRevealed;

    [RelayCommand]
    private void ToggleVersionDetails() => ShowVersionDetails = !ShowVersionDetails;

    private bool CanChangeResourcePanel() => !disposed && !IsResourcePanelBusy;

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private void BeginEditResourcePanelUid()
    {
        ResetUidDraft();
        IsResourcePanelUidEditing = true;
    }

    [RelayCommand]
    private void CancelEditResourcePanelUid()
    {
        ResetUidDraft();
        IsResourcePanelUidEditing = false;
    }

    private void ResetUidDraft()
    {
        IsUidRevealed = false;
        SelectedResourcePanelUidSource = appliedSource;
        ManualResourcePanelUid = initialManualUid;
        UidError = "";
    }

    partial void OnManualResourcePanelUidChanged(string value) => UidError = "";

    partial void OnSelectedResourcePanelUidSourceChanged(string value)
    {
        IsUidRevealed = false;
        UidError = "";
    }

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private Task ApplyUidAsync()
    {
        var custom = ShowUidInput;
        var uid = ManualResourcePanelUid.Trim();
        if (custom && !ResourcePanelUidService.IsValidUid(uid))
        {
            UidError = localizer.T(uid.Length == 0 ? LocalizationKeys.ResourcePanelUidEmpty : LocalizationKeys.ResourcePanelUidInvalidFormat);
            return Task.CompletedTask;
        }

        Task ApplyAsync() => RunOperationAsync(isSave: true, async token =>
        {
            IsUidRevealed = false;
            UidError = "";
            try
            {
                if (custom)
                    await resourcePanelService.SaveManualUidAsync(uid, token);
                else
                    await resourcePanelService.SaveUidSourceAsync(ResourcePanelUidSources.Auto, token);
                token.ThrowIfCancellationRequested();
            }
            catch (Exception exception)
            {
                token.ThrowIfCancellationRequested();
                UidError = localizer.T(LocalizationKeys.ResourcePanelUidApplyFailed);
                await resourcePanelService.LogErrorAsync("Resource panel UID write failed.", exception);
                return;
            }

            // 本地 UID 已应用，从此刻开始关闭只会取消查询。
            saving = false;
            OnPropertyChanged(nameof(ProgressText));
            RestoreSelections();
            await LoadResourcePanelCoreAsync(token);
        });

        return HasUnsavedResourceChanges
            ? AskToDiscardAsync(LocalizationKeys.ResourcePanelDiscardResources, ApplyAsync)
            : ApplyAsync();
    }

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private Task RefreshResourcePanelAsync() => HasUnsavedChanges
        ? AskToDiscardAsync(LocalizationKeys.ResourcePanelUnsavedChangesMessage, ReloadAsync)
        : ReloadAsync();

    private Task ReloadAsync() => RunOperationAsync(isSave: false, async token =>
    {
        RestoreSelections();
        ResetUidDraft();
        await LoadResourcePanelCoreAsync(token);
    });

    private async Task LoadResourcePanelCoreAsync(CancellationToken token)
    {
        ResourcePanelMessage = "";
        IsStale = false;
        var resolved = false;
        try
        {
            var (source, uid, manualUid) = await resourcePanelService.ResolveUidAsync(token);
            token.ThrowIfCancellationRequested();
            resolved = true;
            if (uid != lastLoadedUid) ClearResults();
            appliedSource = source;
            initialManualUid = manualUid.Length == 0 ? uid : manualUid;
            ResetUidDraft();
            ResourcePanelUid = uid;
            IsResourcePanelUidMissing = uid.Length == 0;
            IsResourcePanelUidEditing = false;
            if (IsResourcePanelUidMissing) return;

            var result = await resourcePanelService.LoadDataAsync(uid, token);
            token.ThrowIfCancellationRequested();
            for (var i = 0; i < ResourcePanelItems.Count; i++)
            {
                var item = ResourcePanelItems[i];
                var data = result[i];
                item.OfficialVersion = data.OfficialVersion;
                item.LocalizedVersion = data.LocalizedVersion;
                item.IsEnabled = data.IsEnabled;
                SetStatus(item, data.Status);
            }
            CaptureSavedResourceBaseline();
            lastLoadedUid = uid;
            HasResourceData = true;
        }
        catch (Exception exception)
        {
            // 并行请求中一个失败、另一个被关闭操作取消时，WhenAll 优先抛出失败异常。
            token.ThrowIfCancellationRequested();
            // 只有已确认仍属于同一 UID 的结果可以作为只读快照保留。
            if (!resolved)
            {
                ClearResults();
                ResourcePanelUid = "";
                IsResourcePanelUidEditing = false;
                IsResourcePanelUidMissing = false;
            }
            IsStale = HasResourceData;
            if (!HasResourceData)
                foreach (var item in ResourcePanelItems) SetStatus(item, ResourcePanelItemStatus.Failed);
            ResourcePanelMessage = localizer.T(LocalizationKeys.ResourcePanelLoadFailed);
            await resourcePanelService.LogErrorAsync("Resource panel load failed.", exception);
        }
    }

    private void SetStatus(ResourcePanelItem item, ResourcePanelItemStatus status)
    {
        item.Status = status;
        item.StatusText = ResolveStatusText(status);
    }

    private void ClearResults()
    {
        HasResourceData = false;
        IsStale = false;
        lastLoadedUid = null;
        foreach (var item in ResourcePanelItems)
        {
            item.IsEnabled = false;
            item.OfficialVersion = item.LocalizedVersion = "--";
            SetStatus(item, ResourcePanelItemStatus.Loading);
        }
        CaptureSavedResourceBaseline();
    }

    [RelayCommand(CanExecute = nameof(IsResourcePanelSaveEnabled))]
    private Task SaveResourcePanelAsync() => IsResourcePanelSaveEnabled
        ? RunOperationAsync(isSave: true, SaveConfigCoreAsync) : Task.CompletedTask;

    private async Task SaveConfigCoreAsync(CancellationToken token)
    {
        ResourcePanelMessage = "";
        try
        {
            await resourcePanelService.SaveConfigAsync(ResourcePanelUid, ResourcePanelItems[0].IsEnabled,
                ResourcePanelItems[1].IsEnabled, ResourcePanelItems[2].IsEnabled, token);
            token.ThrowIfCancellationRequested();
            CaptureSavedResourceBaseline();
            toastService.ShowSuccess(localizer.T(LocalizationKeys.ResourcePanelSaved));
        }
        catch (Exception exception)
        {
            token.ThrowIfCancellationRequested();
            ResourcePanelMessage = localizer.T(LocalizationKeys.ResourcePanelSaveFailed);
            await errorHandling.HandleErrorAsync("Resource panel save failed.", exception,
                new ErrorHandlingOptions { ShowToast = false });
        }
    }

    private void RestoreSelections()
    {
        for (var i = 0; i < ResourcePanelItems.Count; i++)
            ResourcePanelItems[i].IsEnabled = savedResourceBaseline[i];
    }

    private void CaptureSavedResourceBaseline()
    {
        savedResourceBaseline = ResourcePanelItems.Select(item => item.IsEnabled).ToArray();
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    partial void OnIsResourcePanelBusyChanged(bool value) => RefreshSaveEnabled();
    partial void OnIsResourcePanelUidEditingChanged(bool value) => RefreshSaveEnabled();
    partial void OnIsResourcePanelUidMissingChanged(bool value) => RefreshSaveEnabled();

    private void OnResourcePanelItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResourcePanelItem.IsEnabled)) RefreshSaveEnabled();
    }

    private void RefreshSaveEnabled()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        IsResourcePanelSaveEnabled = IsResourcePanelVisible && CanEditResources && IsResourcePanelUidPresent && HasUnsavedResourceChanges
            && ResourcePanelItems.All(item => item.IsOperable);
    }

    // 写入 UID 和后续加载共用一个取消作用域，关闭等待其结束，避免迟到的结果覆盖新面板。
    private Task RunOperationAsync(bool isSave, Func<CancellationToken, Task> body)
    {
        if (!CanChangeResourcePanel()) return Task.CompletedTask;
        operationCts = new CancellationTokenSource();
        saving = isSave;
        IsResourcePanelBusy = true;
        operationTask = CompleteOperationAsync(operationCts, body);
        return operationTask;
    }

    private async Task CompleteOperationAsync(CancellationTokenSource cts, Func<CancellationToken, Task> body)
    {
        try
        {
            await body(cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            operationCts = null;
            saving = false;
            IsResourcePanelBusy = false;
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        operationCts?.Cancel();
        pendingDiscardAction = null;
        DiscardChangesConfirm.Confirmed -= ConfirmDiscardChangesAsync;
        foreach (var item in ResourcePanelItems)
            item.PropertyChanged -= OnResourcePanelItemPropertyChanged;
    }
}
