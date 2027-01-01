using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Services.GameRuntime;
using Cafe.Launcher.UI.ViewModels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.Features.Settings;

/// <summary>
/// 设置页游戏分类的 Linux 运行时可用性流程：状态行、Proton 构建发现与运行器路径选择。
/// 目录选择和环境探测失败留在对应的设置项；
/// 刷新按代次保护忙碌标记，被取消的旧运行不会清掉新运行的忙态。
/// </summary>
internal sealed partial class SettingsGameRuntimeViewModel : ObservableObject, ILanguageAwarePresentation, IDisposable
{
    private readonly SettingsEditor editor;
    private readonly SettingsOptionsViewModel options;
    private readonly LocalizationService localizer;
    private readonly IGameRuntime gameRuntime;
    private readonly IFilePickerService filePickerService;
    private readonly IProtonBuildDiscovery protonBuildDiscovery;
    private readonly IErrorDiagnostics? diagnostics;

    /// <summary>运行器/路径连续编辑时合并刷新，避免每次按键都探测版本并扫描磁盘。</summary>
    private const int StatusRefreshDebounceMilliseconds = 300;

    private readonly LatestRefresh statusRefresh = new();
    private IReadOnlyList<GameRuntimeStatusEntry>? statusEntries;
    private int statusRefreshGeneration;
    private bool disposed;

    public SettingsGameRuntimeViewModel(
        SettingsEditor editor,
        SettingsOptionsViewModel options,
        LocalizationService localizer,
        IGameRuntime gameRuntime,
        IFilePickerService filePickerService,
        IProtonBuildDiscovery protonBuildDiscovery,
        IErrorDiagnostics? diagnostics = null)
    {
        this.editor = editor;
        this.options = options;
        this.localizer = localizer;
        this.gameRuntime = gameRuntime;
        this.filePickerService = filePickerService;
        this.protonBuildDiscovery = protonBuildDiscovery;
        this.diagnostics = diagnostics;
        editor.PropertyChanged += OnEditorPropertyChanged;
        editor.CurrentPropertyChanged += OnCurrentSettingChanged;
    }

    /// <summary>自定义可执行文件路径仅在显式选择具体运行器时生效。</summary>
    public bool IsRunnerPathEnabled =>
        editor.Current.GameRuntime.Runner is GameRuntimeRunners.Umu or GameRuntimeRunners.Wine;

    /// <summary>
    /// 多行分运行器可用性摘要，例如「UMU / Proton: Available, /usr/bin/umu-run (1.4.4)」。
    /// </summary>
    [ObservableProperty]
    private string statusSummary = string.Empty;

    [ObservableProperty]
    private bool isStatusRefreshing;

    [ObservableProperty]
    private bool buildDiscoveryFailed;

    [ObservableProperty] private bool prefixPickerFailed;
    [ObservableProperty] private bool protonPickerFailed;
    [ObservableProperty] private bool statusFailed;

    internal Task PendingStatusRefresh => statusRefresh.Pending;

    /// <summary>已发现的已安装构建仅作为候选建议，发现过程不会修改草稿。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBuilds))]
    [NotifyPropertyChangedFor(nameof(SelectedBuild))]
    private IReadOnlyList<SettingOption> builds = [];

    public bool HasBuilds => Builds.Count > 0;

    /// <summary>选择已发现的构建与手动输入写入同一路径字段。</summary>
    public string? SelectedBuild
    {
        get
        {
            var currentPath = NormalizePath(editor.Current.GameRuntime.ProtonPath);
            if (currentPath.Length == 0)
            {
                return null;
            }

            return Builds.FirstOrDefault(build =>
                string.Equals(NormalizePath(build.Code), currentPath, GamePathValidator.PathComparison))?.Code;
        }
        set
        {
            // 候选刷新后若手输路径不在列表内，绑定会把 null 写回；此时必须保留
            // 自定义路径，只有用户选中具体候选才改写草稿。清空请使用路径输入框。
            if (value is not null)
            {
                editor.Current.GameRuntime.ProtonPath = value;
            }
        }
    }

    /// <inheritdoc/>
    public void RefreshLocalizedText()
    {
        if (statusEntries is not null)
        {
            StatusSummary = BuildStatusSummary(statusEntries);
        }
        else if (StatusFailed) StatusSummary = localizer.T(LocalizationKeys.GameRuntimeStatusFailed);
    }

    /// <summary>
    /// 异步触发运行时状态行的可用性刷新。由于会执行真实的版本探测，
    /// 必须留在保存与打开设置的关键路径之外。
    /// </summary>
    [RelayCommand]
    public void RefreshStatus() => QueueStatusRefresh(debounce: null);

    [RelayCommand]
    private Task ChoosePrefixPathAsync() => PickRuntimeFolderAsync(
        LocalizationKeys.GameRuntimePrefixPath,
        () => editor.Current.GameRuntime.PrefixPath,
        path => editor.Current.GameRuntime.PrefixPath = path);

    [RelayCommand]
    private Task ChooseProtonPathAsync() => PickRuntimeFolderAsync(
        LocalizationKeys.GameRuntimeProtonPath,
        () => editor.Current.GameRuntime.ProtonPath,
        path => editor.Current.GameRuntime.ProtonPath = path);

