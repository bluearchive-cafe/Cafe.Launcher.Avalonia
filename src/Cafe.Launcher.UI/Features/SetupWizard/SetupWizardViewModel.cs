using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.ViewModels;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Constants;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using System.Linq;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.Features.SetupWizard;

/// <summary>协调首次启动安装向导的步骤状态、校验逻辑与设置输出。</summary>
internal partial class SetupWizardViewModel : ObservableObject, IModalContentViewModel, IDisposable, ILanguageAwarePresentation
{
    private const int StepCount = 7;
    private const int AgreementStep = 2;
    private const int GamePathStep = 3;
    private const int ReviewStep = 6;

    // 路径文本框 TwoWay 绑定下每个字符都会触发刷新；全量状态读取 + 写探测
    // 对 UNC/慢速介质是真实磁盘 IO，按此窗口防抖合并连续击键。
    private static readonly TimeSpan GamePathStatusDebounce = TimeSpan.FromMilliseconds(300);

    private readonly LocalizationService localizer;
    private readonly IGameInstallationPath gameInstallationPath;
    private readonly ILocalInstallationStateStore localInstallationStateStore;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly IFilePickerService filePickerService;
    private readonly IErrorDiagnostics errorDiagnostics;
    private readonly LauncherBuildIdentity? buildIdentity;
    private readonly Func<AgreementDocuments.Content> loadAgreement;
    private bool hasInitializedGamePath;
    private bool isDisposed;
    private readonly LatestRefresh gamePathRefresh = new();

    internal Task PendingGamePathStatus => gamePathRefresh.Pending;
    private LauncherSettings? baselineSettings;
    private AgreementDocuments.Content? agreement;

    /// <summary>
    /// 创建安装向导，默认值与 <see cref="LauncherSettings.CreateDefaults"/> 对齐。
    /// <paramref name="buildIdentity"/> 携带宿主发布渠道，使预发布构建默认选择测试版更新通道；
    /// <paramref name="agreementLoader"/> 支持注入以便测试模拟文档加载失败，生产环境读取内嵌资源。
    /// </summary>
    public SetupWizardViewModel(
        LocalizationService localizer,
        IGameInstallationPath gameInstallationPath,
        ILocalInstallationStateStore localInstallationStateStore,
        ILauncherDiagnostics diagnostics,
        IFilePickerService filePickerService,
        LauncherBuildIdentity? buildIdentity = null,
        Func<AgreementDocuments.Content>? agreementLoader = null,
        IErrorDiagnostics? errorHandling = null)
    {
        this.localizer = localizer;
        this.gameInstallationPath = gameInstallationPath;
        this.localInstallationStateStore = localInstallationStateStore;
        this.diagnostics = diagnostics;
        this.filePickerService = filePickerService;
        errorDiagnostics = errorHandling ?? new ErrorDiagnostics(diagnostics);
        this.buildIdentity = buildIdentity;
        loadAgreement = agreementLoader ?? AgreementDocuments.Load;

        var defaults = LauncherSettings.CreateDefaults(buildIdentity);
        language = defaults.Language;
        patchUrlGroup = defaults.PatchUrlGroup;
        gamePath = defaults.GamePath;
        proxyMode = defaults.ProxyMode;
        RefreshDownloadSources();
    }

    /// <summary>获取安装向导的本地化下载源选项列表。</summary>
    public IReadOnlyList<SetupWizardDownloadSourceItem> DownloadSources { get; private set; } = [];

    // ── 步骤状态 ──────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFirstStep))]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(StepProgress))]
    [NotifyPropertyChangedFor(nameof(IsAgreementStep))]
    private int step;

    partial void OnStepChanged(int value)
    {
        if (value == GamePathStep && !hasInitializedGamePath)
        {
            hasInitializedGamePath = true;
            if (string.IsNullOrWhiteSpace(GamePath))
            {
                GamePath = gameInstallationPath.GetDefaultGamePath();
            }
        }

        if (value == GamePathStep)
        {
            RefreshGamePathStatus();
        }
    }

