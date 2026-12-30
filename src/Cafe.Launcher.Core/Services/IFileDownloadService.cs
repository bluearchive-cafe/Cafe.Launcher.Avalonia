using System;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>描述单个清单文件的传输请求，不包含具体传输层实现细节。</summary>
internal sealed record FileDownloadRequest(
    string TargetTempPath,
    CdnConfigResponse CdnConfig,
    string Source,
    long ExpectedSize,
    string ExpectedHash,
    string FilePath);

/// <summary>
/// 单次文件传输的协作式控制项。此处所有策略均由调用方持有：批次级传输实例通过
/// <see cref="Transport"/> 传入，而临时文件状态机封装在
/// <see cref="IFileDownloadService"/> 内部。
/// </summary>
/// <param name="Transport">批次级下载传输实例（每个下载批次对应一个）。</param>
/// <param name="WaitWhilePausedAsync">在分块之间等待，以响应协作式暂停。</param>
/// <param name="ReportProgressAsync">上报已传输字节数。</param>
/// <param name="ReportProgressResetAsync">
/// 在丢弃并清理无效临时数据后，请求进度持有方重新采样当前有效的已下载字节数。
/// </param>
internal sealed record FileDownloadOperationControl(
    IDownloadTransport Transport,
    Func<Task> WaitWhilePausedAsync,
    Func<long, CancellationToken, Task> ReportProgressAsync,
    Func<CancellationToken, Task> ReportProgressResetAsync)
{
    /// <summary>传输完成后的可选内容校验进度回调；不受协作式下载暂停影响。</summary>
    public Action<long, long>? ReportVerificationProgress { get; init; }
}

/// <summary>单个清单文件下载调用的结束结果类型。</summary>
internal enum DownloadOutcomeKind
{
    /// <summary>本次调用完成了传输与 CRC64 校验；<see cref="DownloadOutcome.Crc64"/> 携带已校验的哈希值。</summary>
    Transferred,

    /// <summary>进入调用时临时文件已完整（断点续传会话）；调用方仍需在安装阶段进行校验。</summary>
    AlreadyComplete
}

/// <summary>
/// 单次文件下载的显式结果。通过结果类型完整表达状态，不依赖可空契约来传递语义。
/// </summary>
internal readonly record struct DownloadOutcome(DownloadOutcomeKind Kind, string? Crc64)
{
    public static DownloadOutcome Transferred(string crc64) =>
        new(DownloadOutcomeKind.Transferred, crc64);

    public static DownloadOutcome AlreadyComplete() =>
        new(DownloadOutcomeKind.AlreadyComplete, null);
}

/// <summary>
/// 负责单个清单文件的下载，支持重试域名轮换、断点续传、CRC64 校验、协作式暂停与清理。
/// 内部维护 <c>.tmp</c> 暂存状态机：文件是否存在、是否完整以及超长处理均在此裁定，并通过
/// <see cref="DownloadOutcome"/> 对外表达；调用方无需自行检查临时文件（仅批次级进度初始化时例外，
/// 通过 <see cref="GetExistingDownloadedSize"/> 复用同一套长度语义）。
/// </summary>
internal interface IFileDownloadService
{
    /// <summary>
    /// 返回已有临时文件的可续传字节数：文件不存在或大于预期大小时返回 0，
    /// 部分下载或恰好完整时返回当前长度。供批次编排在传输开始前初始化进度。
    /// </summary>
    long GetExistingDownloadedSize(string targetTempPath, long expectedSize);

    /// <summary>使用 CDN 重试域名轮换策略下载单个清单文件。</summary>
    /// <param name="request">不可变的文件标识、来源、预期大小与预期哈希。</param>
    /// <param name="control">批次传输实例以及协作式暂停与进度控制回调。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>
    /// 若本次调用亲自完成传输并与 <c>request.ExpectedHash</c> 校验通过，返回
    /// <see cref="DownloadOutcomeKind.Transferred"/> 及对应 CRC64；若进入时临时文件已完整
    /// （断点续传会话），返回 <see cref="DownloadOutcomeKind.AlreadyComplete"/>，
    /// 调用方仍需在安装阶段完成校验。
    /// </returns>
    Task<DownloadOutcome> DownloadAsync(
        FileDownloadRequest request,
        FileDownloadOperationControl control,
        CancellationToken cancellationToken);
}
