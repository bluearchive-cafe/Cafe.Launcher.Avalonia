using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 设置编辑状态：维护用户正在编辑的草稿（<see cref="Current"/>）以及用于比对的上次已保存快照。
/// 有意保持纯内存、无 I/O——所有生产环境对已保存设置的写入均经由 <see cref="ISavedSettingsWriter"/>，
/// 由其落盘后再将持久化结果回填至此处，确保草稿与磁盘状态一致。
/// </summary>
internal sealed class SettingsEditor : INotifyPropertyChanged, ISavedSettingsObserver
{
    private LauncherSettings current;
    private LauncherSettings snapshot;
    private GameRuntimeSettings? observedRuntime;
    private bool isDirty;

    /// <summary>
    /// 基于默认设置创建新草稿。<paramref name="buildIdentity"/> 仅用于决定默认更新通道
    /// （预发布构建默认 Beta）；由组合根注入，设置加载完成后草稿会被已保存快照替换。
    /// </summary>
    public SettingsEditor(LauncherBuildIdentity? buildIdentity = null)
    {
        var defaults = LauncherSettings.CreateDefaults(buildIdentity);
        current = defaults;
        snapshot = defaults.DeepClone();
        current.PropertyChanged += OnCurrentPropertyChanged;
        ObserveRuntime(current.GameRuntime);
    }

    public LauncherSettings Current => current;

    /// <summary>构造时的占位默认值不能用作编辑和保存的基底。</summary>
    public bool HasSnapshot { get; private set; }

    /// <summary>
    /// 指示 <see cref="Current"/> 是否与上次已保存快照不同（由 <see cref="LauncherSettings.HasSameSettingsState"/>
    /// 定义状态等价性）。每当 <see cref="Current"/> 的字段变化时重新计算，设置页保存按钮仅跟踪此状态。
    /// </summary>
    public bool IsDirty => isDirty;

    /// <summary>维护操作只需比较路径，无需为读取单个值复制完整快照。</summary>
    public bool HasGamePathChanges => !string.Equals(current.GamePath, snapshot.GamePath, StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// 当 <see cref="Current"/> 设置对象上的单个字段发生变化时触发；
    /// 区别于 <see cref="INotifyPropertyChanged.PropertyChanged"/>，后者仅在编辑器级状态变化
    /// （如 <see cref="Current"/> 引用替换或 <see cref="IsDirty"/> 切换）时触发。
    /// </summary>
    public event PropertyChangedEventHandler? CurrentPropertyChanged;

    public LauncherSettings GetSnapshot() => current.DeepClone();

    public LauncherSettings GetSavedSnapshot() => snapshot.DeepClone();

    /// <summary>在没有需要保留的未保存编辑或预览时采纳刷新后的快照。</summary>
    public bool TryRefreshSnapshot(LauncherSettings settings)
    {
        if (HasSnapshot && isDirty)
        {
            return false;
        }

        ApplySnapshot(settings);
        return true;
    }

    public void ApplySnapshot(LauncherSettings settings)
    {
        snapshot = settings.DeepClone();
        var firstSnapshot = !HasSnapshot;
        HasSnapshot = true;
        ResetDraft();
        if (firstSnapshot)
        {
            OnPropertyChanged(nameof(HasSnapshot));
        }
    }

    public void Commit(Action<LauncherSettings> apply)
    {
        apply(current);
    }

    /// <summary>
    /// <see cref="ISavedSettingsObserver"/>：把落盘的归一化值收口成新的草稿与快照。
    /// 收口必须落在 UI 线程——<see cref="PropertyChanged"/> 直接驱动绑定与命令可用性（按钮在处理
    /// CanExecuteChanged 时会读 Button.Command），而落盘的续体在线程池线程上，就地收口会在绑定层
    /// 抛出 VerifyAccess。等待调度完成而非 Post，确保写入方返回时编辑器已经拿到落盘值。
    /// </summary>
    async Task ISavedSettingsObserver.OnSettingsPersistedAsync(
        LauncherSettings persisted,
        CancellationToken cancellationToken)
    {
        // 无 Avalonia 应用（纯单元测试）时没有可调度的 UI 线程，就地收口。
        if (Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            ApplySnapshot(persisted);
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() => ApplySnapshot(persisted));
    }

    public void Discard()
    {
        if (isDirty)
        {
            ResetDraft();
        }
    }

    private void ResetDraft()
    {
        current.PropertyChanged -= OnCurrentPropertyChanged;
        current = snapshot.DeepClone();
        current.PropertyChanged += OnCurrentPropertyChanged;
        ObserveRuntime(current.GameRuntime);
        isDirty = false;
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsDirty));
    }

    // 运行配置既能随草稿一起切换，也能在同一份草稿内整体替换。
    // 收到属性通知时旧引用已无法从 Current 取到，必须从实际订阅的实例解绑。
    private void ObserveRuntime(GameRuntimeSettings? runtime)
    {
        if (observedRuntime is not null)
        {
            observedRuntime.PropertyChanged -= OnCurrentPropertyChanged;
        }

        observedRuntime = runtime;
        if (observedRuntime is not null)
        {
            observedRuntime.PropertyChanged += OnCurrentPropertyChanged;
        }
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void OnCurrentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LauncherSettings.GameRuntime))
        {
            ObserveRuntime(current.GameRuntime);
        }

        CurrentPropertyChanged?.Invoke(this, e);
        var newIsDirty = !current.HasSameSettingsState(snapshot);
        if (isDirty != newIsDirty)
        {
            isDirty = newIsDirty;
            OnPropertyChanged(nameof(IsDirty));
        }
    }
}
