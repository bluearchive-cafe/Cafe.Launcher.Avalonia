using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Features.ResourcePanel;

/// <summary>
/// 负责资源面板完整业务流程的深模块：UID 解析、并行远端读取、版本与模式映射及保存序列化。
/// ViewModel 仅保留可观察状态、命令与本地化文案。
/// </summary>
internal sealed class ResourcePanelService
{
    private readonly ResourcePanelUidService uidService;
    private readonly ResourcePanelApiClient apiClient;
    private readonly ILauncherDiagnostics diagnostics;

    public ResourcePanelService(
        ResourcePanelUidService uidService,
        ResourcePanelApiClient apiClient,
        ILauncherDiagnostics diagnostics)
    {
        this.uidService = uidService;
        this.apiClient = apiClient;
        this.diagnostics = diagnostics;
    }

    /// <summary>用于本地化错误提示的 Cookie 库文件路径。</summary>
    public string CookieLibraryPath => uidService.CookieLibraryPath;

    public Task<(string Source, string Uid)> ResolveUidAsync(CancellationToken cancellationToken = default) =>
        uidService.ResolveUidAsync(cancellationToken);

    public Task SaveUidSourceAsync(string uidSource, CancellationToken cancellationToken = default) =>
        uidService.SaveUidSourceAsync(uidSource, cancellationToken);

    public Task SaveManualUidAsync(string uid, CancellationToken cancellationToken = default) =>
        uidService.SaveManualUidAsync(uid, cancellationToken);

    /// <summary>
    /// 并行拉取状态与配置，并将 API 响应映射为适用于 ViewModel 的条目数据。
    /// 调用前应先通过 <see cref="ResolveUidAsync"/> 解析 UID。
    /// </summary>
    public async Task<IReadOnlyList<ResourcePanelItemData>> LoadDataAsync(
        string uid,
        CancellationToken cancellationToken = default)
    {
        var statusTask = apiClient.GetStatusAsync(cancellationToken);
        var configTask = apiClient.GetConfigAsync(uid, cancellationToken);

        await Task.WhenAll(statusTask, configTask).ConfigureAwait(false);

        var status = await statusTask.ConfigureAwait(false);
        var config = await configTask.ConfigureAwait(false);

        // 与 ViewModel 侧固定三元条目表（Text、Voice、Media）按位对齐。
        return
        [
            MapItem(status.Text, config.Text),
            MapItem(status.Voice, config.Voice),
            MapItem(status.Media, config.Media),
        ];
    }

    /// <summary>
    /// 将布尔开关序列化为模式字符串（<c>cn</c>/<c>jp</c>）并保存资源面板配置。
    /// </summary>
    public Task SaveConfigAsync(
        string uid,
        bool textEnabled,
        bool voiceEnabled,
        bool mediaEnabled,
        CancellationToken cancellationToken = default)
    {
        return apiClient.SaveConfigAsync(
            uid,
            ToModeString(textEnabled),
            ToModeString(voiceEnabled),
            ToModeString(mediaEnabled),
            cancellationToken);
    }

    /// <summary>记录资源面板的非致命错误。</summary>
    public Task LogErrorAsync(string message, Exception exception) =>
        diagnostics.ErrorAsync(message, exception, CancellationToken.None);

    private static ResourcePanelItemData MapItem(
        ResourcePanelStatusGroup? statusGroup,
        string? configMode)
    {
        var officialVersion = statusGroup?.Official?.Version;
        var localizedVersion = statusGroup?.Localized?.Version;
        var officialDisplay = string.IsNullOrWhiteSpace(officialVersion) ? "--" : officialVersion;
        var localizedDisplay = string.IsNullOrWhiteSpace(localizedVersion) ? "--" : localizedVersion;

        return new ResourcePanelItemData
        {
            OfficialVersion = officialDisplay,
            LocalizedVersion = localizedDisplay,
            IsEnabled = configMode == ResourcePanelResourceModes.Chinese,
            IsReady = string.Equals(officialDisplay, localizedDisplay, StringComparison.Ordinal),
        };
    }

    private static string ToModeString(bool enabled)
    {
        return enabled ? ResourcePanelResourceModes.Chinese : ResourcePanelResourceModes.Japanese;
    }
}

/// <summary>单类资源面板条目面向视图的数据投影。</summary>
internal sealed class ResourcePanelItemData
{
    public string OfficialVersion { get; init; } = "--";
    public string LocalizedVersion { get; init; } = "--";
    public bool IsEnabled { get; init; }
    public bool IsReady { get; init; }
}
