using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 编排启动器自更新流程直至产出已校验并暂存的更新包：为当前宿主选择匹配资产、
/// 拉取并解析发布清单 <c>SHA256SUMS</c>、下载并校验更新包，然后返回暂存路径。
/// 实际应用更新（启动更新助手或包管理器）由调用方通过独立接口负责。
/// </summary>
internal sealed class LauncherSelfUpdateService : ILauncherSelfUpdateService
{
    private readonly LauncherUpdateDownloader downloader;
    private readonly ILauncherUpdateHostInfoProvider hostInfoProvider;
    private readonly ILauncherUpdateApplier updateApplier;
    private readonly LauncherDataRoot dataRoot;
    private readonly ILauncherDiagnostics diagnostics;

    /// <summary>创建用于检查、校验并暂存启动器更新包的协调服务。</summary>
    /// <param name="downloader">用于读取校验清单并下载更新包的下载器。</param>
    /// <param name="hostInfoProvider">提供当前平台与启动器安装形态信息。</param>
    /// <param name="updateApplier">用于检查本地更新应用器（更新助手或包管理器）是否可用。</param>
    /// <param name="dataRoot">提供应用专属的更新暂存目录。</param>
    /// <param name="diagnostics">用于记录可恢复的更新下载失败日志。</param>
    public LauncherSelfUpdateService(
        LauncherUpdateDownloader downloader,
        ILauncherUpdateHostInfoProvider hostInfoProvider,
        ILauncherUpdateApplier updateApplier,
        LauncherDataRoot dataRoot,
        ILauncherDiagnostics diagnostics)
    {
        this.downloader = downloader;
        this.hostInfoProvider = hostInfoProvider;
        this.updateApplier = updateApplier;
        this.dataRoot = dataRoot;
        this.diagnostics = diagnostics;
    }

    /// <summary>
    /// 对指定发布文件列表给出唯一的应用内更新可用性判定：发布版本必须提供适用于当前宿主的可校验更新包，
    /// <em>且</em>当前安装环境必须具备对应的更新应用能力。弹窗预检与下载前门禁共享此判定，
    /// 确保两者一致，并在不可用时携带具体原因供界面展示。
    /// </summary>
    public LauncherUpdateInAppAvailability ResolveInAppAvailability(IReadOnlyList<ReleaseFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return AvailabilityOf(LauncherUpdatePackageSelector.Select(hostInfoProvider.GetHostInfo(), files));
    }

