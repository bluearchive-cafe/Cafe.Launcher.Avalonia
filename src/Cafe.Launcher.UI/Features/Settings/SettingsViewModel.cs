using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog.Events;

namespace Cafe.Launcher.UI.Features.Settings;

/// <summary>设置页消费的核心写入、更新与日志协作者聚合。</summary>
internal sealed record SettingsCoreServices(
    ISavedSettingsWriter SavedSettingsWriter,
    ILauncherUpdateService LauncherUpdateService,
    LauncherUpdatePresenter UpdatePresenter,
    UnifiedLogger UnifiedLogger,
    IGameInstallationPath GameInstallationPath);

/// <summary>设置页各分类子 ViewModel 聚合。</summary>
internal sealed record SettingsFeatureChildren(
    SettingsOptionsViewModel Options,
    SettingsAppearanceViewModel Appearance,
    SettingsGameRuntimeViewModel GameRuntime);

/// <summary>设置页消费的表现层通用服务聚合。</summary>
internal sealed record SettingsPresentationServices(
    LocalizationService Localizer,
    SnackbarService SnackbarService,
    DialogsViewModel Dialogs,
    IErrorDiagnostics ErrorHandling,
    IFilePickerService FilePickerService);

internal partial class SettingsViewModel : ObservableObject, IDisposable, IModalContentViewModel, ILanguageAwarePresentation
{
    private readonly ISavedSettingsWriter savedSettingsWriter;
    private readonly LocalizationService localizer;
    private readonly SnackbarService snackbarService;
    private readonly ILauncherUpdateService launcherUpdateService;
    public LauncherUpdatePresenter Updates { get; }
    [ObservableProperty] private string? saveError;
    [ObservableProperty] private string? gamePathError;
    [ObservableProperty] private string? previewError;
    [ObservableProperty] private bool backgroundPickerFailed;
    private readonly DialogsViewModel dialogs;
    private readonly SettingsEditor editor;
    private readonly UnifiedLogger unifiedLogger;
    private readonly IGameInstallationPath gameInstallationPath;
    private readonly IErrorDiagnostics errorHandling;
    private readonly IFilePickerService filePickerService;
    private readonly LatestRefresh appearancePreviewRefresh = new();
    private bool disposed;

    /// <summary>
    /// 保存前等待在途外观预览落定的总预算。预览链路含远端图下载（受 HttpClient
    /// 默认超时约束）属有界等待，但仍设上限防止未来加入无超时操作后保存被无限挂起；
    /// 超时后按当前状态继续保存。测试可调小。
    /// </summary>
    internal static TimeSpan AppearancePreviewSettleTimeout = TimeSpan.FromMinutes(2);

    // 协调接缝，由父级在构造完成后注入。
    public Func<LauncherSettings, AppearancePreview, CancellationToken, Task>? PreviewAppearanceAsync { get; set; }

    /// <summary>应用设置落盘后的派生效果（由壳层持有）。</summary>
    public ISavedSettingsFollowThrough? SavedSettingsFollowThrough { get; set; }

    /// <summary>
    /// 设置状态编辑器。XAML 通过 <c>Editor.Current.*</c> 绑定设置值，
    /// 通过本 ViewModel 属性绑定选项集合与 UI 状态。
    /// </summary>
    public SettingsEditor Editor => editor;
    public SettingsOptionsViewModel Options { get; }
    public SettingsAppearanceViewModel Appearance { get; }

    /// <summary>游戏分类的运行时可用性流程；状态探测、构建发现与运行器路径选择都在其内部收口。</summary>
    public SettingsGameRuntimeViewModel GameRuntime { get; }

