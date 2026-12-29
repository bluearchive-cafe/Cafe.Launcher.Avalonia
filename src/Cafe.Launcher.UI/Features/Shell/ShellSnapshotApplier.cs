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
/// Applies essential and supplemental launcher snapshots, settings snapshots,
/// and live appearance previews across the shell presentation family.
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
    private readonly Action<LauncherSettings> applyMotionSettings;
    private readonly Action<string> applyLanguage;
    private readonly Func<LauncherStatusSnapshot?> getCurrentSnapshot;
    private readonly Func<bool> isDisposed;

    public ShellSnapshotApplier(
        ILauncherStatusSnapshotService launcherStatusSnapshotService,
        ILauncherDiagnostics diagnostics,
        ShellPresentationFamily family,
        Action<LauncherSettings> applyMotionSettings,
        Action<string> applyLanguage,
        Func<LauncherStatusSnapshot?> getCurrentSnapshot,
        Func<bool> isDisposed)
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
        this.applyMotionSettings = applyMotionSettings;
        this.applyLanguage = applyLanguage;
        this.getCurrentSnapshot = getCurrentSnapshot;
        this.isDisposed = isDisposed;
    }

    /// <summary>Applies the essential snapshot state before supplemental remote content finishes loading.</summary>
    public async Task ApplyEssentialSnapshotAsync(
        LauncherStatusSnapshot snapshot,
        LauncherSettings preloadedSettings,
        CancellationToken refreshToken)
    {
        ApplySettingsSnapshot(snapshot.Settings);
        if (!string.Equals(snapshot.Settings.Language, preloadedSettings.Language, StringComparison.Ordinal))
        {
            applyLanguage(snapshot.Settings.Language);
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

            // A new edit or a completed save during the background load owns the current appearance.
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

    /// <summary>Loads non-critical remote content after the shell has already become interactive.</summary>
    public async Task LoadSupplementalAsync(CancellationToken cancellationToken, CancellationToken lifetimeToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetimeToken);
        var token = linkedCts.Token;
        var snapshotToComplete = getCurrentSnapshot();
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
            if (!ReferenceEquals(getCurrentSnapshot(), snapshot) || token.IsCancellationRequested)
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
            await diagnostics.WarningAsync(
                "LauncherCore",
                $"Supplemental remote state apply failed: {exception.Message}",
                CancellationToken.None);
        }
        finally
        {
            // 旧一轮被取消的补充加载不能把新一轮仍在加载的远端卡片提前置为完成。
            if (!isDisposed() && ReferenceEquals(getCurrentSnapshot(), snapshotToComplete))
            {
                remoteContent.EndLoading();
            }
        }
    }

    /// <summary>Propagates a settings snapshot to settings, resource panel, and motion state.</summary>
    public void ApplySettingsSnapshot(LauncherSettings savedSettings)
    {
        // 远端结果可能携带临时默认值。首次编辑基底只能由可靠的本地读取或已提交的写入提供。
        if (settings.Editor.HasSnapshot)
        {
            settings.ApplyLauncherSettings(savedSettings);
        }

        resourcePanel.ApplySettings(savedSettings);
        applyMotionSettings(savedSettings);
    }

    /// <summary>Applies an in-progress appearance preview to theme and background surfaces.</summary>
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
                getCurrentSnapshot(),
                cancellationToken);
        }
    }
}