    /// <summary>
    /// 准备由 <paramref name="files"/> 描述的更新。当当前宿主没有可用的应用内更新路径时
    /// （如平台/安装方式不支持、发布缺少对应更新包或校验清单、或缺少更新助手），返回
    /// <see cref="LauncherSelfUpdatePreparationStatus.ExternalDownload"/>；
    /// 当具备应用内路径但无法安全暂存更新包或校验未通过时，返回
    /// <see cref="LauncherSelfUpdatePreparationStatus.Failed"/>。
    /// </summary>
    public async Task<LauncherSelfUpdatePreparation> PrepareAsync(
        IReadOnlyList<ReleaseFile> files,
        string version,
        IProgress<LauncherUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        var selection = LauncherUpdatePackageSelector.Select(hostInfoProvider.GetHostInfo(), files);
        if (!CanStartDownload(selection))
        {
            return LauncherSelfUpdatePreparation.External();
        }

        // 纵深防御：元数据接受处已拒绝越界包名，但本服务也可以被直接调用，而包名最终就是
        // 数据根下的落点文件名。名字不合规就没有可下载的对象——先于任何网络请求失败。
        if (!LauncherUpdatePackageSelector.IsSingleFileNameSegment(selection.Package!.Name))
        {
            return FailPreparation(
                $"The release package name is not a single file name: {selection.Package!.Name}",
                LauncherSelfUpdateFailureKind.Verification);
        }

        // 版本段已被收窄为单个目录名、包名刚被限制为单段；拼出的绝对路径仍要断言落在
        // UpdateDirectory 之内，这样今后任一段被放开也不会让落点越出数据根。
        var destinationPath = TryResolveStagingPath(
            dataRoot.UpdateDirectory,
            version,
            selection.Package!.Name);
        if (destinationPath is null)
        {
            return FailPreparation(
                $"The update package would be staged outside {dataRoot.UpdateDirectory}: "
                + selection.Package!.Name,
                LauncherSelfUpdateFailureKind.Verification);
        }

        string? manifestText;
        try
        {
            manifestText = await downloader
                .ReadTextAsync(selection.ChecksumManifest!, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (IsManifestReadFailure(exception))
        {
            // 清单抓取失败以前会静默变成「发布包缺少校验值」，日志里不留任何痕迹。
            // 现在按传输层异常分流：被拒地址（hosts/DNS 指向本机）与一般网络失败分开，
            // 两者都落 WARN，表现层才能给出针对性指引。
            var kind = RemoteHttpRequestService.IsBlockedAddressRejection(exception)
                ? LauncherSelfUpdateFailureKind.UrlRejected
                : LauncherSelfUpdateFailureKind.Network;
            return FailPreparation(
                $"The release checksum manifest could not be fetched: {exception.Message}",
                kind);
        }

        if (manifestText is null)
        {
            return FailPreparation(
                $"The release checksum manifest is too large to read for {selection.Package!.Name}.",
                LauncherSelfUpdateFailureKind.Verification);
        }

        if (!LauncherUpdateChecksumManifest.TryParse(manifestText, out var hashes))
        {
            return FailPreparation(
                "The release checksum manifest is not a valid checksum list.",
                LauncherSelfUpdateFailureKind.Verification);
        }

        if (!LauncherUpdateChecksumManifest.TryGetHash(hashes, selection.Package!.Name, out var expectedSha256))
        {
            return FailPreparation(
                $"The release checksum manifest does not cover {selection.Package!.Name}.",
                LauncherSelfUpdateFailureKind.Verification);
        }

        var download = await downloader
            .DownloadAndVerifyAsync(selection.Package!, expectedSha256, destinationPath, progress, cancellationToken)
            .ConfigureAwait(false);
        if (!download.IsSuccess)
        {
            if (download.Status == LauncherUpdateDownloadStatus.Cancelled)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new OperationCanceledException(download.FailureMessage, cancellationToken);
            }

            diagnostics.LogMessage(
                LogEntrySeverity.Warn,
                "LauncherUpdateDownload",
                download.FailureMessage);
            return LauncherSelfUpdatePreparation.Failed(
                download.FailureMessage,
                FailureKindOf(download.Status));
        }

        return LauncherSelfUpdatePreparation.Ready(selection.Target, download.FilePath!, expectedSha256);
    }

    /// <summary>
    /// 结合当前安装环境的本地状态补全包选择结果：检查用于应用已校验更新包的更新助手或包管理器是否可用。
    /// 若发布侧已不可用，则原样保留发布侧原因，不归咎于本地安装环境。
    /// </summary>
    private LauncherUpdateInAppAvailability AvailabilityOf(LauncherUpdateSelection selection) =>
        selection.Availability != LauncherUpdateInAppAvailability.Available
            ? selection.Availability
            : updateApplier.IsAvailable
                ? LauncherUpdateInAppAvailability.Available
                : LauncherUpdateInAppAvailability.HelperMissing;

    /// <summary>
    /// 下载门禁：仅当应用内更新判定为可用时才允许开始下载，避免在缺少更新应用能力的宿主上白费流量。
    /// </summary>
    private bool CanStartDownload(LauncherUpdateSelection selection) =>
        AvailabilityOf(selection) == LauncherUpdateInAppAvailability.Available;

    private LauncherSelfUpdatePreparation FailPreparation(
        string message,
        LauncherSelfUpdateFailureKind kind)
    {
        diagnostics.LogMessage(LogEntrySeverity.Warn, "LauncherUpdateDownload", message);
        return LauncherSelfUpdatePreparation.Failed(message, kind);
    }

    /// <summary>
    /// 计算单个更新包的暂存文件路径；若拼接结果会越出 <paramref name="updateDirectory"/>，则返回 <c>null</c>。
    /// 尽管包名已校验为单段文件名且版本号已做清理，此处仍对最终路径做整体包含断言，
    /// 防止今后任一环节放宽限制导致写入数据根目录之外。
    /// </summary>
    /// <remarks>
    /// 包含性检查复用 <see cref="DirectoryTreeDeleter.IsUnder"/>，与核心层其他路径防护共用同一套尾随分隔符与跨平台比较规则。
    /// </remarks>
    private static string? TryResolveStagingPath(
        string updateDirectory,
        string version,
        string packageName)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(updateDirectory));
        var candidate = Path.GetFullPath(
            Path.Combine(directory, SanitizeVersionSegment(version), packageName));
        return DirectoryTreeDeleter.IsUnder(candidate, directory) ? candidate : null;
    }

    private static bool IsManifestReadFailure(Exception exception) =>
        exception is HttpRequestException or InvalidOperationException or IOException
        || exception is OperationCanceledException;

    private static LauncherSelfUpdateFailureKind FailureKindOf(LauncherUpdateDownloadStatus status) =>
        status switch
        {
            LauncherUpdateDownloadStatus.UrlRejected => LauncherSelfUpdateFailureKind.UrlRejected,
            LauncherUpdateDownloadStatus.ChecksumMismatch => LauncherSelfUpdateFailureKind.Verification,
            LauncherUpdateDownloadStatus.IoFailure => LauncherSelfUpdateFailureKind.Io,
            _ => LauncherSelfUpdateFailureKind.Network
        };

    /// <summary>将版本号规范化为在各平台上均合法的单段目录名。</summary>
    private static string SanitizeVersionSegment(string version)
    {
        // 点号是合法文件名字符，"." / ".." 会通过逐字符过滤却指向父目录：显式改写。
        if (string.IsNullOrWhiteSpace(version) || version is "." or "..")
        {
            return "unknown";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(version.Length);
        foreach (var character in version)
        {
            builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
        }

        // Windows 会静默丢弃目录名末尾的点与空格，落盘名与这里的字符串随即不同
        // （".._.." 会变成 ".._"，随后的打开按原字符串找不到同一目录）。先自行裁掉。
        var sanitized = builder.ToString().TrimEnd(' ', '.');
        return sanitized.Length == 0 || sanitized is "." or ".." ? "unknown" : sanitized;
    }
}