    internal string BuildStatusSummary(IReadOnlyList<GameRuntimeStatusEntry> entries)
    {
        var visibleRunnerIds = options.GameRuntimeRunner.Select(option => option.Code).ToHashSet();
        return string.Join(
            Environment.NewLine,
            entries.Where(entry => visibleRunnerIds.Contains(entry.RunnerId))
                .Select(FormatStatusEntry));
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        statusRefresh.Cancel();
        editor.PropertyChanged -= OnEditorPropertyChanged;
        editor.CurrentPropertyChanged -= OnCurrentSettingChanged;
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsEditor.Current))
        {
            return;
        }

        // Current 实例会被整体替换（保存后草稿换成归一化值），展示值须随之重算。
        PrefixPickerFailed = ProtonPickerFailed = false;
        OnPropertyChanged(nameof(IsRunnerPathEnabled));
        OnPropertyChanged(nameof(SelectedBuild));
    }

    private void OnCurrentSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        var replaced = e.PropertyName == nameof(LauncherSettings.GameRuntime);
        if (replaced || e.PropertyName == nameof(GameRuntimeSettings.PrefixPath)) PrefixPickerFailed = false;
        if (replaced || e.PropertyName == nameof(GameRuntimeSettings.ProtonPath)) ProtonPickerFailed = false;
        if (replaced || e.PropertyName == nameof(GameRuntimeSettings.Runner))
        {
            OnPropertyChanged(nameof(IsRunnerPathEnabled));
        }

        if (replaced || e.PropertyName is nameof(GameRuntimeSettings.Runner) or nameof(GameRuntimeSettings.RunnerPath))
        {
            QueueStatusRefresh(TimeSpan.FromMilliseconds(StatusRefreshDebounceMilliseconds));
        }

        if (replaced || e.PropertyName == nameof(GameRuntimeSettings.ProtonPath))
        {
            OnPropertyChanged(nameof(SelectedBuild));
        }
    }

    private async Task PickRuntimeFolderAsync(
        LocalizationKeys titleKey,
        Func<string?> currentPath,
        Action<string> applyPath)
    {
        var prefix = titleKey == LocalizationKeys.GameRuntimePrefixPath;
        try
        {
            var path = await filePickerService.PickFolderAsync(localizer.T(titleKey), currentPath());
            if (prefix) PrefixPickerFailed = false;
            else ProtonPickerFailed = false;
            if (!string.IsNullOrWhiteSpace(path)) applyPath(path);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (prefix) PrefixPickerFailed = true;
            else ProtonPickerFailed = true;
            if (diagnostics is not null) await diagnostics.RecordAsync("Runtime folder selection failed.", exception);
        }
    }

    /// <summary>
    /// 启动最新一次刷新并标记状态行为忙碌。通过代次保护忙碌标记，
    /// 避免被取消的旧运行清掉新运行的忙态。
    /// </summary>
    private void QueueStatusRefresh(TimeSpan? debounce)
    {
        if (disposed)
        {
            return;
        }

        var generation = ++statusRefreshGeneration;
        IsStatusRefreshing = true;
        statusRefresh.Run(
            debounce,
            cancellationToken => RefreshStatusAsync(generation, cancellationToken));
    }

    private async Task RefreshStatusAsync(int generation, CancellationToken cancellationToken)
    {
        statusEntries = null;
        StatusFailed = false;
        BuildDiscoveryFailed = false;
        StatusSummary = localizer.T(LocalizationKeys.GameRuntimeStatusChecking);
        try
        {
            try
            {
                var runtimeConfiguration = GameRuntimeConfiguration.FromSettings(editor.Current.GameRuntime);
                var entries = await gameRuntime
                    .GetStatusesAsync(runtimeConfiguration, cancellationToken)
                    .ConfigureAwait(true);
                cancellationToken.ThrowIfCancellationRequested();
                statusEntries = entries;
                StatusSummary = BuildStatusSummary(entries);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    StatusFailed = true;
                    StatusSummary = localizer.T(LocalizationKeys.GameRuntimeStatusFailed);
                    if (diagnostics is not null) await diagnostics.RecordAsync("Runtime status refresh failed.", exception);
                }
            }

            try
            {
                var builds = await Task.Run(protonBuildDiscovery.Discover, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Builds = builds.Select(build => new SettingOption
                {
                    Code = build.Path,
                    DisplayName = build.Name,
                    Description = build.Path
                }).ToArray();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                // 构建发现为尽力而为操作，但状态行需提示可重试，
                // 避免在后台遗留未处理的失败任务。
                if (!cancellationToken.IsCancellationRequested)
                {
                    Builds = [];
                    BuildDiscoveryFailed = true;
                    if (diagnostics is not null) await diagnostics.RecordAsync("Proton discovery failed.", exception);
                }
            }
        }
        finally
        {
            if (generation == statusRefreshGeneration)
            {
                IsStatusRefreshing = false;
            }
        }
    }

    private string FormatStatusEntry(GameRuntimeStatusEntry entry)
    {
        var name = GameRuntimeRunnerDisplay.RunnerName(localizer, entry.RunnerId);
        var status = GameRuntimeRunnerDisplay.Status(localizer, entry.Availability.Status);

        var path = entry.Availability.ExecutablePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return localizer.F(LocalizationKeys.GameRuntimeStatusEntryFormat, name, status);
        }

        var detail = string.IsNullOrWhiteSpace(entry.Availability.Version)
            ? path
            : localizer.F(LocalizationKeys.GameRuntimeStatusDetailFormat, path, entry.Availability.Version);
        return localizer.F(LocalizationKeys.GameRuntimeStatusEntryDetailFormat, name, status, detail);
    }

    private static string NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : Path.TrimEndingDirectorySeparator(path.Trim());
}
