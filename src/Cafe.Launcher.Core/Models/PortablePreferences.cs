using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Models;

/// <summary>
/// 导出到及导入自 <c>cafe-launcher-preferences.json</c> 的便携偏好设置。
/// 结构与字段名与全局 <c>settings.json</c> 中的可迁移子集保持一致
/// （不包含本地路径、身份标识、协议同意记录或受限网络豁免项）。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PortablePreferences(
    int SchemaVersion,
    PortablePreferences.GeneralSection General,
    PortablePreferences.AppearanceSection Appearance,
    PortablePreferences.BackgroundSection Background,
    PortablePreferences.NetworkSection Network,
    PortablePreferences.UpdatesSection Updates)
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>便携偏好文件的最大允许字节数，防止导入异常大文件。</summary>
    public const int MaxFileSizeBytes = 65536;

    /// <summary>从已保存设置快照提取可跨机器迁移的偏好子集。</summary>
    public static PortablePreferences From(LauncherSettings s) => new(
        CurrentSchemaVersion,
        new GeneralSection(
            s.Language,
            s.CloseBehavior,
            s.AfterLaunchBehavior,
            s.ShowRemoteContentCard),
        new AppearanceSection(
            s.ThemeMode,
            s.MotionMode),
        new BackgroundSection(
            s.BackgroundFit,
            s.BackgroundVideoVolume,
            s.BackgroundVideoMuted),
        new NetworkSection(
            s.ProxyMode,
            s.DownloadSpeedLimit,
            s.EnableHttp2),
        new UpdatesSection(
            s.EnableStartupUpdateCheck));

    /// <summary>校验所有字段合法后将便携偏好写入草稿设置；任一字段非法时不修改目标并返回 <c>false</c>。</summary>
    public bool TryApply(LauncherSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (SchemaVersion != CurrentSchemaVersion
            || General is null
            || Appearance is null
            || Background is null
            || Network is null
            || Updates is null
            || !LauncherSettingsService.IsValidBackgroundVideoVolume(Background.VideoVolume)
            || !LauncherSettingsService.IsValidLanguage(General.Language)
            || !LauncherSettingsService.IsValidThemeMode(Appearance.ThemeMode)
            || !LauncherSettingsService.IsValidMotionMode(Appearance.MotionMode)
            || !LauncherSettingsService.IsValidProxyMode(Network.ProxyMode)
            || !LauncherSettingsService.IsValidAfterLaunchBehavior(General.AfterLaunchBehavior)
            || !LauncherSettingsService.IsValidCloseBehavior(General.CloseBehavior)
            || !LauncherSettingsService.IsValidBackgroundFit(Background.Fit)
            || !LauncherSettingsService.IsValidDownloadSpeedLimit(Network.DownloadSpeedLimit))
        {
            return false;
        }

        target.Language = General.Language;
        target.CloseBehavior = General.CloseBehavior;
        target.AfterLaunchBehavior = General.AfterLaunchBehavior;
        target.ShowRemoteContentCard = General.ShowRemoteContentCard;
        target.ThemeMode = Appearance.ThemeMode;
        target.MotionMode = Appearance.MotionMode;
        target.BackgroundFit = Background.Fit;
        target.BackgroundVideoVolume = Background.VideoVolume;
        target.BackgroundVideoMuted = Background.VideoMuted;
        target.ProxyMode = Network.ProxyMode;
        target.DownloadSpeedLimit = Network.DownloadSpeedLimit;
        target.EnableHttp2 = Network.EnableHttp2;
        target.EnableStartupUpdateCheck = Updates.EnableStartupCheck;
        return true;
    }

    /// <summary>从磁盘读取便携偏好文件；文件超过大小上限时抛出 <see cref="JsonException"/>。</summary>
    public static async Task<PortablePreferences?> ReadFromFileAsync(string path, CancellationToken cancellationToken = default)
    {
        if (new FileInfo(path).Length > MaxFileSizeBytes)
        {
            throw new JsonException();
        }

        return await AtomicJsonFileStore.ReadAsync(
            path,
            CoreStrictStorageJsonContext.Default.PortablePreferences,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>将便携偏好写入新文件；目标已存在时抛出 <see cref="IOException"/> 以免覆盖用户文件。</summary>
    public async Task WriteNewFileAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(
            file,
            this,
            CoreStrictStorageJsonContext.Default.PortablePreferences,
            cancellationToken).ConfigureAwait(false);
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record GeneralSection(
        string Language,
        string CloseBehavior,
        string AfterLaunchBehavior,
        bool ShowRemoteContentCard);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AppearanceSection(
        string ThemeMode,
        string MotionMode);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record BackgroundSection(
        string Fit,
        int VideoVolume,
        bool VideoMuted);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NetworkSection(
        string ProxyMode,
        string DownloadSpeedLimit,
        bool EnableHttp2);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record UpdatesSection(
        bool EnableStartupCheck);
}
