using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Features.GameOperations;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 负责将关键启动器快照、补充远端快照、设置快照及实时外观预览应用到壳层呈现族。
/// </summary>
internal sealed class ShellSnapshotApplier
{
    private readonly ILauncherStatusSnapshotService launcherStatusSnapshotService;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly ShellViewModel shell;
    private readonly BackgroundViewModel background;
    private readonly RemoteContentViewModel remoteContent;
    private readonly DialogsViewModel dialogs;
    private readonly GameOperationsViewModel operations;
    private readonly SettingsViewModel settings;
    private readonly ResourcePanelViewModel resourcePanel;
    private readonly ShellSessionState sessionState;
    private readonly ShellMotionController motionController;

    public ShellSnapshotApplier(
        ILauncherStatusSnapshotService launcherStatusSnapshotService,
        ILauncherDiagnostics diagnostics,
        ShellPresentationFamily family,
        ShellSessionState sessionState,
        ShellMotionController motionController)
    {
        this.launcherStatusSnapshotService = launcherStatusSnapshotService;
        this.diagnostics = diagnostics;
        shell = family.Shell;
        background = family.Background;
        remoteContent = family.RemoteContent;
        dialogs = family.Dialogs;
        operations = family.Operations;
        settings = family.Settings;
        resourcePanel = family.ResourcePanel;
        this.sessionState = sessionState;
        this.motionController = motionController;
    }

    /// <summary>在补充远端内容加载完成前，先应用关键启动器快照状态。</summary>
    public async Task ApplyEssentialSnapshotAsync(
        LauncherStatusSnapshot snapshot,
        LauncherSettings preloadedSettings,
        CancellationToken refreshToken)
    {
        ApplySettingsSnapshot(snapshot.Settings);
        if (!string.Equals(snapshot.Settings.Language, preloadedSettings.Language, StringComparison.Ordinal))
        {
            sessionState.ApplyLanguage(snapshot.Settings.Language);
        }

        if (!settings.IsSettingsDirty)
        {
            var draftAtBackgroundLoad = settings.Editor.Current;
            if (!string.Equals(snapshot.Settings.ThemeMode, preloadedSettings.ThemeMode, StringComparison.Ordinal))
            {
                settings.Appearance.ApplyTheme(snapshot.Settings.ThemeMode);
            }

            // 远程壁纸依赖 base/config（补充阶段），关键阶段不提前落入失败回退；自带/自定义背景立即可用。
            if (!string.Equals(snapshot.Settings.BackgroundSource, BackgroundSources.Remote, StringComparison.Ordinal))
            {
                await background.UpdateBackgroundImageAsync(snapshot.Settings, snapshot, refreshToken);
            }

            // 若背景加载期间发生了新编辑或已完成保存，则以当前编辑状态的外观为准。
            if (!settings.IsSettingsDirty && ReferenceEquals(draftAtBackgroundLoad, settings.Editor.Current))
            {
                settings.Appearance.ApplyThemeColor(
                    snapshot.Settings.ThemeColorMode,
                    ColorUtils.ParseColorOrDefault(snapshot.Settings.CustomThemeColor));
            }
        }
        else if (!background.HasAppliedSelection
            && settings.PendingAppearancePreview.IsCompleted
            && !string.Equals(settings.Editor.Current.BackgroundSource, BackgroundSources.Remote, StringComparison.Ordinal))
        {
            // 首次等待远端期间可能已经编辑了非外观字段。只补上缺失的背景，不打断已显示或在途的预览。
            await background.UpdateBackgroundImageAsync(settings.Editor.GetSnapshot(), snapshot, refreshToken);
        }

        refreshToken.ThrowIfCancellationRequested();
        shell.ApplySnapshot(snapshot);
        operations.ApplySnapshot(snapshot);
    }

    /// <summary>在壳层已可交互后，加载并应用非关键的补充远端内容。</summary>
    public async Task LoadSupplementalAsync(CancellationToken cancellationToken, CancellationToken lifetimeToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetimeToken);
        var token = linkedCts.Token;
        var snapshotToComplete = sessionState.CurrentSnapshot;
        try
        {
            var snapshot = snapshotToComplete;
            if (snapshot is null || token.IsCancellationRequested)
            {
                return;
            }

            await launcherStatusSnapshotService.LoadSupplementalRemoteAsync(snapshot, token);
            token.ThrowIfCancellationRequested();

            if (string.Equals(snapshot.Settings.BackgroundSource, BackgroundSources.Remote, StringComparison.Ordinal)
                && !settings.IsSettingsDirty)
            {
                await background.UpdateBackgroundImageAsync(snapshot.Settings, snapshot, token);
            }

            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(sessionState.CurrentSnapshot, snapshot) || token.IsCancellationRequested)
            {
                return;
            }

            remoteContent.Apply(snapshot.Remote, snapshot.Settings, token);
            remoteContent.SetLoadError(snapshot.RuntimeState == LauncherRuntimeState.RemoteUnavailable);
            await dialogs.ShowNoticeDialogIfNeededAsync(snapshot.Remote.BaseConfig, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // 新一轮刷新或停机取消了补充展示读取。
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested && ReferenceEquals(sessionState.CurrentSnapshot, snapshotToComplete))
                remoteContent.SetLoadError(true);
            await diagnostics.WarningAsync(
                "LauncherCore",
                $"Supplemental remote state apply failed: {Services.ErrorDiagnostics.Describe(exception)}",
                CancellationToken.None);
        }
        finally
        {
            // 旧一轮被取消的补充加载不能把新一轮仍在加载的远端卡片提前置为完成。
            if (!sessionState.IsDisposed && ReferenceEquals(sessionState.CurrentSnapshot, snapshotToComplete))
            {
                remoteContent.EndLoading();
            }
        }
    }

    /// <summary>将设置快照同步到设置页、资源面板及动效控制器。</summary>
    public void ApplySettingsSnapshot(LauncherSettings savedSettings)
    {
        // 远端结果可能携带临时默认值。首次编辑基底只能由可靠的本地读取或已提交的写入提供。
        if (settings.Editor.HasSnapshot)
        {
            settings.ApplyLauncherSettings(savedSettings);
        }

        resourcePanel.ApplySettings(savedSettings);
        motionController.Apply(savedSettings);
    }

    /// <summary>将编辑中的外观预览应用到主题与背景呈现层。</summary>
    public async Task PreviewAppearanceAsync(
        LauncherSettings previewSettings,
        AppearancePreview preview,
        CancellationToken cancellationToken)
    {
        if (preview.ApplyTheme)
        {
            settings.Appearance.ApplyFrom(previewSettings);
        }

        if (preview.ApplyBackground)
        {
            background.ApplyBackgroundPresentation(previewSettings);
        }

        if (preview.ReloadBackground || !background.IsCurrentBackgroundSelection(previewSettings))
        {
            await background.UpdateBackgroundImageAsync(
                previewSettings,
                sessionState.CurrentSnapshot,
                cancellationToken);
        }
    }
}