    public bool IsFirstStep => Step == 0;
    public bool IsLastStep => IsConsentUpdateMode ? Step == AgreementStep : Step == ReviewStep;
    public bool IsAgreementStep => Step == AgreementStep;

    /// <summary>
    /// 协议更新后重新征询时只保留协议步骤，完成即写回原设置；
    /// 此时不显示进度、上一步与跳过。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLastStep))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(CanSkip))]
    [NotifyPropertyChangedFor(nameof(StepProgress))]
    private bool isConsentUpdateMode;

    /// <summary>获取向导标题栏显示的当前步骤进度文案。</summary>
    public string StepProgress => IsConsentUpdateMode
        ? localizer.F(LocalizationKeys.SetupWizardStepProgress, 1, 1)
        : localizer.F(LocalizationKeys.SetupWizardStepProgress, Step + 1, StepCount);

    public bool CanGoNext => Step switch
    {
        AgreementStep => IsAgreementAccepted,
        GamePathStep => IsGamePathReady,
        _ => true
    };

    public bool CanGoPrevious => !IsConsentUpdateMode && Step > 0;

    /// <summary>获取是否允许执行跳过命令；须先同意协议且非协议复核模式。</summary>
    public bool CanSkip => IsAgreementAccepted && !IsConsentUpdateMode;

    // ── 协议 ──────────────────────────────────────────────────────

