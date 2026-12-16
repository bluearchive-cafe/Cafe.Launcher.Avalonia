using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Features.ResourcePanel;

/// <summary>
/// Deep module that owns the resource panel workflow:
/// UID resolution, parallel remote reads, version &amp; mode mapping, save serialization.
/// The ViewModel only keeps observable state, commands, and localization.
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

    /// <summary>Path to the cookie library file for localized error messages.</summary>
    public string CookieLibraryPath => uidService.CookieLibraryPath;

    public Task<(string Source, string Uid)> ResolveUidAsync(CancellationToken cancellationToken = default) =>
        uidService.ResolveUidAsync(cancellationToken);

    public Task SaveUidSourceAsync(string uidSource, CancellationToken cancellationToken = default) =>
        uidService.SaveUidSourceAsync(uidSource, cancellationToken);

    public Task SaveManualUidAsync(string uid, CancellationToken cancellationToken = default) =>
        uidService.SaveManualUidAsync(uid, cancellationToken);

    /// <summary>
    /// Fetch status + config in parallel, map API responses to ViewModel-friendly item data.
    /// Caller should resolve UID first via <see cref="ResolveUidAsync"/>.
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

        // 与 VM 侧固定三元条目表（Text, Voice, Media）按位对齐（D11）。
        return
        [
            MapItem(status.Text, config.Text),
            MapItem(status.Voice, config.Voice),
            MapItem(status.Media, config.Media),
        ];
    }

    /// <summary>
    /// Save resource panel config with mode serialization (bool → cn/jp).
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

    /// <summary>Log a non-fatal resource panel error.</summary>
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

/// <summary>View-friendly projection of one resource-panel resource type.</summary>
internal sealed class ResourcePanelItemData
{
    public string OfficialVersion { get; init; } = "--";
    public string LocalizedVersion { get; init; } = "--";
    public bool IsEnabled { get; init; }
    public bool IsReady { get; init; }
}
