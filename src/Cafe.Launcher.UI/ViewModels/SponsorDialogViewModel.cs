using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 赞助弹窗状态模型：区分「从关于页手动打开」与「游戏会话结束后低频自动弹出」两种形态，
/// 并负责按 <see cref="SponsorPromptPolicy"/> 判定自动弹出与持久化静默/冷却状态。
/// </summary>
internal sealed partial class SponsorDialogViewModel : ObservableObject
{
    private const string LogTitle = "SponsorDialog";

    private readonly LauncherProductProfile productProfile;
    private readonly ISponsorPromptStateService stateService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly Func<DateTimeOffset> getUtcNow;
    private readonly Func<Action, Task> invokeOnUiAsync;
    private int autoPromptInFlight;

    public SponsorDialogViewModel(
        LauncherProductProfile productProfile,
        ISponsorPromptStateService stateService,
        ILauncherDiagnostics diagnostics,
        Func<Action, Task>? invokeOnUiAsync = null,
        Func<DateTimeOffset>? getUtcNow = null)
    {
        ArgumentNullException.ThrowIfNull(productProfile);
        ArgumentNullException.ThrowIfNull(stateService);
        ArgumentNullException.ThrowIfNull(diagnostics);

        this.productProfile = productProfile;
        this.stateService = stateService;
        this.diagnostics = diagnostics;
        this.invokeOnUiAsync = invokeOnUiAsync ?? (async action => await Dispatcher.UIThread.InvokeAsync(action));
        this.getUtcNow = getUtcNow ?? (() => DateTimeOffset.UtcNow);
    }

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private bool isAutoPrompt;

    /// <summary>用户点击「前往赞助」后请求打开赞助页外部链接。</summary>
    public event Action<string>? OpenSponsorPageRequested;

    /// <summary>由用户主动点击关于页入口打开赞助弹窗。</summary>
    public void ShowManual()
    {
        IsAutoPrompt = false;
        IsVisible = true;
    }

    /// <summary>
    /// 在一次游戏会话结束后尝试按策略自动弹出赞助弹窗。
    /// 仅当 <paramref name="canShowOnUiThread"/> 在 UI 线程上返回 <see langword="true"/>
    /// （主窗口前台可见且处于空闲无其他模态状态）且满足 <see cref="SponsorPromptPolicy"/> 时才展示。
    /// </summary>
    public async Task<bool> TryAutoPromptAsync(
        ActivityData activity,
        Func<bool> canShowOnUiThread,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(canShowOnUiThread);

        if (Interlocked.Exchange(ref autoPromptInFlight, 1) != 0)
        {
            return false;
        }

        try
        {
            var state = await stateService.ReadAsync(cancellationToken).ConfigureAwait(false);
            var nowUtc = getUtcNow();
            if (!SponsorPromptPolicy.ShouldAutoPrompt(activity, state, nowUtc))
            {
                return false;
            }

            var shown = false;
            await invokeOnUiAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsVisible || !canShowOnUiThread())
                {
                    return;
                }

                IsAutoPrompt = true;
                IsVisible = true;
                shown = true;
            }).ConfigureAwait(false);

            if (!shown)
            {
                return false;
            }

            await stateService.RecordAutoPromptShownAsync(nowUtc, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync(LogTitle, Services.ErrorDiagnostics.Describe(exception), CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        finally
        {
            Volatile.Write(ref autoPromptInFlight, 0);
        }
    }

    [RelayCommand]
    private async Task OpenSponsorPageAsync()
    {
        IsVisible = false;
        if (!string.IsNullOrWhiteSpace(productProfile.SponsorUrl))
        {
            OpenSponsorPageRequested?.Invoke(productProfile.SponsorUrl);
        }

        try
        {
            await stateService.MarkDismissedPermanentlyAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync(LogTitle, Services.ErrorDiagnostics.Describe(exception), CancellationToken.None).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private void Close() => IsVisible = false;

    [RelayCommand]
    private async Task DismissPermanentlyAsync()
    {
        IsVisible = false;
        try
        {
            await stateService.MarkDismissedPermanentlyAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await diagnostics.WarningAsync(LogTitle, Services.ErrorDiagnostics.Describe(exception), CancellationToken.None).ConfigureAwait(false);
        }
    }

    internal sealed class NullSponsorPromptStateService : ISponsorPromptStateService
    {
        public static NullSponsorPromptStateService Instance { get; } = new();

        public Task<SponsorPromptState> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(SponsorPromptState.Empty);

        public Task RecordAutoPromptShownAsync(DateTimeOffset shownAtUtc, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task MarkDismissedPermanentlyAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
