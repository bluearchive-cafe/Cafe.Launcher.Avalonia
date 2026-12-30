using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Features.ResourcePanel;

/// <summary>
/// 资源面板 ViewModel，仅负责可观察状态、命令与本地化文案；
/// UID 解析、并行 API 读取、模式映射与保存序列化均委托给 <see cref="ResourcePanelService"/>。
/// </summary>
internal partial class ResourcePanelViewModel : ObservableObject, IDisposable, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly ResourcePanelService resourcePanelService;
    private readonly LocalizationService localizer;
    private readonly ToastService toastService;
    private readonly IErrorHandlingService errorHandling;
    private readonly CancellationTokenSource lifetimeCts = new();
    private readonly CancellationToken lifetimeToken;
    private bool disposed;
    private CancellationTokenSource? operationCts;
    private CancellationToken operationToken;
    private Task operationTask = Task.CompletedTask;
    private ResourcePanelOperationKind operationKind;
    private Func<Task>? pendingDiscardAction;
    private string patchUrlGroup = PatchUrlGroups.Official;
    private bool isSettingUidSource;
    private string? lastLoadedUid;
    private IReadOnlyList<bool> savedResourceBaseline = [false, false, false];

    /// <summary>获取是否有任意资源开关与上次保存或加载的基线不一致。</summary>
    /// <remarks>基线与条目表按位对齐，直接通过序列比较判定脏状态。</remarks>
    private bool HasUnsavedResourceChanges =>
        !savedResourceBaseline.SequenceEqual(ResourcePanelItems.Select(item => item.IsEnabled));

    /// <summary>获取资源偏好或正在编辑的 UID 是否存在未保存更改。</summary>
    public bool HasUnsavedChanges => HasUnsavedResourceChanges
        || ((IsResourcePanelUidEditing || IsResourcePanelUidMissing) && ManualResourcePanelUid.Trim() != ResourcePanelUid);

    /// <summary>在关闭、重载或切换 UID 前保护尚未保存的编辑。</summary>
    public ConfirmationDialogViewModel DiscardChangesConfirm { get; }

    /// <summary>当用户在非 Cafe 下载源下尝试打开资源面板时触发。</summary>
    public event Action? ResourcePanelSourceConfirmRequested;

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
        // 在任何 await 之前取 Token：Dispose 回收源之后，迟到的命令入口仍能
        // 读到已取消的 Token，而不是抛 ObjectDisposedException。
        lifetimeToken = lifetimeCts.Token;
        foreach (var item in ResourcePanelItems)
        {
            item.PropertyChanged += OnResourcePanelItemPropertyChanged;
        }

        UpdateUidPresent();
    }

    [ObservableProperty]
    private bool isResourcePanelVisible;

    /// <summary>
    /// 获取当前是否正在执行加载或保存。忙碌时会阻塞会发起新操作的命令并冻结开关卡片，
    /// 但从不阻塞关闭面板，确保关闭始终作为通用取消入口可用。
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshResourcePanelCommand), nameof(SetUidSourceCommand), nameof(SaveManualResourcePanelUidCommand))]
    private bool isResourcePanelBusy;

    private bool CanChangeResourcePanel() => !IsResourcePanelBusy;

    [ObservableProperty]
    private bool isResourcePanelSaveEnabled;

    [ObservableProperty]
    private bool isResourcePanelUidMissing;

    [ObservableProperty]
    private bool isResourcePanelUidEditing;

    private bool isResourcePanelUidPresent;
    public bool IsResourcePanelUidPresent
    {
        get => isResourcePanelUidPresent;
        private set => SetProperty(ref isResourcePanelUidPresent, value);
    }

    [ObservableProperty]
    private string resourcePanelUid = "";

    [ObservableProperty]
    private string resourcePanelUidText = "";

    [ObservableProperty]
    private string manualResourcePanelUid = "";

    [ObservableProperty]
    private string resourcePanelMessage = "";

    /// <summary>获取当前内联消息是否为错误级别（驱动提示条的错误样式）。</summary>
    [ObservableProperty]
    private bool isResourcePanelMessageError;

    [ObservableProperty]
    private string selectedResourcePanelUidSource = ResourcePanelUidSources.Auto;

    public bool IsResourcePanelUidSourceCustom =>
        SelectedResourcePanelUidSource == ResourcePanelUidSources.Custom;

    public ObservableCollection<ResourcePanelItem> ResourcePanelItems { get; } =
    [
        new ResourcePanelItem(ResourcePanelResourceCodes.Text),
        new ResourcePanelItem(ResourcePanelResourceCodes.Voice),
        new ResourcePanelItem(ResourcePanelResourceCodes.Media)
    ];

    // ── 供父 ViewModel 调用的公共 API ─────────────────────────────────────

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    /// <remarks>
    /// UID 展示文案的刷新也在这里（此前由 ShellViewModel.ApplyLanguage 代拉）：
    /// UID 是本 VM 自己的状态，它的本地化包装不该由壳层代笔。
    /// </remarks>
    public void RefreshLocalizedText()
    {
        RefreshDisplayNames();
        if (!string.IsNullOrWhiteSpace(ResourcePanelUid))
        {
            ResourcePanelUidText = localizer.F(LocalizationKeys.ResourcePanelCurrentUid, ResourcePanelUid);
        }
    }

    /// <summary>由父级语言切换流程调用，刷新条目显示名称与状态文案。</summary>
    public void RefreshDisplayNames()
    {
        var displayNames = new[]
        {
            localizer.T(LocalizationKeys.ResourcePanelGameText),
            localizer.T(LocalizationKeys.ResourcePanelMainVoice),
            localizer.T(LocalizationKeys.ResourcePanelMedia)
        };
        if (ResourcePanelItems.All(item => string.IsNullOrWhiteSpace(item.StatusText)))
        {
            MarkItemsLoading(preserveVersions: true);
        }

        for (var i = 0; i < ResourcePanelItems.Count; i++)
        {
            var item = ResourcePanelItems[i];
            item.DisplayName = displayNames[i];
            item.StatusText = ResolveStatusText(item.Status);
        }
    }

    private string ResolveStatusText(ResourcePanelItemStatus status) => status switch
    {
        ResourcePanelItemStatus.Ready => localizer.T(LocalizationKeys.ResourcePanelReady),
        ResourcePanelItemStatus.Waiting => localizer.T(LocalizationKeys.ResourcePanelWaiting),
        ResourcePanelItemStatus.Loading => localizer.T(LocalizationKeys.ResourcePanelLoading),
        ResourcePanelItemStatus.Failed => localizer.T(LocalizationKeys.ResourcePanelFailed),
        _ => localizer.T(LocalizationKeys.ResourcePanelLoading)
    };

    public void ApplySettings(LauncherSettings settings)
    {
        patchUrlGroup = settings.PatchUrlGroup;
    }

    // ── 命令 ──────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task OpenResourcePanelAsync()
    {
        if (!string.Equals(patchUrlGroup, PatchUrlGroups.Cafe, StringComparison.Ordinal))
        {
            ResourcePanelSourceConfirmRequested?.Invoke();
            return;
        }

        await OpenPanelDirectlyAsync();
    }

    /// <summary>跳过 Cafe 下载源检查直接打开面板，供父级切换源后调用。</summary>
    public async Task OpenPanelDirectlyAsync()
    {
        if (disposed)
        {
            return;
        }

        IsResourcePanelVisible = true;
        await LoadResourcePanelAsync();
    }

    /// <summary>
    /// 随时关闭面板（即使加载或保存仍在进行中）：取消并等待在途请求结束，避免面板关闭后
    /// 仍有残留续延写回状态。若正在保存或存在未保存输入，仍保留放弃确认弹窗，防止静默丢失用户输入。
    /// </summary>
    [RelayCommand]
    private Task CloseResourcePanelAsync()
    {
        if (disposed)
        {
            return Task.CompletedTask;
        }

        // 保存中的关闭按「放弃保存」处理：先确认再取消，不静默丢弃用户输入。
        if (operationKind == ResourcePanelOperationKind.Save || HasUnsavedChanges)
        {
            pendingDiscardAction = ClosePanelCoreAsync;
            DiscardChangesConfirm.Show(localizer.T(LocalizationKeys.ResourcePanelUnsavedChangesMessage));
            return Task.CompletedTask;
        }

        return ClosePanelCoreAsync();
    }

    private async Task ClosePanelCoreAsync()
    {
        await CancelOperationAsync();
        if (disposed)
        {
            return;
        }

        IsResourcePanelVisible = false;
        if (operationCts is null)
        {
            // 取消后不残留「加载中/保存失败」提示：迟到的完成回调已被取消令牌挡住。
            SetResourcePanelMessage("");
        }
    }

    [RelayCommand]
    private void CancelDiscardChanges()
    {
        pendingDiscardAction = null;
        DiscardChangesConfirm.CancelCommand.Execute(null);
    }

    private Task RunAfterDiscardAsync(Func<Task> action, bool includeUid = true)
    {
        if (IsResourcePanelBusy || disposed)
            return Task.CompletedTask;

        if (HasUnsavedResourceChanges || (includeUid && HasUnsavedChanges))
        {
            pendingDiscardAction = action;
            DiscardChangesConfirm.Show(localizer.T(LocalizationKeys.ResourcePanelUnsavedChangesMessage));
            return Task.CompletedTask;
        }

        return action();
    }

    private async Task ConfirmDiscardChangesAsync()
    {
        var action = pendingDiscardAction;
        pendingDiscardAction = null;
        // 忙碌不再是拒绝理由：保存中的关闭正是靠这条路径先确认再取消。
        if (action is null || disposed)
            return;

        for (var i = 0; i < ResourcePanelItems.Count; i++)
            ResourcePanelItems[i].IsEnabled = savedResourceBaseline[i];
        ManualResourcePanelUid = ResourcePanelUid;
        IsResourcePanelUidEditing = false;
        await action();
    }

    [RelayCommand]
    private void BeginEditResourcePanelUid()
    {
        ManualResourcePanelUid = ResourcePanelUid;
        IsResourcePanelUidEditing = true;
    }

    [RelayCommand]
    private void CancelEditResourcePanelUid()
    {
        IsResourcePanelUidEditing = false;
    }

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private Task SetUidSourceAsync(string source) =>
        RunAfterDiscardAsync(() => RunOperationAsync(
            ResourcePanelOperationKind.Load,
            cancellationToken => SetUidSourceCoreAsync(source, cancellationToken)));

    private async Task SetUidSourceCoreAsync(string source, CancellationToken cancellationToken)
    {
        try
        {
            await resourcePanelService.SaveUidSourceAsync(source, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await LoadResourcePanelCoreAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetResourcePanelMessage(localizer.F(LocalizationKeys.ResourcePanelLoadFailed, exception.Message), isError: true);
            await resourcePanelService.LogErrorAsync("Resource panel source switch failed.", exception);
        }
    }

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private Task RefreshResourcePanelAsync() =>
        RunAfterDiscardAsync(LoadResourcePanelAsync);

    [RelayCommand(CanExecute = nameof(CanChangeResourcePanel))]
    private Task SaveManualResourcePanelUidAsync()
    {
        var uid = ManualResourcePanelUid.Trim();
        if (string.IsNullOrWhiteSpace(uid))
        {
            SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelUidEmpty), isError: true);
            return Task.CompletedTask;
        }

        if (!ResourcePanelUidService.IsValidUid(uid))
        {
            SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelUidInvalidFormat), isError: true);
            return Task.CompletedTask;
        }

        return RunAfterDiscardAsync(
            () => RunOperationAsync(
                ResourcePanelOperationKind.Save,
                cancellationToken => SaveManualUidCoreAsync(uid, cancellationToken)),
            includeUid: false);
    }

    private async Task SaveManualUidCoreAsync(string uid, CancellationToken cancellationToken)
    {
        ManualResourcePanelUid = uid;
        IsResourcePanelUidEditing = true;
        try
        {
            await resourcePanelService.SaveManualUidAsync(uid, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ApplyUidSource(ResourcePanelUidSources.Custom);
            ResourcePanelUid = uid;
            ResourcePanelUidText = localizer.F(LocalizationKeys.ResourcePanelCurrentUid, uid);
            IsResourcePanelUidMissing = false;
            IsResourcePanelUidEditing = false;
            SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelUidSaved));
            await LoadResourcePanelDataAsync(uid, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetResourcePanelMessage(localizer.F(LocalizationKeys.ResourcePanelLoadFailed, exception.Message), isError: true);
            MarkItemsFailed();
            await errorHandling.HandleErrorAsync("Resource panel manual UID save failed.", exception,
                new ErrorHandlingOptions { ShowToast = false });
        }
    }

    [RelayCommand]
    private Task SaveResourcePanelAsync()
    {
        if (string.IsNullOrWhiteSpace(ResourcePanelUid))
        {
            IsResourcePanelUidMissing = true;
            SetResourcePanelMessage(localizer.F(LocalizationKeys.ResourcePanelUidMissing, resourcePanelService.CookieLibraryPath));
            return Task.CompletedTask;
        }

        return RunOperationAsync(ResourcePanelOperationKind.Save, SaveConfigCoreAsync);
    }

    private async Task SaveConfigCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            await resourcePanelService.SaveConfigAsync(
                ResourcePanelUid,
                ResourcePanelItems[0].IsEnabled,
                ResourcePanelItems[1].IsEnabled,
                ResourcePanelItems[2].IsEnabled,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelSaved));
            CaptureSavedResourceBaseline();
            RefreshSaveEnabled();
            toastService.ShowSuccess(localizer.T(LocalizationKeys.ResourcePanelSaved));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 关闭放弃保存：基线保持原值，用户确认放弃后已恢复草稿。
        }
        catch (Exception exception)
        {
            var message = localizer.F(LocalizationKeys.ResourcePanelSaveFailed, exception.Message);
            SetResourcePanelMessage(message, isError: true);
            await errorHandling.HandleErrorAsync("Resource panel save failed.", exception,
                new ErrorHandlingOptions { ToastMessage = message });
        }
        finally
        {
            RefreshSaveEnabled();
        }
    }

    // ── 计算属性通知 ──────────────────────────────────────────────────────

    partial void OnIsResourcePanelBusyChanged(bool value) => RefreshSaveEnabled();

    partial void OnIsResourcePanelUidMissingChanged(bool value)
    {
        UpdateUidPresent();
        RefreshSaveEnabled();
    }
    partial void OnIsResourcePanelUidEditingChanged(bool value)
    {
        UpdateUidPresent();
        RefreshSaveEnabled();
    }
    partial void OnManualResourcePanelUidChanged(string value) => OnPropertyChanged(nameof(HasUnsavedChanges));
    partial void OnSelectedResourcePanelUidSourceChanged(string? oldValue, string newValue)
    {
        OnPropertyChanged(nameof(IsResourcePanelUidSourceCustom));
        if (!isSettingUidSource)
        {
            // 保持当前已应用的来源选中状态，直到放弃确认与持久化均成功。
            ApplyUidSource(oldValue ?? ResourcePanelUidSources.Auto);
            SetUidSourceCommand.Execute(newValue);
        }
    }

    private void ApplyUidSource(string source)
    {
        isSettingUidSource = true;
        try
        {
            SelectedResourcePanelUidSource = source;
        }
        finally
        {
            isSettingUidSource = false;
        }
    }

    private void UpdateUidPresent()
    {
        IsResourcePanelUidPresent = !IsResourcePanelUidMissing && !IsResourcePanelUidEditing;
    }

    // ── 内部辅助方法 ──────────────────────────────────────────────────────

    /// <summary>
    /// 在独立取消源下执行一次用户可见的加载或保存，以便关闭流程可以取消并等待其结束。
    /// 嵌套调用（如切换来源或保存手动 UID 后紧接重载）复用当前操作作用域，使一次关闭即可取消整条链路；
    /// 取消源随操作结束释放，反复开关不会累积资源。
    /// </summary>
    private Task RunOperationAsync(ResourcePanelOperationKind kind, Func<CancellationToken, Task> body)
    {
        if (disposed || lifetimeToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        var running = operationCts;
        if (running is { IsCancellationRequested: false })
        {
            return body(operationToken);
        }

        var cts = new CancellationTokenSource();
        operationCts = cts;
        operationToken = cts.Token;
        operationKind = kind;
        IsResourcePanelBusy = true;
        var task = CompleteOperationAsync(cts, body);
        operationTask = task;
        return task;
    }

    private async Task CompleteOperationAsync(CancellationTokenSource cts, Func<CancellationToken, Task> body)
    {
        try
        {
            await body(cts.Token);
        }
        finally
        {
            // 只有仍持有状态的操作才复位：关闭后立即重开时，新操作已接管 Busy。
            if (ReferenceEquals(operationCts, cts))
            {
                operationCts = null;
                operationToken = default;
                operationKind = ResourcePanelOperationKind.None;
                operationTask = Task.CompletedTask;
                IsResourcePanelBusy = false;
            }

            cts.Dispose();
        }
    }

    /// <summary>取消正在运行的操作并等待其状态复位，确保不残留未决续延。</summary>
    private async Task CancelOperationAsync()
    {
        var task = operationTask;
        operationCts?.Cancel();
        try
        {
            await task;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task LoadResourcePanelAsync() =>
        RunOperationAsync(ResourcePanelOperationKind.Load, LoadResourcePanelCoreAsync);

    private async Task LoadResourcePanelCoreAsync(CancellationToken cancellationToken)
    {
        IsResourcePanelUidEditing = false;
        SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelLoading));
        MarkItemsLoading(preserveVersions: true);
        try
        {
            var (source, uid) = await resourcePanelService.ResolveUidAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            ApplyUidSource(source);
            ResourcePanelUid = uid;
            ResourcePanelUidText = string.IsNullOrWhiteSpace(uid)
                ? ""
                : localizer.F(LocalizationKeys.ResourcePanelCurrentUid, uid);
            ManualResourcePanelUid = uid;
            if (string.IsNullOrWhiteSpace(uid))
            {
                IsResourcePanelUidMissing = true;
                SetResourcePanelMessage(localizer.F(LocalizationKeys.ResourcePanelUidMissing, resourcePanelService.CookieLibraryPath));
                MarkItemsFailed();
                return;
            }

            IsResourcePanelUidMissing = false;
            await LoadResourcePanelDataAsync(uid, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            SetResourcePanelMessage(localizer.F(LocalizationKeys.ResourcePanelLoadFailed, exception.Message), isError: true);
            MarkItemsFailed();
            await resourcePanelService.LogErrorAsync("Resource panel load failed.", exception);
        }
        finally
        {
            RefreshSaveEnabled();
        }
    }

    private void RefreshSaveEnabled()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        IsResourcePanelSaveEnabled =
            !IsResourcePanelBusy &&
            !IsResourcePanelUidMissing &&
            !IsResourcePanelUidEditing &&
            HasUnsavedResourceChanges &&
            ResourcePanelItems.Count > 0 &&
            ResourcePanelItems.All(i => i is { Status: ResourcePanelItemStatus.Ready or ResourcePanelItemStatus.Waiting });
    }

    private void OnResourcePanelItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ResourcePanelItem.IsEnabled))
        {
            RefreshSaveEnabled();
        }
    }

    /// <summary>将当前开关状态冻结为「无未保存更改」基线。</summary>
    private void CaptureSavedResourceBaseline()
    {
        savedResourceBaseline = ResourcePanelItems.Select(item => item.IsEnabled).ToArray();
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private async Task LoadResourcePanelDataAsync(string uid, CancellationToken cancellationToken)
    {
        // 版本归属判定：同一 UID 的重载保留旧值防刷新闪烁；换 UID 时旧数据作废归零。
        var preserveVersions = string.Equals(lastLoadedUid, uid, StringComparison.Ordinal);
        MarkItemsLoading(preserveVersions);
        SetResourcePanelMessage(localizer.T(LocalizationKeys.ResourcePanelLoading));
        var result = await resourcePanelService.LoadDataAsync(uid, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        lastLoadedUid = uid;
        ApplyResult(result);
        CaptureSavedResourceBaseline();
        SetResourcePanelMessage(localizer.T(LocalizationKeys.StatusNetworkLoaded));
    }

    private void ApplyResult(IReadOnlyList<ResourcePanelItemData> result)
    {
        // 装载结果与条目表按位对齐，不再按 code 逐一查找。
        for (var i = 0; i < ResourcePanelItems.Count; i++)
        {
            ApplyItem(ResourcePanelItems[i], result[i]);
        }
    }

    private void ApplyItem(ResourcePanelItem item, ResourcePanelItemData data)
    {
        item.OfficialVersion = data.OfficialVersion;
        item.LocalizedVersion = data.LocalizedVersion;
        item.IsEnabled = data.IsEnabled;
        if (data.IsReady)
        {
            SetState(item, ResourcePanelItemStatus.Ready, "CheckCircle", localizer.T(LocalizationKeys.ResourcePanelReady));
        }
        else
        {
            SetState(item, ResourcePanelItemStatus.Waiting, "ClockOutline", localizer.T(LocalizationKeys.ResourcePanelWaiting));
        }
    }

    /// <summary>统一写入条目状态的三个字段（枚举、图标与文案）。</summary>
    private static void SetState(ResourcePanelItem item, ResourcePanelItemStatus status, string iconKind, string statusText)
    {
        item.Status = status;
        item.StatusIconKind = iconKind;
        item.StatusText = statusText;
    }

    /// <summary>将全部条目标记为加载中；保留版本时维持已加载的版本号以避免刷新闪烁。</summary>
    private void MarkItemsLoading(bool preserveVersions)
    {
        foreach (var item in ResourcePanelItems)
        {
            SetState(item, ResourcePanelItemStatus.Loading, "Sync", localizer.T(LocalizationKeys.ResourcePanelLoading));
            if (!preserveVersions)
            {
                item.OfficialVersion = "--";
                item.LocalizedVersion = "--";
            }
        }
    }

    /// <summary>将全部条目标记为失败，同时保留上次成功数据以便排查。</summary>
    private void MarkItemsFailed()
    {
        foreach (var item in ResourcePanelItems)
        {
            SetState(item, ResourcePanelItemStatus.Failed, "AlertCircle", localizer.T(LocalizationKeys.ResourcePanelFailed));
        }
    }

    /// <summary>同步设置内联消息与错误级别，确保提示条样式与文案始终一致。</summary>
    private void SetResourcePanelMessage(string message, bool isError = false)
    {
        ResourcePanelMessage = message;
        IsResourcePanelMessageError = isError;
    }

    private enum ResourcePanelOperationKind
    {
        None,
        Load,
        Save
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        operationCts?.Cancel();
        pendingDiscardAction = null;
        DiscardChangesConfirm.Confirmed -= ConfirmDiscardChangesAsync;
        lifetimeCts.Cancel();
        foreach (var item in ResourcePanelItems)
        {
            item.PropertyChanged -= OnResourcePanelItemPropertyChanged;
        }

        lifetimeCts.Dispose();
    }
}
