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
/// The settings state: the draft the user edits (<see cref="Current"/>) and the last saved
/// snapshot it is compared against. In-memory and I/O-free on purpose — every production write
/// to the saved settings goes through <see cref="ISavedSettingsWriter"/>, which persists and then
/// applies the persisted value back here so the draft never disagrees with disk.
/// </summary>
internal sealed class SettingsEditor : INotifyPropertyChanged, ISavedSettingsObserver
{
    private LauncherSettings current;
    private LauncherSettings snapshot;
    private GameRuntimeSettings? observedRuntime;
    private bool isDirty;

    /// <summary>
    /// Creates the editor over the default settings for a fresh draft. <paramref name="buildIdentity"/>
    /// only decides the default update channel (pre-release builds default to Beta); the composition
    /// root injects it, and a draft is replaced by the saved snapshot as soon as settings load.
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
    /// Whether <see cref="Current"/> differs from the last saved snapshot — the state identity
    /// defined by <see cref="LauncherSettings.HasSameSettingsState"/>. Recomputed whenever a field
    /// on <see cref="Current"/> changes; the settings page's save button tracks nothing else.
    /// </summary>
    public bool IsDirty => isDirty;

    /// <summary>维护操作只需比较路径，无需为读取单个值复制完整快照。</summary>
    public bool HasGamePathChanges => !string.Equals(current.GamePath, snapshot.GamePath, StringComparison.Ordinal);

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Fires for per-field changes on the <see cref="Current"/> settings object.
    /// Distinct from <see cref="INotifyPropertyChanged.PropertyChanged"/>, which fires
    /// for editor-level state changes (<see cref="Current"/> reference replacement,
    /// <see cref="IsDirty"/> transitions).
    /// </summary>
    public event PropertyChangedEventHandler? CurrentPropertyChanged;

    public LauncherSettings GetSnapshot() => current.DeepClone();

    public LauncherSettings GetSavedSnapshot() => snapshot.DeepClone();

    /// <summary>Adopts a refreshed snapshot when there is no edit or preview to preserve.</summary>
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
    /// 抛出 VerifyAccess。等待调度完成而非 Post：ADR-024 要求写入方返回时编辑器已经拿掉落盘值。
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
