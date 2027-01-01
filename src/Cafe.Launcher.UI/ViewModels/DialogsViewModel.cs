using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Features.Diagnostics;
using Cafe.Launcher.UI.Features.SetupWizard;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class DialogsViewModel : ObservableObject, IModalContentViewModel, ILanguageAwarePresentation, IDisposable
{
    private readonly LocalizationService localizer;
    private readonly NoticeStateService noticeStateService;
    private readonly Func<Action, Task> invokeOnUiAsync;
    private readonly ILauncherDiagnostics diagnostics;
    private bool closeOnNoticeDismiss;

    /// <summary>
    /// 确认对话框家族：可见性、文案与「隐藏 → 顺序调用订阅者 → 记录失败」的
    /// 确认契约由 <see cref="ConfirmationDialogViewModel"/> 单点实现，这里只
    /// 聚合实例；新增一个确认对话框 = 一个字段加一段 AXAML。
    /// </summary>
    public ConfirmationDialogViewModel StopConfirm { get; }

    public ConfirmationDialogViewModel DownloadRunningCloseConfirm { get; }

    public CloseBehaviorPromptViewModel CloseBehaviorPrompt { get; }

    public ConfirmationDialogViewModel RepairConfirm { get; }

    public ConfirmationDialogViewModel TerminateGameConfirm { get; }

    public ConfirmationDialogViewModel ResourcePanelSourceConfirm { get; }

    public ConfirmationDialogViewModel SettingsResetConfirm { get; }

    public ConfirmationDialogViewModel SetupWizardExitConfirm { get; }

    public SponsorDialogViewModel Sponsor { get; }

    [RelayCommand]
    private void ShowSponsorDialog() => Sponsor.ShowManual();

    /// <summary>根据当前协议同意状态显示对应的向导退出确认对话框。</summary>
    [RelayCommand]
    private void ShowSetupWizardExitConfirm()
    {
        SetupWizardExitConfirm.Show(ResolveSetupWizardExitMessage());
    }

    private string ResolveSetupWizardExitMessage()
    {
        var key = SetupWizard.IsAgreementAccepted && !SetupWizard.IsConsentUpdateMode
            ? LocalizationKeys.SetupWizardExitMessage
            : LocalizationKeys.SetupWizardConsentExitMessage;
        return localizer.T(key);
    }

    // ── 首次启动向导 ─────────────────────────────────────────────────────

    public SetupWizardViewModel SetupWizard { get; }

    [ObservableProperty]
    private bool isSetupWizardVisible;

    public IReadOnlyList<LanguageOption> LanguageOptions { get; }

    /// <summary>向导显示前的落色机会；首启与协议复核都不执行完整初始化。</summary>
    public event Action? SetupWizardOpening;

    public void ShowSetupWizard()
    {
        // UI 线程上不能阻塞等待日志写入；diagnostics.MessageAsync 内部处理写入，丢弃 Task 是安全的。
        _ = diagnostics.MessageAsync("SetupWizardShow", "Setup wizard visibility requested.");
        SetupWizardOpening?.Invoke();
        IsSetupWizardVisible = true;
    }

    // ── 更新 ──────────────────────────────────────────────────────────

    /// <summary>更新横幅与形态判定；检查结果的转译留给 <c>LauncherUpdatePresenter</c>。</summary>
    public LauncherUpdateDialogViewModel LauncherUpdate { get; }
    public ErrorDetailsDialogViewModel ErrorDetails { get; } = new();

    // ── 公告 ──────────────────────────────────────────────────────────

    [ObservableProperty]
    private bool isNoticeDialogVisible;

    [ObservableProperty]
    private string noticeDialogContent = "";

    [ObservableProperty]
    private string noticeDialogConfirmText = "";

    public event Action? CloseRequested;

    /// <summary>创建应用对话框集合及其各确认子对话框。</summary>
    public DialogsViewModel(
        LauncherProductProfile productProfile,
        LocalizationService localizer,
        NoticeStateService noticeStateService,
        SetupWizardViewModel setupWizard,
        ILauncherDiagnostics diagnostics,
        ISponsorPromptStateService? sponsorPromptStateService = null)
        : this(
            productProfile,
            localizer,
            noticeStateService,
            setupWizard,
            diagnostics,
            async action => await Dispatcher.UIThread.InvokeAsync(action),
            sponsorPromptStateService)
    {
    }

    /// <summary>创建对话框集合，并允许注入 UI 调度委托以支持确定性测试。</summary>
    internal DialogsViewModel(
        LauncherProductProfile productProfile,
        LocalizationService localizer,
        NoticeStateService noticeStateService,
        SetupWizardViewModel setupWizard,
        ILauncherDiagnostics diagnostics,
        Func<Action, Task> invokeOnUiAsync,
        ISponsorPromptStateService? sponsorPromptStateService = null,
        Func<DateTimeOffset>? getUtcNow = null)
    {
        this.localizer = localizer;
        this.noticeStateService = noticeStateService;
        this.invokeOnUiAsync = invokeOnUiAsync;
        this.diagnostics = diagnostics;
        LanguageOptions = LocalizationService.GetLanguageOptions(localizer);
        SetupWizard = setupWizard;
        LauncherUpdate = new LauncherUpdateDialogViewModel(productProfile, localizer);
        Sponsor = new SponsorDialogViewModel(
            productProfile,
            sponsorPromptStateService ?? SponsorDialogViewModel.NullSponsorPromptStateService.Instance,
            diagnostics,
            invokeOnUiAsync,
            getUtcNow);
        StopConfirm = new ConfirmationDialogViewModel(diagnostics, "Stop");
        DownloadRunningCloseConfirm = new ConfirmationDialogViewModel(diagnostics, "CloseWhileDownloading");
        CloseBehaviorPrompt = new CloseBehaviorPromptViewModel(diagnostics);
        RepairConfirm = new ConfirmationDialogViewModel(diagnostics, "Repair");
        TerminateGameConfirm = new ConfirmationDialogViewModel(diagnostics, "TerminateGame");
        ResourcePanelSourceConfirm = new ConfirmationDialogViewModel(diagnostics, "ResourceSourceSwitch");
        SettingsResetConfirm = new ConfirmationDialogViewModel(diagnostics, "SettingsReset");
        SetupWizardExitConfirm = new ConfirmationDialogViewModel(diagnostics, "SetupWizardExit");
        SetupWizardExitConfirm.Confirmed += () => SetupWizard.SkipCommand.ExecuteAsync(null);
    }

    public void RefreshLocalizedText()
    {
        LanguageOptions.First(option => option.Code == LauncherLanguages.Auto).DisplayName = localizer.T(LocalizationKeys.LanguageAuto);
        if (StopConfirm.IsVisible)
        {
            StopConfirm.Message = localizer.T(LocalizationKeys.StopDownloadMessage);
        }

        if (DownloadRunningCloseConfirm.IsVisible)
        {
            DownloadRunningCloseConfirm.Message = localizer.T(LocalizationKeys.CloseDownloadMessage);
        }

        if (SetupWizardExitConfirm.IsVisible)
        {
            SetupWizardExitConfirm.Message = ResolveSetupWizardExitMessage();
        }

        LauncherUpdate.RefreshLocalizedText();
        SetupWizard.RefreshLocalizedText();
    }

    /// <summary>使用本地化的停止下载文案显示停止确认对话框。</summary>
    public void ShowStopConfirm()
    {
        StopConfirm.Show(localizer.T(LocalizationKeys.StopDownloadMessage));
    }

    /// <summary>使用本地化的下载中关闭提示文案显示确认对话框。</summary>
    public void ShowDownloadRunningCloseConfirm()
    {
        DownloadRunningCloseConfirm.Show(localizer.T(LocalizationKeys.CloseDownloadMessage));
    }

    /// <summary>显示首次关闭窗口时的关闭行为选择对话框。</summary>
    public void ShowCloseBehaviorPrompt(string initialBehavior)
    {
        CloseBehaviorPrompt.Show(initialBehavior);
    }

    /// <summary>窗口会话结束时取消更新对话框仍在加载的说明。</summary>
    public void Dispose() => LauncherUpdate.Dispose();

    [RelayCommand]
    private void DismissNotice()
    {
        IsNoticeDialogVisible = false;
        if (closeOnNoticeDismiss)
        {
            CloseRequested?.Invoke();
        }
    }

    public async Task ShowNoticeDialogIfNeededAsync(BaseConfigResponse? baseConfig, CancellationToken cancellationToken)
    {
        if (baseConfig?.NoticePopOpen != true
            || string.IsNullOrWhiteSpace(baseConfig.NoticeContent))
        {
            return;
        }

        try
        {
            var noticeHash = ComputeNoticeHash(baseConfig.NoticeContent);
            var shownNotices = await noticeStateService.ReadShownNoticesAsync(cancellationToken);
            if (shownNotices.Contains(noticeHash))
            {
                return;
            }

            await invokeOnUiAsync(() =>
            {
                NoticeDialogContent = baseConfig.NoticeContent;
                NoticeDialogConfirmText = baseConfig.ExitLauncherOpen
                    ? localizer.T(LocalizationKeys.NoticeExit)
                    : localizer.T(LocalizationKeys.NoticeConfirm);
                closeOnNoticeDismiss = baseConfig.ExitLauncherOpen;
                IsNoticeDialogVisible = true;
            });
            await noticeStateService.SaveShownNoticeAsync(noticeHash, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // 操作已取消，无需处理。
        }
        catch (Exception ex)
        {
            await diagnostics.WarningAsync("NoticeDialogLoadFailed", ErrorDiagnostics.Describe(ex), CancellationToken.None);
        }
    }

    private static string ComputeNoticeHash(string input)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes)[..16];
    }
}