    [ObservableProperty]
    private bool hasReadAgreement;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(CanSkip))]
    private bool isAgreementAccepted;

    /// <summary>获取内嵌协议正文是否加载成功；为 <see langword="false"/> 时保持同意门禁锁定。</summary>
    public bool IsAgreementAvailable => AgreementDocumentContent.IsAvailable;

    /// <summary>获取向导中展示的内嵌协议与隐私政策 Markdown 正文。</summary>
    public string AgreementMarkdown
    {
        get
        {
            var content = AgreementDocumentContent;
            return content.IsAvailable
                ? content.Markdown
                : $"# {localizer.T(LocalizationKeys.AgreementUnavailable)}\n\n{content.LoadError}";
        }
    }

    private AgreementDocuments.Content AgreementDocumentContent =>
        agreement ??= loadAgreement();

    /// <summary>获取当前待同意协议的版本说明文案。</summary>
    public string AgreementVersionText =>
        localizer.F(LocalizationKeys.AgreementVersion, LauncherAgreement.CurrentVersion);

    /// <summary>
    /// 当用户阅读至协议文档末尾后启用同意勾选框。
    /// 文档加载失败时保持门禁锁定，防止简短的降级提示文本立即满足已读滚动条件。
    /// </summary>
    public void MarkAgreementRead()
    {
        if (IsAgreementAvailable && !HasReadAgreement)
        {
            HasReadAgreement = true;
        }
    }

    // ── 设置项 ────────────────────────────────────────────────────

    [ObservableProperty]
    private string language;

    partial void OnLanguageChanged(string value)
    {
        LanguagePreviewRequested?.Invoke(value);
        RefreshDownloadSources();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(IsPatchUrlGroupCafe))]
    [NotifyPropertyChangedFor(nameof(IsPatchUrlGroupOfficial))]
    private string patchUrlGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    [NotifyPropertyChangedFor(nameof(IsGamePathEmpty))]
    [NotifyPropertyChangedFor(nameof(GamePathDisplay))]
    private string gamePath;

    partial void OnGamePathChanged(string value)
    {
        PathPickerFailed = false;
        // 击键驱动的变更走防抖；进入步骤等程序性刷新仍为立即（见 OnStepChanged）。
        RefreshGamePathStatus(GamePathStatusDebounce);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GamePathStatusText))]
    [NotifyPropertyChangedFor(nameof(GamePathSeverity))]
    [NotifyPropertyChangedFor(nameof(GamePathPresentation))]
    [NotifyPropertyChangedFor(nameof(IsGamePathChecking))]
    [NotifyPropertyChangedFor(nameof(IsGamePathReady))]
    [NotifyPropertyChangedFor(nameof(IsGamePathCorruptedInstallation))]
    [NotifyPropertyChangedFor(nameof(IsGamePathInaccessible))]
    [NotifyPropertyChangedFor(nameof(IsGamePathNotWritable))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    private SetupWizardGamePathStatus gamePathStatus;

    [ObservableProperty] private bool pathPickerFailed;

    public MessageSeverity GamePathSeverity => IsGamePathChecking ? MessageSeverity.Info
        : IsGamePathReady ? MessageSeverity.Success : MessageSeverity.Error;

    public string GamePathStatusText => GamePathStatus switch
    {
        SetupWizardGamePathStatus.Checking => localizer.T(LocalizationKeys.SetupWizardGamePathChecking),
        SetupWizardGamePathStatus.AvailableForInstallation => localizer.T(LocalizationKeys.SetupWizardGamePathAvailable),
        SetupWizardGamePathStatus.ValidInstallation => localizer.T(LocalizationKeys.SetupWizardGamePathInstalled),
        SetupWizardGamePathStatus.CorruptedInstallation => localizer.T(LocalizationKeys.SetupWizardGamePathCorrupted),
        SetupWizardGamePathStatus.Inaccessible => localizer.T(LocalizationKeys.SetupWizardGamePathInaccessible),
        SetupWizardGamePathStatus.NotWritable => localizer.T(LocalizationKeys.SetupWizardGamePathNotWritable),
        _ => string.Empty
    };

    /// <summary>获取当前游戏路径状态的本地化标题与描述。</summary>
    public SetupWizardGamePathPresentation GamePathPresentation => new(
        localizer.T(LocalizationKeys.SetupWizardGamePathStatusTitle),
        ResolveGamePathPresentationDescription());

    public bool IsGamePathChecking => GamePathStatus == SetupWizardGamePathStatus.Checking;

    public bool IsGamePathReady => GamePathStatus is SetupWizardGamePathStatus.AvailableForInstallation
        or SetupWizardGamePathStatus.ValidInstallation;

    public bool IsGamePathCorruptedInstallation =>
        GamePathStatus == SetupWizardGamePathStatus.CorruptedInstallation;

    public bool IsGamePathInaccessible => GamePathStatus == SetupWizardGamePathStatus.Inaccessible;

    public bool IsGamePathNotWritable => GamePathStatus == SetupWizardGamePathStatus.NotWritable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProxyAuto))]
    [NotifyPropertyChangedFor(nameof(IsProxyDirect))]
    [NotifyPropertyChangedFor(nameof(IsProxySystem))]
    private string proxyMode;

    // ── 单选按钮辅助属性 ──────────────────────────────────────────

    public bool IsPatchUrlGroupCafe
    {
        get => PatchUrlGroup == PatchUrlGroups.Cafe;
        set { if (value) PatchUrlGroup = PatchUrlGroups.Cafe; }
    }

    public bool IsPatchUrlGroupOfficial
    {
        get => PatchUrlGroup == PatchUrlGroups.Official;
        set { if (value) PatchUrlGroup = PatchUrlGroups.Official; }
    }

    public bool IsProxyAuto
    {
        get => ProxyMode == ProxyModes.Auto;
        set { if (value) ProxyMode = ProxyModes.Auto; }
    }

    public bool IsProxyDirect
    {
        get => ProxyMode == ProxyModes.Direct;
        set { if (value) ProxyMode = ProxyModes.Direct; }
    }

    public bool IsProxySystem
    {
        get => ProxyMode == ProxyModes.System;
        set { if (value) ProxyMode = ProxyModes.System; }
    }

    public bool IsGamePathEmpty => string.IsNullOrWhiteSpace(GamePath);

    /// <summary>
    /// 复核页路径展示值：段感知中间省略（见 <see cref="PathMiddleEllipsis"/>）。
    /// 仅作展示；设置输出的真值仍是 <see cref="GamePath"/>（BuildSettings 内再归一化）。
    /// </summary>
    public string GamePathDisplay => PathMiddleEllipsis.MiddleEllipsize(GamePath);

    // ── 摘要显示名（进入末步时计算） ──────────────────────────────

    public string? LanguageDisplayName { get; private set; }
    public string? DownloadSourceDisplayName { get; private set; }
    public string? ProxyDisplayName { get; private set; }

    /// <summary>获取复核页按编辑顺序排列的摘要行列表。</summary>
    public IReadOnlyList<SetupWizardSummaryItem> SummaryItems { get; private set; } = [];

    // ── 事件 ──────────────────────────────────────────────────────

    public event Func<LauncherSettings, Task>? SettingsApplied;

    /// <summary>当用户切换语言且需要在保存前实时预览时触发。</summary>
    public event Action<string>? LanguagePreviewRequested;

    // ── 命令 ──────────────────────────────────────────────────────

    /// <summary>当用户在同意协议前关闭向导时触发，宿主应退出进程。</summary>
    public event Action? AgreementExitRequested;

    [RelayCommand]
    private void Next()
    {
        if (IsConsentUpdateMode || Step >= ReviewStep) return;
        if (!CanGoNext) return;
        Step++;
        if (IsLastStep)
        {
            RefreshSummaryDisplayNames();
        }
    }

    [RelayCommand]
    private void Previous()
    {
        if (IsConsentUpdateMode || Step <= 0) return;
        Step--;
    }

    [RelayCommand]
    private async Task CompleteAsync()
    {
        // 协议是完成向导的前置条件；重新征询模式下协议步骤同时是末步，也必须先勾选。
        if (!IsAgreementAccepted)
        {
            return;
        }

        await ApplySettingsAsync(BuildSettings());
    }

    [RelayCommand]
    private void GoToStep(int targetStep)
    {
        if (IsConsentUpdateMode || targetStep < 0 || targetStep >= StepCount || targetStep > Step)
        {
            return;
        }

        Step = targetStep;
    }

    [RelayCommand]
    private async Task SkipAsync()
    {
        // 未同意协议时跳过等于绕过门禁：直接退出，绝不以默认设置继续。
        if (!IsAgreementAccepted || IsConsentUpdateMode)
        {
            AgreementExitRequested?.Invoke();
            return;
        }

        var settings = baselineSettings?.DeepClone() ?? LauncherSettings.CreateDefaults(buildIdentity);
        settings.AcceptedAgreementVersion = LauncherAgreement.CurrentVersion;
        await ApplySettingsAsync(settings);
    }

    [ObservableProperty] private string? saveError;

    private async Task ApplySettingsAsync(LauncherSettings settings)
    {
        SaveError = null;
        try
        {
            await AsyncEvent.InvokeSequentiallyAsync(SettingsApplied, settings);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SaveError = localizer.T(LocalizationKeys.SettingsSaveFailed);
            await errorDiagnostics.RecordAsync("Setup wizard settings save failed.", exception);
        }
    }

    [RelayCommand]
    private async Task BrowseGamePathAsync()
    {
        try
        {
            var picked = await filePickerService.PickFolderAsync(localizer.T(LocalizationKeys.ChooseInstallFolder), GamePath);
            if (string.IsNullOrWhiteSpace(picked)) return;
            GamePath = gameInstallationPath.NormalizeGamePath(picked);
            PathPickerFailed = false;
        }
        catch (Exception exception)
        {
            PathPickerFailed = true;
            await errorDiagnostics.RecordAsync("Selecting the game folder failed.", exception);
        }
    }

    // ── 内部方法 ──────────────────────────────────────────────────

    private void RefreshGamePathStatus(TimeSpan? debounce = null)
    {
        if (isDisposed)
        {
            return;
        }

        var path = GamePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            gamePathRefresh.Cancel();
            GamePathStatus = SetupWizardGamePathStatus.NotSelected;
            return;
        }

        // 编辑后立即阻止下一步。进入路径页时跳过防抖，并取消原有的等待或探测。
        GamePathStatus = SetupWizardGamePathStatus.Checking;
        gamePathRefresh.Run(debounce, token => RefreshGamePathStatusAsync(path, token));
    }

    private async Task RefreshGamePathStatusAsync(string path, CancellationToken cancellationToken)
    {
        var status = SetupWizardGamePathStatus.Inaccessible;
        try
        {
            status = await CheckGamePathAsync(path, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _ = diagnostics.WarningAsync("SetupWizardGamePathRead", ErrorDiagnostics.Describe(ex), CancellationToken.None);
        }

        // 存储实现可能在取消后仍返回结果，只有最新路径可以更新页面。
        if (!cancellationToken.IsCancellationRequested)
        {
            GamePathStatus = status;
        }
    }

    private async Task<SetupWizardGamePathStatus> CheckGamePathAsync(string path, CancellationToken cancellationToken)
    {
        string normalizedPath;
        try
        {
            normalizedPath = gameInstallationPath.NormalizeGamePath(path);
        }
        catch (Exception ex)
        {
            _ = diagnostics.WarningAsync("SetupWizardGamePathNormalize", ErrorDiagnostics.Describe(ex), CancellationToken.None);
            return SetupWizardGamePathStatus.Inaccessible;
        }

        var state = await localInstallationStateStore.ReadAsync(normalizedPath, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var status = state.Kind switch
        {
            LocalInstallationStateKind.NotInstalled => SetupWizardGamePathStatus.AvailableForInstallation,
            LocalInstallationStateKind.Valid => SetupWizardGamePathStatus.ValidInstallation,
            LocalInstallationStateKind.Corrupted => SetupWizardGamePathStatus.CorruptedInstallation,
            _ => SetupWizardGamePathStatus.Inaccessible
        };

        // 只有新装或修复需要写入。有效安装允许只读，写探测涉及真实文件创建，移出 UI 线程。
        if (status is SetupWizardGamePathStatus.AvailableForInstallation or SetupWizardGamePathStatus.CorruptedInstallation
            && !await Task.Run(() => DirectoryWriteProbe.CanCreate(normalizedPath), cancellationToken))
        {
            return SetupWizardGamePathStatus.NotWritable;
        }

        return status;
    }

    private LauncherSettings BuildSettings()
    {
        if (IsConsentUpdateMode)
        {
            // 重新征询只更新协议版本；其余设置保持落盘原值，不经过任何步骤字段的归一化。
            var consentSettings = baselineSettings!.DeepClone();
            consentSettings.AcceptedAgreementVersion = LauncherAgreement.CurrentVersion;
            return consentSettings;
        }

        var normalizedPath = gameInstallationPath.NormalizeGamePath(GamePath);
        var settings = baselineSettings?.DeepClone() ?? LauncherSettings.CreateDefaults(buildIdentity);
        settings.Language = Language;
        settings.PatchUrlGroup = PatchUrlGroup;
        settings.GamePath = normalizedPath;
        settings.ProxyMode = ProxyMode;
        settings.AcceptedAgreementVersion = LauncherAgreement.CurrentVersion;
        return settings;
    }

    /// <summary>使用已保存设置而非默认值预填充向导。</summary>
    public void LoadFrom(LauncherSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        baselineSettings = settings.DeepClone();
        Language = settings.Language;
        PatchUrlGroup = settings.PatchUrlGroup;
        GamePath = settings.GamePath;
        ProxyMode = settings.ProxyMode;
    }

    /// <summary>
    /// 准备用于重新同意更新后协议的向导：以已保存设置为基线、仅显示协议步骤，
    /// 完成后仅写回新协议版本。
    /// </summary>
    public void PrepareForAgreementUpdate(LauncherSettings settings)
    {
        LoadFrom(settings);
        IsAgreementAccepted = false;
        HasReadAgreement = false;
        IsConsentUpdateMode = true;
        Step = AgreementStep;
        RefreshDownloadSources();
    }

    private void RefreshSummaryDisplayNames()
    {
        LanguageDisplayName = ResolveLanguageDisplayName();
        DownloadSourceDisplayName = localizer.T(GameSettingLabels.DownloadSource(PatchUrlGroup));
        ProxyDisplayName = ResolveProxyDisplayName();
        OnPropertyChanged(nameof(LanguageDisplayName));
        OnPropertyChanged(nameof(DownloadSourceDisplayName));
        OnPropertyChanged(nameof(ProxyDisplayName));

        var editLabel = localizer.T(LocalizationKeys.SetupWizardEditStep);
        SummaryItems =
        [
            new(MaterialIconKind.Translate, localizer.T(LocalizationKeys.SetupWizardLanguage),
                LanguageDisplayName ?? string.Empty, 1, GoToStepCommand, editLabel, HasDivider: false),
            new(MaterialIconKind.CloudDownload, localizer.T(LocalizationKeys.SetupWizardDownloadSource),
                DownloadSourceDisplayName ?? string.Empty, 4, GoToStepCommand, editLabel, HasDivider: true),
            new(MaterialIconKind.FolderSearch, localizer.T(LocalizationKeys.SetupWizardGamePath),
                GamePathDisplay, 3, GoToStepCommand, editLabel, HasDivider: true),
            new(MaterialIconKind.SwapHorizontal, localizer.T(LocalizationKeys.SetupWizardProxy),
                ProxyDisplayName ?? string.Empty, 5, GoToStepCommand, editLabel, HasDivider: true),
        ];
        OnPropertyChanged(nameof(SummaryItems));
    }

    private void RefreshDownloadSources()
    {
        var isCafeRecommended = Language is LauncherLanguages.SimplifiedChinese
            or LauncherLanguages.TraditionalChinese;
        DownloadSources =
        [
            new SetupWizardDownloadSourceItem(
                PatchUrlGroups.Cafe,
                localizer.T(GameSettingLabels.DownloadSource(PatchUrlGroups.Cafe)),
                isCafeRecommended,
                isCafeRecommended
                    ? localizer.T(LocalizationKeys.SetupWizardDownloadSourceCafeRecommendationReason)
                    : string.Empty),
            new SetupWizardDownloadSourceItem(
                PatchUrlGroups.Official,
                localizer.T(GameSettingLabels.DownloadSource(PatchUrlGroups.Official)),
                false,
                string.Empty)
        ];
        OnPropertyChanged(nameof(DownloadSources));
    }

    private string ResolveGamePathPresentationDescription() => GamePathStatus switch
    {
        SetupWizardGamePathStatus.NotSelected => localizer.T(LocalizationKeys.SetupWizardGamePathEmpty),
        _ => GamePathStatusText
    };

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    /// <remarks>
    /// 语言变化统一由 Shell 遍历呈现族分发，向导经宿主 <see cref="DialogsViewModel"/> 刷新，
    /// 不再自订阅 <c>localizer.LanguageChanged</c>。
    /// </remarks>
    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(GamePathStatusText));
        OnPropertyChanged(nameof(GamePathPresentation));
        OnPropertyChanged(nameof(AgreementVersionText));
        OnPropertyChanged(nameof(StepProgress));
        RefreshDownloadSources();
        if (IsLastStep)
        {
            RefreshSummaryDisplayNames();
        }
    }

    /// <summary>
    /// 语言显示名取自 <see cref="LocalizationService.GetLanguageOptions"/> 这一处词表：
    /// 本方法原先把四个语言名各手抄一遍（含「自动」的兜底），与设置页那份是两份独立声明。
    /// </summary>
    private string ResolveLanguageDisplayName() =>
        LocalizationService.GetLanguageOptions(localizer)
            .FirstOrDefault(option => option.Code == Language)?.DisplayName
        ?? localizer.T(LocalizationKeys.LanguageAuto);

    private string ResolveProxyDisplayName() => ProxyMode switch
    {
        ProxyModes.Direct => localizer.T(LocalizationKeys.ProxyDirect),
        ProxyModes.Auto => localizer.T(LocalizationKeys.ProxyAuto),
        ProxyModes.System => localizer.T(LocalizationKeys.ProxySystem),
        _ => ProxyMode
    };

    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        gamePathRefresh.Cancel();
    }
}
