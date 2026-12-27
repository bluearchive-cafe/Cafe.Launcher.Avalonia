using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Models;

/// <summary>Only portable preferences travel between machines. Never include paths, identities or consent.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PortablePreferences(
    int Version,
    string Language,
    string Theme,
    string Motion,
    string Proxy,
    string Limit,
    string AfterLaunch,
    string Close,
    string Fit,
    int Volume,
    bool Muted,
    bool Http2,
    bool ShowContent,
    bool CheckUpdates)
{
    /// <summary>便携偏好文件的最大允许字节数，防止导入异常大文件。</summary>
    public const int MaxFileSizeBytes = 65536;

    /// <summary>从已保存设置快照提取可跨机器迁移的偏好子集。</summary>
    public static PortablePreferences From(LauncherSettings s) => new(
        1,
        s.Language,
        s.ThemeMode,
        s.MotionMode,
        s.ProxyMode,
        s.DownloadSpeedLimit,
        s.AfterLaunchBehavior,
        s.CloseBehavior,
        s.BackgroundFit,
        s.BackgroundVideoVolume,
        s.BackgroundVideoMuted,
        s.EnableHttp2,
        s.ShowRemoteContentCard,
        s.EnableStartupUpdateCheck);

    /// <summary>校验所有字段合法后将便携偏好写入草稿设置；任一字段非法时不修改目标并返回 <c>false</c>。</summary>
    public bool TryApply(LauncherSettings target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (Version != 1
            || !LauncherSettingsService.IsValidBackgroundVideoVolume(Volume)
            || !LauncherSettingsService.IsValidLanguage(Language)
            || !LauncherSettingsService.IsValidThemeMode(Theme)
            || !LauncherSettingsService.IsValidMotionMode(Motion)
            || !LauncherSettingsService.IsValidProxyMode(Proxy)
            || !LauncherSettingsService.IsValidAfterLaunchBehavior(AfterLaunch)
            || !LauncherSettingsService.IsValidCloseBehavior(Close)
            || !LauncherSettingsService.IsValidBackgroundFit(Fit)
            || !LauncherSettingsService.IsValidDownloadSpeedLimit(Limit))
        {
            return false;
        }

        target.Language = Language;
        target.ThemeMode = Theme;
        target.MotionMode = Motion;
        target.ProxyMode = Proxy;
        target.DownloadSpeedLimit = Limit;
        target.AfterLaunchBehavior = AfterLaunch;
        target.CloseBehavior = Close;
        target.BackgroundFit = Fit;
        target.BackgroundVideoVolume = Volume;
        target.BackgroundVideoMuted = Muted;
        target.EnableHttp2 = Http2;
        target.ShowRemoteContentCard = ShowContent;
        target.EnableStartupUpdateCheck = CheckUpdates;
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
}
