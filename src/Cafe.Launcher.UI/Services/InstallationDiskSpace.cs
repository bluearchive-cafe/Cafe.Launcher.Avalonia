using System;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Constants;

namespace Cafe.Launcher.UI.Services;

/// <summary>安装准备页的空间摘要和禁用原因必须来自同一次磁盘查询。</summary>
internal readonly record struct InstallationDiskSpace(string Summary, string? BlockReason)
{
    /// <summary>只有新安装且已确认空间不足时才阻止操作。执行阶段由 Core 按实际下载计划重新检查。</summary>
    public static InstallationDiskSpace Evaluate(
        LauncherStatusSnapshot snapshot,
        IDiskSpaceService diskSpace,
        LocalizationService localizer)
    {
        var size = snapshot.Remote.GameConfig?.DecompressionSize;
        var required = diskSpace.ResolveRequiredBytes(isFreshInstall: true, plannedDownloadBytes: 0, size);
        var check = diskSpace.Check(snapshot.LocalGame.GamePath, required);
        var requiredText = string.IsNullOrWhiteSpace(size) ? "--" : size.Replace(" ", "", StringComparison.Ordinal);
        var summary = localizer.F(LocalizationKeys.DiskSpace, requiredText, FormatAvailable(check.AvailableBytes));
        if (check.AvailableBytes is not { } available || size is null || !FileSizeFormatter.TryParseHumanReadable(size, out _))
        {
            return new(summary, null);
        }

        if (check.HasEnoughSpace)
        {
            return new(summary + " " + localizer.T(LocalizationKeys.DiskSpaceOkSuffix), null);
        }

        var difference = FileSizeFormatter.Format(check.RequiredBytes - available);
        var blockReason = snapshot.RuntimeState == LauncherRuntimeState.NotInstalled && check.RequiredBytes > 0
            ? FormatShortage(localizer, check)
            : null;
        return new(summary + " " + localizer.F(LocalizationKeys.DiskSpaceShortSuffix, difference), blockReason);
    }

    /// <summary>安装入口与实际下载失败共用同一条空间不足提示。</summary>
    public static string FormatShortage(LocalizationService localizer, DiskSpaceCheckResult check) =>
        localizer.F(LocalizationKeys.DiskSpaceInsufficientDetail,
            FileSizeFormatter.Format(check.RequiredBytes), FormatAvailable(check.AvailableBytes));

    /// <summary>无法读取可用空间时保留占位符，不显示为零字节。</summary>
    public static string FormatAvailable(long? bytes) => bytes is { } value ? FileSizeFormatter.Format(value) : "--";
}
