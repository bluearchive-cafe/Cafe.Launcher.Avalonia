using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>队列与显示状态只在 UI 线程变更。每次等待均绑定当前消息与独立的取消源。</summary>
internal sealed partial class SnackbarHostViewModel : IDisposable
{
    private readonly SnackbarService service;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Func<Action, Task> dispatch;
    private readonly Func<TimeSpan, CancellationToken, Task> delay;
    private readonly List<SnackbarMessage> pending = [];
    private readonly ObservableCollection<SnackbarMessage> visible = [];
    private CancellationTokenSource? timer;
    private bool reduceMotion = true;
    private bool disposed;

    public ReadOnlyObservableCollection<SnackbarMessage> ActiveSnackbars { get; }
    public SnackbarMessage? Current => visible.FirstOrDefault();
    internal bool IsCountdownSuspended { get; private set; }

    public SnackbarHostViewModel(SnackbarService service, ILauncherDiagnostics diagnostics,
        Func<Action, Task> dispatch, Func<TimeSpan, CancellationToken, Task> delay)
    {
        this.service = service;
        this.diagnostics = diagnostics;
        this.dispatch = dispatch;
        this.delay = delay;
        ActiveSnackbars = new(visible);
        service.MessageEnqueued += OnEnqueued;
        service.Withdrawn += OnWithdrawn;
    }

    public void ApplyMotionPreference(bool reduceMotion)
    {
        this.reduceMotion = reduceMotion;
        if (reduceMotion && Current is { IsExiting: true }) Advance();
    }

    private void OnEnqueued(SnackbarMessage message) => _ = dispatch(() => Enqueue(message));

    private void OnWithdrawn(string key) => _ = dispatch(() =>
    {
        if (disposed) return;
        pending.RemoveAll(m => m.Key == key);
        if (Current is { } current && current.Key == key) Exit(current);
    });

    private void Enqueue(SnackbarMessage message)
    {
        if (disposed) return;
        // 相同业务键的重复确认也应合并，避免重播动效或打断正在阅读的用户。
        if (!message.HasAction && visible.Concat(pending).Any(m => !m.IsExiting && !m.HasAction
            && m.Key == message.Key && m.Message == message.Message && m.Severity == message.Severity)) return;
        if (message.Key is { } key)
        {
            if (Current is { } current && current.Key == key)
            {
                pending.RemoveAll(m => m.Key == key);
                pending.Insert(0, message);
                Exit(current);
                return;
            }
            var index = pending.FindIndex(m => m.Key == key);
            if (index >= 0)
            {
                pending[index] = message;
                return;
            }
        }
        pending.Add(message);
        if (Current is null) Advance();
    }

    private void Advance()
    {
        StopTimer();
        visible.Clear();
        IsCountdownSuspended = false;
        if (disposed || pending.Count == 0) return;
        var next = pending[0];
        pending.RemoveAt(0);
        visible.Add(next);
        if (!next.HasAction && !IsCountdownSuspended) StartTimer(next, next.Duration);
    }

    internal void SetInteraction(SnackbarMessage message, bool interacting)
    {
        if (Current != message || message.IsExiting || message.HasAction || interacting == IsCountdownSuspended) return;
        IsCountdownSuspended = interacting;
        if (interacting) StopTimer();
        else StartTimer(message, message.Duration);
    }

    [RelayCommand]
    private void ExecuteAction(SnackbarMessage message)
    {
        if (message != Current || message.IsExiting || message.Action is null) return;
        Exit(message);
        try { message.Action.Invoke(); }
        catch (Exception exception)
        {
            _ = diagnostics.WarningAsync("Snackbar", $"Action failed: {exception.GetType().Name}", CancellationToken.None);
        }
    }

    [RelayCommand]
    internal void Dismiss(SnackbarMessage message)
    {
        if (disposed || message != Current || message.IsExiting) return;
        Exit(message);
        message.Action?.Dismissed?.Invoke();
    }

    private void Exit(SnackbarMessage message)
    {
        if (disposed || message != Current || message.IsExiting) return;
        if (reduceMotion) Advance();
        else
        {
            message.IsExiting = true;
            StartTimer(message, AnimationTimings.ExitAnimationDuration);
        }
    }

    private void StopTimer()
    {
        var previous = timer;
        timer = null;
        previous?.Cancel();
        previous?.Dispose();
    }

    private void StartTimer(SnackbarMessage message, TimeSpan duration)
    {
        StopTimer();
        timer = new();
        _ = WaitAsync(message, duration, timer.Token);
    }

    private async Task WaitAsync(SnackbarMessage message, TimeSpan duration, CancellationToken token)
    {
        try
        {
            await delay(duration, token);
            await dispatch(() =>
            {
                if (disposed || token.IsCancellationRequested || message != Current) return;
                if (message.IsExiting) Advance();
                else Dismiss(message);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        disposed = true;
        service.MessageEnqueued -= OnEnqueued;
        service.Withdrawn -= OnWithdrawn;
        StopTimer();
        pending.Clear();
        visible.Clear();
    }
}
