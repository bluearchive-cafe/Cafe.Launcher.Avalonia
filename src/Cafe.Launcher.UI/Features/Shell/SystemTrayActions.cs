using System;
using System.ComponentModel;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>为系统托盘聚合壳层呈现状态与操作，使原生托盘适配器不直接依赖具体功能模块类型。</summary>
internal sealed class SystemTrayActions : IDisposable
{
    private readonly MainWindowViewModel viewModel;
    private readonly IGameSessionMonitor sessionMonitor;
    private bool disposed;

    /// <summary>订阅与主窗口一致的呈现状态、命令及游戏会话监视器变化。</summary>
    public SystemTrayActions(MainWindowViewModel viewModel, IGameSessionMonitor sessionMonitor)
    {
        this.viewModel = viewModel;
        this.sessionMonitor = sessionMonitor;
        viewModel.Shell.PropertyChanged += OnPresentationChanged;
        viewModel.Operations.PropertyChanged += OnPresentationChanged;
        viewModel.ModalHost.PropertyChanged += OnPresentationChanged;
        viewModel.Settings.PropertyChanged += OnPresentationChanged;
        viewModel.Operations.StartGameCommand.CanExecuteChanged += OnCommandChanged;
        viewModel.WindowChrome.ToggleSettingsCommand.CanExecuteChanged += OnCommandChanged;
        sessionMonitor.StateChanged += OnSessionChanged;
    }

    /// <summary>当影响托盘显示或菜单项可用性的状态发生变化时触发。</summary>
    public event Action? Changed;

    /// <summary>获取当前产品名称。</summary>
    public string ProductName => viewModel.Shell.ProductName;

    /// <summary>获取游戏是否正在启动中。</summary>
    public bool IsGameStarting => sessionMonitor.State == GameSessionState.Starting;

    /// <summary>获取游戏是否正在运行中。</summary>
    public bool IsGameRunning => sessionMonitor.State == GameSessionState.Running;

    /// <summary>获取当前是否允许从托盘启动游戏。</summary>
    public bool CanStartGame => !disposed
        && viewModel.Operations.IsControlPanelVisible
        && !viewModel.Shell.IsBusy
        && !viewModel.Operations.IsDownloadRunning
        && !IsGameStarting && !IsGameRunning
        && viewModel.ModalHost.IsBaseLayerInteractive
        && viewModel.Operations.StartGameCommand.CanExecute(null);

    /// <summary>获取当前是否允许从托盘结束游戏进程。</summary>
    public bool CanTerminateGame => !disposed
        && (IsGameStarting || IsGameRunning)
        && !viewModel.Shell.IsBusy
        && !viewModel.Operations.IsDownloadRunning
        && !viewModel.Operations.IsUninstallExecuting
        && viewModel.ModalHost.IsBaseLayerInteractive
        && viewModel.Operations.CanTerminateGame;

    /// <summary>获取当前是否允许从托盘退出启动器。</summary>
    public bool CanExit => !disposed && !viewModel.Operations.IsUninstallExecuting;

    /// <summary>获取当前是否允许从托盘打开设置页。</summary>
    public bool CanOpenSettings => !disposed && !viewModel.Settings.IsSaving
        && viewModel.WindowChrome.ToggleSettingsCommand.CanExecute(null)
        && (viewModel.ModalHost.IsBaseLayerInteractive || viewModel.ModalHost.IsSettingsInteractive);

    /// <summary>在允许启动时触发启动游戏命令。</summary>
    public void StartGame()
    {
        if (CanStartGame)
        {
            viewModel.Operations.StartGameCommand.Execute(null);
        }
    }

    /// <summary>在允许结束时触发请求结束游戏命令。</summary>
    public void TerminateGame()
    {
        if (CanTerminateGame)
        {
            viewModel.Operations.RequestTerminateGameCommand.Execute(null);
        }
    }

    /// <summary>在允许打开且设置页尚未显示时打开设置页。</summary>
    public void OpenSettings()
    {
        if (CanOpenSettings && !viewModel.WindowChrome.IsSettingsVisible)
        {
            viewModel.WindowChrome.ToggleSettingsCommand.Execute(null);
        }
    }

    private void OnPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or ""
            or nameof(ShellViewModel.IsBusy)
            or nameof(ShellViewModel.ProductName)
            or nameof(GameOperationsViewModel.IsControlPanelVisible)
            or nameof(GameOperationsViewModel.IsDownloadRunning)
            or nameof(GameOperationsViewModel.IsUninstallExecuting)
            or nameof(GameOperationsViewModel.CanTerminateGame)
            or nameof(ModalHostViewModel.IsBaseLayerInteractive)
            or nameof(ModalHostViewModel.IsSettingsInteractive)
            or nameof(Features.Settings.SettingsViewModel.IsSaving))
        {
            Changed?.Invoke();
        }
    }

    private void OnCommandChanged(object? sender, EventArgs e) => Changed?.Invoke();
    private void OnSessionChanged() => Changed?.Invoke();

    /// <summary>在 DI 释放呈现族前解除所有事件订阅。</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        viewModel.Shell.PropertyChanged -= OnPresentationChanged;
        viewModel.Operations.PropertyChanged -= OnPresentationChanged;
        viewModel.ModalHost.PropertyChanged -= OnPresentationChanged;
        viewModel.Settings.PropertyChanged -= OnPresentationChanged;
        viewModel.Operations.StartGameCommand.CanExecuteChanged -= OnCommandChanged;
        viewModel.WindowChrome.ToggleSettingsCommand.CanExecuteChanged -= OnCommandChanged;
        sessionMonitor.StateChanged -= OnSessionChanged;
    }
}
