namespace Cafe.Launcher.Core.Services.Update;

/// <summary>启动器更新包下载的终止状态。</summary>
internal enum LauncherUpdateDownloadStatus
{
    /// <summary>更新包已完整传输且 SHA-256 校验通过。</summary>
    Succeeded,

    /// <summary>更新包已传输完成，但其 SHA-256 摘要与清单不一致。</summary>
    ChecksumMismatch,

    /// <summary>未能获得有效响应（如连接失败、超时等网络故障）。</summary>
    NetworkFailure,

    /// <summary>
    /// 建连前即被拒绝，因为系统解析器返回了本机或私有地址（例如 hosts 劫持或 DNS 指向 127.0.0.1）。
    /// </summary>
    UrlRejected,

    /// <summary>无法写入目标文件。</summary>
    IoFailure,

    /// <summary>调用方取消了下载。</summary>
    Cancelled
}

/// <summary>
/// 启动器更新下载的显式结果。不使用 <c>null</c> 约定：每种终止情形都映射到明确的状态，
/// <see cref="FailureMessage"/> 仅供日志诊断使用，不直接面向用户展示。
/// </summary>
internal sealed record LauncherUpdateDownloadResult(
    LauncherUpdateDownloadStatus Status,
    string? FilePath,
    string FailureMessage)
{
    public bool IsSuccess => Status == LauncherUpdateDownloadStatus.Succeeded;

    public static LauncherUpdateDownloadResult Succeeded(string filePath) =>
        new(LauncherUpdateDownloadStatus.Succeeded, filePath, "");

    public static LauncherUpdateDownloadResult Failed(
        LauncherUpdateDownloadStatus status,
        string failureMessage) =>
        new(status, FilePath: null, failureMessage);
}