    public SettingsViewModel(
        SettingsCoreServices core,
        SettingsFeatureChildren children,
        SettingsPresentationServices presentation)
    {
        savedSettingsWriter = core.SavedSettingsWriter;
        localizer = presentation.Localizer;
        snackbarService = presentation.SnackbarService;
        launcherUpdateService = core.LauncherUpdateService;
        Updates = core.UpdatePresenter;
        dialogs = presentation.Dialogs;
        unifiedLogger = core.UnifiedLogger;
        gameInstallationPath = core.GameInstallationPath;
        editor = children.Appearance.Editor;
        Options = children.Options;
        Appearance = children.Appearance;
        errorHandling = presentation.ErrorHandling;
        filePickerService = presentation.FilePickerService;
        GameRuntime = children.GameRuntime;
        editor.PropertyChanged += OnEditorPropertyChanged;
        editor.CurrentPropertyChanged += OnCurrentSettingChanged;
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsEditor.IsDirty))
        {
            OnPropertyChanged(nameof(IsSettingsDirty));
            OnPropertyChanged(nameof(CanSaveSettings));
            OnPropertyChanged(nameof(SaveStatusText));
            SaveSettingsCommand.NotifyCanExecuteChanged();
        }

        if (e.PropertyName == nameof(SettingsEditor.Current))
        {
            // Current 实例会被整体替换（保存后草稿换成归一化值），展示值须随之重算。
            Updates.SetSavedChannel(editor.GetSavedSnapshot().UpdateChannel);
            SaveError = GamePathError = null;
            OnPropertyChanged(nameof(GamePathDisplay));
            OnPropertyChanged(nameof(HasGamePathChanges));
            OnPropertyChanged(nameof(IsGameWindowedModeSelected));
            OnPropertyChanged(nameof(IsGameWindowCustomSizeSelected));
        }
    }

    private void OnCurrentSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherSettings.GamePath))
        {
            GamePathError = null;
            OnPropertyChanged(nameof(GamePathDisplay));
            OnPropertyChanged(nameof(HasGamePathChanges));
        }

        if (e.PropertyName is nameof(LauncherSettings.GameWindowMode) or nameof(LauncherSettings.GameWindowSizeMode))
        {
            OnPropertyChanged(nameof(IsGameWindowedModeSelected));
            OnPropertyChanged(nameof(IsGameWindowCustomSizeSelected));
        }

        if (AppearancePreview.ForChange(e.PropertyName) is { } preview)
        {
            if (e.PropertyName is nameof(LauncherSettings.CustomBackgroundPath) or nameof(LauncherSettings.BackgroundSource))
                BackgroundPickerFailed = false;
            RequestAppearancePreview(preview);
        }
    }

    // ── 设置页 UI 状态 ───────────────────────────────────────────────────

    public bool IsSettingsDirty => editor.IsDirty;

    public bool CanSaveSettings => editor.HasSnapshot && IsSettingsDirty && !IsSaving;

    /// <summary>本地化保存按钮文案；即使按钮禁用时也会显示「正在保存」。</summary>
    public string SaveButtonText => localizer.T(IsSaving ? LocalizationKeys.SettingsSaving : LocalizationKeys.Save);

    /// <summary>跨分类共享草稿的统一状态文案，保存中状态优先显示。</summary>
    public string SaveStatusText => IsSaving
        ? localizer.T(LocalizationKeys.SettingsSaving)
        : IsSettingsDirty ? localizer.T(LocalizationKeys.UnsavedChanges) : string.Empty;

    /// <summary>
    /// 游戏路径行的展示值：长路径做段感知中间省略（见 <see cref="PathMiddleEllipsis"/>），
    /// 保住盘符与末段目录名；草稿真值仍是 <c>Editor.Current.GamePath</c>。
    /// </summary>
    public string GamePathDisplay => PathMiddleEllipsis.MiddleEllipsize(editor.Current.GamePath);

    /// <summary>维护操作始终针对已生效的安装目录，因此需等待路径编辑落盘。</summary>
    public bool HasGamePathChanges => editor.HasGamePathChanges;

    /// <summary>窗口化时显示尺寸来源；其他模式忽略尺寸设置。</summary>
    public bool IsGameWindowedModeSelected => editor.Current.GameWindowMode == GameWindowModes.Windowed;

    /// <summary>仅在窗口化并选择自定义宽高时显示宽度/高度输入框。</summary>
    public bool IsGameWindowCustomSizeSelected =>
        IsGameWindowedModeSelected && editor.Current.GameWindowSizeMode == GameWindowSizeModes.Custom;

    [ObservableProperty]
    private bool isUnsavedChangesVisible;

    [ObservableProperty]
    private bool isSaving;

    private string selectedCategory = SettingsCategoryCodes.General;

    public string SelectedCategory
    {
        get => selectedCategory;
        set
        {
            if (!SetProperty(ref selectedCategory, SettingsCategoryCodes.Normalize(value)))
            {
                return;
            }

            OnPropertyChanged(nameof(IsGeneralCategorySelected));
            OnPropertyChanged(nameof(IsGameCategorySelected));
            OnPropertyChanged(nameof(IsDownloadNetworkCategorySelected));
            OnPropertyChanged(nameof(IsAppearanceCategorySelected));
            OnPropertyChanged(nameof(IsAdvancedCategorySelected));
            OnPropertyChanged(nameof(IsAboutCategorySelected));
            if (selectedCategory == SettingsCategoryCodes.Game)
            {
                GameRuntime.RefreshStatus();
            }
        }
    }

    public bool IsGeneralCategorySelected => SelectedCategory == SettingsCategoryCodes.General;
    public bool IsGameCategorySelected => SelectedCategory == SettingsCategoryCodes.Game;
    public bool IsDownloadNetworkCategorySelected => SelectedCategory == SettingsCategoryCodes.DownloadNetwork;
    public bool IsAppearanceCategorySelected => SelectedCategory == SettingsCategoryCodes.Appearance;
    public bool IsAdvancedCategorySelected => SelectedCategory == SettingsCategoryCodes.Advanced;
    public bool IsAboutCategorySelected => SelectedCategory == SettingsCategoryCodes.About;

    internal Task PendingAppearancePreview => appearancePreviewRefresh.Pending;

    // ── 供父 ViewModel 调用的公共 API ─────────────────────────────────────

    /// <summary>在设置面板打开或放弃更改时由父级调用，载入设置快照。</summary>
    public void LoadFromSnapshot(LauncherSettings settings)
    {
        editor.ApplySnapshot(settings);
        BackgroundPickerFailed = false;
        PreviewError = null;
        Appearance.Open(settings);
        GameRuntime.RefreshStatus();
    }

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    public void RefreshLocalizedText()
    {
        Updates.RefreshText();
        Options.RefreshDisplayNames();
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(SaveStatusText));
        GameRuntime.RefreshLocalizedText();
    }

    /// <summary>在保留当前活动草稿及其外观控件状态的前提下应用刷新后的设置。</summary>
    public void ApplyLauncherSettings(LauncherSettings settings)
    {
        if (editor.TryRefreshSnapshot(settings))
        {
            Appearance.Load(settings);
        }

        ApplyLogLevel(settings.LogLevel);
    }

    // ── 命令 ──────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        var channel = editor.GetSavedSnapshot().UpdateChannel;
        var request = Updates.BeginCheck(channel);
        try
        {
            var result = await launcherUpdateService.CheckForUpdateAsync(channel);
            await Updates.PresentAsync(result, LauncherUpdateTrigger.Manual, request);
        }
        catch (Exception exception)
        {
            Updates.ReportFailure(exception, request);
            await errorHandling.RecordAsync("Launcher update check failed.", exception);
        }
    }

    /// <summary>打开共享的启动器设置重置确认弹窗（由壳层执行实际重置）。</summary>
    [RelayCommand]
    private void RequestResetSettings() => dialogs.SettingsResetConfirm.Show();

    [RelayCommand(CanExecute = nameof(CanSaveSettings))]
    private async Task SaveSettingsAsync()
    {
        if (!CanSaveSettings)
        {
            return;
        }

        LauncherSettings settings;
        IsSaving = true;
        try
        {
            // 先让当前设置快照对应的壁纸预览完成；若此处先取消，新的壁纸可能尚未
            // 落入 BackgroundViewModel，随后取色会错误地读取上一张壁纸。
            await WaitForAppearancePreviewToSettleAsync();
            CancelAppearancePreview();

            await Appearance.CommitPaletteAsync();

            // 落盘值而非草稿对象：归一化会改写草稿里的表示（大小写、trim、色板去重），
            // 后续的跟随动作与编辑器都必须以真正落盘的那个值为准。在事务内读取草稿保证等待并发写入完成。
            settings = await savedSettingsWriter.ReplaceAsync(previous =>
            {
                var snapshot = editor.GetSnapshot();
                // 用户在设置页主动修改了关闭行为，视为已确认偏好，首次关闭不再重复弹窗。
                if (!string.Equals(previous.CloseBehavior, snapshot.CloseBehavior, StringComparison.Ordinal))
                {
                    snapshot.CloseBehaviorConfirmed = true;
                }

                return snapshot;
            });
        }
        catch (Exception exception)
        {
            SaveError = localizer.T(LocalizationKeys.SettingsSaveFailed);
            await errorHandling.RecordAsync("Settings save failed.", exception);
            return;
        }
        finally
        {
            // 保存态以落盘为界：之后的派生效果可能包含整段壳刷新，
            // 不能继续把页脚留在「正在保存」并锁住导航、关闭与编辑。
            IsSaving = false;
        }

        await ApplySavedSettingsAsync(settings);
    }

    /// <summary>
    /// 落盘后的成功反馈与派生效果。它不属于保存态：值已经写进磁盘，
    /// 这里的失败不能再报「保存失败」。
    /// </summary>
    private async Task ApplySavedSettingsAsync(LauncherSettings settings)
    {
        var followThrough = SavedSettingsFollowThrough;
        var handoff = followThrough?.Apply(settings);

        SaveError = null;
        snackbarService.Show(localizer.T(LocalizationKeys.SettingsSaved), MessageSeverity.Success, key: "settings");
        GameRuntime.RefreshStatus();

        if (followThrough is null || handoff is null)
        {
            return;
        }

        try
        {
            await followThrough.CompleteAsync(handoff);
        }
        catch (Exception exception)
        {
            // 只留诊断：值已落盘，再弹「保存失败」会与已显示的成功提示自相矛盾。
            await errorHandling.RecordAsync(
                "Settings follow-through failed.",
                exception);
        }
    }

    [RelayCommand]
    private async Task ChooseGamePathAsync()
    {
        try
        {
            if (await PickInstallationDraftAsync(editor.Current.GamePath) is { } path)
            {
                editor.Current.GamePath = path;
                GamePathError = null;
            }
        }
        catch (Exception exception)
        {
            GamePathError = localizer.T(LocalizationKeys.GamePathUpdateFailed);
            await errorHandling.RecordAsync("Game path selection failed.", exception);
        }
    }

    /// <summary>选择安装目录草稿，不修改已保存设置。</summary>
    public async Task<string?> PickInstallationDraftAsync(string startPath)
    {
        var picked = await filePickerService.PickFolderAsync(localizer.T(LocalizationKeys.ChooseInstallFolder), startPath);
        return string.IsNullOrWhiteSpace(picked) ? null : NormalizeInstallationFolder(picked);
    }

    private string NormalizeInstallationFolder(string path)
    {
        // 先检查输入本身。归一化会补齐游戏子目录，不能把文件或相对路径伪装成可用目录。
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || File.Exists(path))
            throw new ArgumentException("Invalid installation folder.", nameof(path));

        var normalized = gameInstallationPath.NormalizeGamePath(path);
        if (File.Exists(normalized)) throw new IOException("Installation folder conflicts with a file.");
        return normalized;
    }

    /// <summary>通过已保存设置的跟随流程提交显式安装或定位路径操作。</summary>
    public async Task<bool> CommitInstallationPathAsync(string path)
    {
        try
        {
            var folder = NormalizeInstallationFolder(path);
            var saved = await savedSettingsWriter.UpdateAsync(settings => settings.GamePath = folder);
            if (SavedSettingsFollowThrough is { } followThrough)
                await followThrough.CompleteAsync(followThrough.Apply(saved));
            return true;
        }
        catch (Exception exception)
        {
            await errorHandling.RecordAsync("Settings game path update failed.", exception);
            return false;
        }
    }

    [RelayCommand]
    private Task ChooseBackgroundFileAsync() => ChooseBackgroundAsync(folder: false);

    [RelayCommand]
    private Task ChooseBackgroundFolderAsync() => ChooseBackgroundAsync(folder: true);

    private async Task ChooseBackgroundAsync(bool folder)
    {
        string? pickedPath;
        try
        {
            pickedPath = folder
                ? await filePickerService.PickFolderAsync(localizer.T(LocalizationKeys.ChooseBackgroundFolderTitle))
                : await filePickerService.PickBackgroundFileAsync(localizer.T(LocalizationKeys.ChooseBackgroundFileTitle),
                    localizer.T(LocalizationKeys.BackgroundFileTypes));
            BackgroundPickerFailed = false;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception exception)
        {
            BackgroundPickerFailed = true;
            await errorHandling.RecordAsync("Background selection failed.", exception);
            return;
        }
        if (string.IsNullOrWhiteSpace(pickedPath)) return;

        editor.Current.CustomBackgroundPath = pickedPath;
        editor.Current.BackgroundSource = BackgroundSources.Custom;
    }

    [RelayCommand]
    private void ClearBackground()
    {
        editor.Current.CustomBackgroundPath = "";
        editor.Current.BackgroundSource = BackgroundSources.Bundled;
    }

    public async Task DiscardChangesAsync()
    {
        IsUnsavedChangesVisible = false;
        BackgroundPickerFailed = false;
        CancelAppearancePreview();
        editor.Discard();
        GameRuntime.RefreshStatus();
        Appearance.Load(editor.Current);
        RequestAppearancePreview(AppearancePreview.Restore);
        await appearancePreviewRefresh.Pending;
    }

    public void KeepEditing()
    {
        IsUnsavedChangesVisible = false;
    }

    private void RequestAppearancePreview(AppearancePreview preview)
    {
        appearancePreviewRefresh.Run(null, token => PreviewCurrentAppearanceAsync(preview, token));
    }

    private void CancelAppearancePreview() => appearancePreviewRefresh.Cancel();

    private Task WaitForAppearancePreviewToSettleAsync() =>
        TaskSettler.WaitAsync(() => appearancePreviewRefresh.Pending, AppearancePreviewSettleTimeout);

    private async Task PreviewCurrentAppearanceAsync(
        AppearancePreview preview,
        CancellationToken cancellationToken)
    {
        if (PreviewAppearanceAsync is null)
        {
            return;
        }

        try
        {
            await PreviewAppearanceAsync(editor.GetSnapshot(), preview, cancellationToken);
            if (!cancellationToken.IsCancellationRequested) PreviewError = null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!cancellationToken.IsCancellationRequested) PreviewError = localizer.T(LocalizationKeys.AppearancePreviewFailed);
            await errorHandling.RecordAsync("Settings appearance preview failed.", exception);
        }
    }

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSaveSettings));
        OnPropertyChanged(nameof(SaveButtonText));
        OnPropertyChanged(nameof(SaveStatusText));
        SaveSettingsCommand.NotifyCanExecuteChanged();
    }

    partial void OnSaveErrorChanged(string? value)
    {
        if (value is not null) snackbarService.Withdraw("settings");
    }

    internal void ApplyLogLevel(string logLevelCode)
    {
        try
        {
            var level = logLevelCode switch
            {
                LogLevels.Verbose => LogEventLevel.Verbose,
                LogLevels.Debug => LogEventLevel.Debug,
                LogLevels.Warning => LogEventLevel.Warning,
                LogLevels.Error => LogEventLevel.Error,
                LogLevels.Fatal => LogEventLevel.Fatal,
                _ => LogEventLevel.Information
            };
            unifiedLogger.SetMinimumLevel(level);
        }
        catch (Exception ex)
        {
            // 日志级别应用为尽力而为操作，绝不能中断设置流程。
            System.Diagnostics.Debug.WriteLine(
                $"Settings: failed to apply log level: {ErrorDiagnostics.Describe(ex)}");
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancelAppearancePreview();
        GameRuntime.Dispose();
        editor.PropertyChanged -= OnEditorPropertyChanged;
        editor.CurrentPropertyChanged -= OnCurrentSettingChanged;
        Appearance.Dispose();
    }
}
