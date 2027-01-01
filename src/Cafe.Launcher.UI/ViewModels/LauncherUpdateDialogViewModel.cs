using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Update;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>
/// 启动器更新横幅：呈现远端可见版本、声明本机能否应用内更新，并承载
/// 「下载 → 校验完成 → 待重启」三段状态机与发布说明的延迟加载。
/// 更新检查与文件信任判定不在其中——检查结果由 <c>LauncherUpdatePresenter</c>
/// 转译后调用 <see cref="Show"/>。
/// </summary>
internal sealed partial class LauncherUpdateDialogViewModel
    : ObservableObject, IModalContentViewModel, ILanguageAwarePresentation, IDisposable
{
    private readonly LauncherProductProfile productProfile;
    private readonly LocalizationService localizer;
    private readonly LatestRefresh releaseNotesRefresh = new();

    public LauncherUpdateDialogViewModel(
        LauncherProductProfile productProfile,
        LocalizationService localizer)
    {
        this.productProfile = productProfile;
        this.localizer = localizer;
    }

    [ObservableProperty]
    private bool isVisible;

    [ObservableProperty]
    private string version = "";

    [ObservableProperty]
    private string summaryText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReleaseNotes))]
    private string releaseNotes = "";

    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);

    [ObservableProperty]
    private bool isReleaseNotesLoading;

    [ObservableProperty]
    private bool hasReleaseNotesFailed;

    partial void OnIsVisibleChanged(bool value)
    {
        if (!value) releaseNotesRefresh.Cancel();
    }

    /// <summary>当前推送版本的发布资产列表，供应用内自更新流程使用。</summary>
    private IReadOnlyList<ReleaseFile> files = [];

    /// <summary>当前宿主是否支持在应用内下载并应用更新。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryActionText))]
    private bool supportsInAppApply;

    /// <summary>
    /// 对话框改为引导至版本发布页而非应用内更新的原因；当可直接应用内更新，或已尝试更新但失败时
    /// 为 <see langword="null"/>（失败会通过 Toast 提示，不属于能力缺失）。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInAppUnavailable), nameof(InAppUnavailableNoticeText))]
    private LauncherUpdateInAppAvailability? unavailableReason;

    /// <summary>对话框是否在下载开始前向用户说明了无法应用内更新的能力判定原因。</summary>
    public bool IsInAppUnavailable => UnavailableReason is not null;

    /// <summary>
    /// 说明主操作退化为 <see cref="LocalizationKeys.LauncherUpdateOpenReleasePage"/> 的具体原因，
    /// 对应能力判定给出的平台、当前安装形态或发布包校验问题。
    /// </summary>
    public string InAppUnavailableNoticeText => UnavailableReason switch
    {
        LauncherUpdateInAppAvailability.PlatformUnsupported =>
            localizer.T(LocalizationKeys.LauncherUpdateInAppUnavailablePlatform),
        LauncherUpdateInAppAvailability.HelperMissing =>
            localizer.T(LocalizationKeys.LauncherUpdateInAppUnavailableHelper),
        LauncherUpdateInAppAvailability.PackageUnverifiable =>
            localizer.T(LocalizationKeys.LauncherUpdateInAppUnavailablePackage),
        _ => ""
    };

    /// <summary>应用内下载、校验或待重启流程当前是否接管了对话框。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm), nameof(PrimaryActionText))]
    private bool isApplying;

    /// <summary>当前是否正在下载更新包。</summary>
    [ObservableProperty]
    private bool isDownloading;

    /// <summary>更新包是否已校验完成并可启动辅助更新程序重启应用。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm), nameof(PrimaryActionText))]
    private bool isReadyToRestart;

    /// <summary>传输完成百分比（0–100）。</summary>
    [ObservableProperty]
    private double progress;

    /// <summary>下载更新包时的可读传输速率文案。</summary>
    [ObservableProperty]
    private string downloadSpeedText = "";

    private LocalizationKeys? statusKey;

    /// <summary>应用内更新流程进行期间显示的本地化状态文案。</summary>
    public string StatusText => statusKey is { } key ? localizer.T(key) : "";

    /// <summary>
    /// 对话框主操作按钮的文案：更新包校验通过后显示重启应用，支持应用内更新时显示下载，
    /// 否则显示在浏览器中打开发布页。
    /// </summary>
    public string PrimaryActionText =>
        IsReadyToRestart ? localizer.T(LocalizationKeys.LauncherUpdateRestart)
        : SupportsInAppApply ? localizer.T(LocalizationKeys.LauncherUpdateDownload)
        : localizer.T(LocalizationKeys.LauncherUpdateOpenReleasePage);

    /// <summary>对话框的主操作当前是否可执行。</summary>
    public bool CanConfirm => IsReadyToRestart || !IsApplying;

    /// <summary>用户请求打开发布页而非执行应用内更新时触发。</summary>
    public event Action<string>? OpenReleasePageRequested;

    /// <summary>用户确认开始应用内更新下载时触发。</summary>
    public event Action<string, IReadOnlyList<ReleaseFile>>? SelfUpdateStartRequested;

    /// <summary>用户确认重启以应用已校验的更新时触发。</summary>
    public event Action? ApplyRequested;

    /// <summary>用户取消正在进行的应用内更新时触发。</summary>
    public event Action? CancelRequested;

    /// <summary>
    /// 展示推送的新版本，并根据应用内更新能力判定结果设置主操作。
    /// </summary>
    /// <param name="version">推送的发布版本号。</param>
    /// <param name="files">供应用内更新流程使用的发布资产列表。</param>
    /// <param name="availability">当前安装环境能否应用内更新，或不可用的具体原因。</param>
    /// <param name="releaseNotes">对话框中展示的发布说明正文。</param>
    public void Show(
        string version,
        IReadOnlyList<ReleaseFile> files,
        LauncherUpdateInAppAvailability availability,
        string releaseNotes = "")
    {
        releaseNotesRefresh.Cancel();
        Version = version;
        SummaryText = localizer.F(LocalizationKeys.LauncherUpdateAvailableMessage, version);
        ReleaseNotes = string.IsNullOrWhiteSpace(releaseNotes) ? "" : releaseNotes;
        IsReleaseNotesLoading = false;
        HasReleaseNotesFailed = !HasReleaseNotes;
        this.files = files ?? [];

        SupportsInAppApply = availability == LauncherUpdateInAppAvailability.Available;
        UnavailableReason =
            availability == LauncherUpdateInAppAvailability.Available ? null : availability;
        ResetApply();
        IsVisible = true;
    }

    /// <summary>横幅先呈现版本和动作，再加载缺失的正文；关闭或切换版本使旧结果失效。</summary>
    public Task LoadReleaseNotesAsync(ILauncherUpdateService service)
    {
        if (HasReleaseNotes || !IsVisible) return Task.CompletedTask;

        var requestedVersion = Version;
        IsReleaseNotesLoading = true;
        HasReleaseNotesFailed = false;
        releaseNotesRefresh.Run(null, async token =>
        {
            try
            {
                // 调用方在 UI 线程发起；不脱离开 awaiter 上下文，结果直接落在同一线程。
                var notes = await service.LoadReleaseNotesAsync(requestedVersion, token);
                if (token.IsCancellationRequested) return;
                ReleaseNotes = string.IsNullOrWhiteSpace(notes) ? "" : notes;
                IsReleaseNotesLoading = false;
                HasReleaseNotesFailed = !HasReleaseNotes;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 关闭或替换对话框触发的取消不算加载失败。
            }
            catch (Exception)
            {
                // 发布说明有独立的恢复入口，不应让已成功的版本检查也显示为失败。
                if (token.IsCancellationRequested) return;
                IsReleaseNotesLoading = false;
                HasReleaseNotesFailed = true;
            }
        });
        return releaseNotesRefresh.Pending;
    }

    [RelayCommand]
    private void OpenReleasePage() =>
        OpenReleasePageRequested?.Invoke(productProfile.GitHubReleasesPageUrl);

    /// <inheritdoc cref="ILanguageAwarePresentation.RefreshLocalizedText"/>
    public void RefreshLocalizedText()
    {
        if (!IsVisible) return;

        SummaryText = localizer.F(LocalizationKeys.LauncherUpdateAvailableMessage, Version);
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PrimaryActionText));
        OnPropertyChanged(nameof(InAppUnavailableNoticeText));
    }

    /// <summary>窗口会话结束时取消仍在加载的更新说明。</summary>
    public void Dispose() => releaseNotesRefresh.Cancel();

    /// <summary>将对话框切换至应用内下载状态。</summary>
    public void BeginApply()
    {
        ApplyError = null;
        IsApplying = true;
        IsDownloading = true;
        IsReadyToRestart = false;
        Progress = 0;
        DownloadSpeedText = "";
        statusKey = LocalizationKeys.LauncherUpdateDownloading;
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>上报传输进度（完成比例范围为 [0, 1]）与每秒字节数。</summary>
    public void ReportProgress(double fraction, long bytesPerSecond = 0)
    {
        Progress = Math.Clamp(fraction, 0d, 1d) * 100d;
        DownloadSpeedText = bytesPerSecond > 0
            ? $"{FileSizeFormatter.Format(bytesPerSecond)}/s"
            : "";
    }

    /// <summary>标记已校验的更新准备就绪，重启后即可应用。</summary>
    public void MarkReady(bool opensPackageManagerTerminal = false)
    {
        IsDownloading = false;
        IsReadyToRestart = true;
        Progress = 100;
        DownloadSpeedText = "";
        statusKey = opensPackageManagerTerminal
            ? LocalizationKeys.LauncherUpdateReadyForPackageManager
            : LocalizationKeys.LauncherUpdateReadyToRestart;
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>从失败的应用内更新中退出，并改为提供发布页作为恢复入口。</summary>
    public void MarkFailed(string? error = null)
    {
        ResetApply();
        ApplyError = error ?? localizer.T(LocalizationKeys.LauncherUpdateDownloadFailed);
        SupportsInAppApply = false;
        // 失败恢复不是能力判定：说明由页内错误承担，对话框不能改口归因给平台或安装。
        UnavailableReason = null;
    }

    [ObservableProperty] private string? applyError;

    /// <summary>清除应用内更新状态，使对话框恢复初始形态。</summary>
    public void ResetApply()
    {
        ApplyError = null;
        IsApplying = false;
        IsDownloading = false;
        IsReadyToRestart = false;
        Progress = 0;
        DownloadSpeedText = "";
        statusKey = null;
        OnPropertyChanged(nameof(StatusText));
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsApplying && !IsReadyToRestart)
        {
            CancelRequested?.Invoke();
        }

        IsVisible = false;
        // MotionVisibility 在退场动画期间会保持界面可见；保留当前展示内容直至淡出完成，下次 Show 再替换。
        ResetApply();
    }

    [RelayCommand]
    private void Confirm()
    {
        if (IsReadyToRestart)
        {
            ApplyRequested?.Invoke();
            return;
        }

        if (SupportsInAppApply)
        {
            SelfUpdateStartRequested?.Invoke(Version, files);
            return;
        }

        // 本机不支持应用内更新：跳转版本发布页，由用户手动获取安装包。
        IsVisible = false;
        OpenReleasePageRequested?.Invoke(productProfile.GitHubReleasesPageUrl);
    }
}
