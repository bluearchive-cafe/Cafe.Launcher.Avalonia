using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Features.Shell;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class MainWindowViewModel : ObservableObject, IDisposable
{
    /// <summary>本地活动统计、网络诊断与便携配置导入导出呈现模型。</summary>
    public LauncherToolsViewModel Tools { get; }

    /// <summary>在游戏会话活跃且时钟入口可见，或报告面板已打开时刷新游玩时长显示。</summary>
    public void RefreshPlayTimeIfVisible()
    {
        if (Operations.IsGameSessionActive && Tools.ShowPlayTime
            || Tools.IsReportPanelVisible)
            Tools.RefreshPlayTime();
    }

    [RelayCommand]
    private async Task OpenPlayTimeAsync()
    {
        if (disposed || ModalHost.Top is not null) return;
        await Tools.OpenReportPanelCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task NextWallpaperAsync()
    {
        var draft = Settings.Editor.GetSnapshot();
        if (BackgroundViewModel.HasCustomWallpaperFolder(draft))
            await Background.UpdateBackgroundImageAsync(draft, null, CancellationToken.None, cycle: true);
    }

    private readonly ShellLifecycle runtime;
    private bool disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMotionEnabled))]
    private bool isMotionReduced = true;

    [ObservableProperty]
    private bool isBusy;

    public bool IsMotionEnabled => !IsMotionReduced;
    public bool IsStatusDetailHidden => Settings.Editor.Current.StatusDetailMode == StatusDetailModes.Hidden;

    public ShellViewModel Shell { get; }
    public BackgroundViewModel Background { get; }
    public RemoteContentViewModel RemoteContent { get; }
    public DialogsViewModel Dialogs { get; }
    public GameOperationsViewModel Operations { get; }
    public SnackbarHostViewModel Snackbars { get; }
    public WindowChromeViewModel WindowChrome { get; }
    public SettingsViewModel Settings { get; }
    public ResourcePanelViewModel ResourcePanel { get; }
    public LogViewerDialogViewModel LogViewer { get; }
    public LogExportDialogViewModel LogExport { get; }
    public ModalHostViewModel ModalHost { get; }

    internal Task PendingStartupUpdateCheck => runtime.PendingStartupUpdateCheck;

    public MainWindowViewModel(
        ShellPresentationFamily family,
        ShellLifecycle runtime)
    {
        Tools = family.Tools;
        this.runtime = runtime;
        Shell = family.Shell;
        Background = family.Background;
        RemoteContent = family.RemoteContent;
        Dialogs = family.Dialogs;
        Operations = family.Operations;
        Snackbars = family.Snackbars;
        WindowChrome = family.WindowChrome;
        Settings = family.Settings;
        ResourcePanel = family.ResourcePanel;
        LogViewer = family.LogViewer;
        LogExport = family.LogExport;
        ModalHost = family.ModalHost;

        runtime.PresentationChanged += OnRuntimePresentationChanged;
        runtime.StatusDetailModeChanged += OnStatusDetailModeChanged;
        OnRuntimePresentationChanged();
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        runtime.InitializeAsync(cancellationToken);

    /// <summary>
    /// 首启分支不执行完整初始化（快照由向导驱动后再加载）；动效偏好需在向导显示前
    /// 按默认配置先行应用，否则首启向导全程处于降动效。
    /// </summary>
    public void ApplyFirstLaunchMotionPreference() =>
        runtime.ApplyFirstLaunchMotionPreference();

    /// <summary>等待壳层收尾并将内存中的本地活动记录落盘。</summary>
    public async Task PrepareForShutdownAsync()
    {
        await runtime.PrepareForShutdownAsync();
        await Tools.FlushAsync();
    }

    public void RefreshSystemMotionPreference() => runtime.RefreshSystemMotionPreference();

    public void RefreshDecemberEighthEasterEggDate() => runtime.RefreshDecemberEighthEasterEggDate();

    public void StartDecemberEighthDateWatch() => runtime.StartDecemberEighthDateWatch();

    [RelayCommand]
    private Task RefreshAsync(CancellationToken cancellationToken = default) =>
        runtime.RefreshAsync(cancellationToken);

    public bool TryHandleEscape() => runtime.TryHandleEscape();

    internal Task HandleOperationsRefreshRequestedAsync(GameOperationsRefreshMode mode) =>
        runtime.HandleOperationsRefreshRequestedAsync(mode);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        runtime.PresentationChanged -= OnRuntimePresentationChanged;
        runtime.StatusDetailModeChanged -= OnStatusDetailModeChanged;
        runtime.Dispose();
    }

    private void OnRuntimePresentationChanged()
    {
        IsBusy = runtime.IsBusy;
        IsMotionReduced = runtime.IsMotionReduced;
    }

    private void OnStatusDetailModeChanged()
    {
        OnPropertyChanged(nameof(IsStatusDetailHidden));
    }
}
