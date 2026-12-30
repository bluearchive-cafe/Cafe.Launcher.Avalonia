using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// <see cref="IFileDownloadService"/> 的生产实现。
/// </summary>
internal sealed class FileDownloadService : IFileDownloadService
{
    /// <summary>
    /// 重试域名顺序：0 = 备用 CDN，1 = 主 CDN（与原 Electron 启动器一致）。
    /// 前 4 次尝试使用主 CDN，随后 3 次切换至备用 CDN，最后 3 次回到主 CDN。
    /// </summary>
    internal static readonly int[] RetryDomainOrder = [1, 1, 1, 1, 0, 0, 0, 1, 1, 1];

    /// <summary>
    /// <see cref="Exception.Data"/> 标记键：响应体读取中途以 <see cref="IOException"/> 失败
    /// （连接被对端关闭，<c>HttpIOException</c>）。只有网络读会打上这个标记；本地磁盘 IO
    /// 的 <see cref="IOException"/> 不会打，重试判据据此区分「可重试的网络中断」与
    /// 「必须原样上抛、保留可续传 .tmp 的本地失败」。
    /// </summary>
    private const string NetworkReadFailureDataKey = "Cafe.Launcher.FileDownload.NetworkReadFailure";

    private readonly ICrc64Service crc64Service;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly TimeSpan? idleReadTimeout;
    private readonly Func<TimeSpan, CancellationToken, Task> retryDelayAsync;

    public FileDownloadService(
        ICrc64Service crc64Service,
        ILauncherDiagnostics diagnostics,
        TimeSpan? idleReadTimeout = null)
        : this(crc64Service, diagnostics, idleReadTimeout, retryDelayAsync: null)
    {
    }

    internal FileDownloadService(
        ICrc64Service crc64Service,
        ILauncherDiagnostics diagnostics,
        TimeSpan? idleReadTimeout,
        Func<TimeSpan, CancellationToken, Task>? retryDelayAsync)
    {
        this.crc64Service = crc64Service;
        this.diagnostics = diagnostics;
        this.idleReadTimeout = idleReadTimeout;
        this.retryDelayAsync = retryDelayAsync ?? DefaultRetryDelayAsync;
    }

    private static Task DefaultRetryDelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);

    /// <summary>
    /// 计算第 <paramref name="attempt"/> 次重试前的有界指数退避时长
    /// （从 0 开始计次：100ms、200ms、400ms、800ms，上限 1000ms）。
    /// </summary>
    internal static TimeSpan ComputeRetryDelay(int attempt) =>
        TimeSpan.FromMilliseconds(Math.Min(1000, 100 * (1 << Math.Min(Math.Max(attempt, 0), 4))));

    /// <inheritdoc />
    public long GetExistingDownloadedSize(string targetTempPath, long expectedSize) =>
        InspectTempFile(targetTempPath, expectedSize).ResumableBytes;

    // 进度预估和实际续传共用同一判定，每次尝试只取一次长度。超长文件不能抵扣，且必须重下。
    private static (long ResumableBytes, bool Oversized) InspectTempFile(string targetTempPath, long expectedSize)
    {
        if (expectedSize < 0 || !File.Exists(targetTempPath))
        {
            return (0, false);
        }

        var length = new FileInfo(targetTempPath).Length;
        return length <= expectedSize ? (length, false) : (0, true);
    }

    /// <inheritdoc />
    public async Task<DownloadOutcome> DownloadAsync(
        FileDownloadRequest request,
        FileDownloadOperationControl control,
        CancellationToken cancellationToken)
    {
        if (request.ExpectedSize < 0)
        {
            throw new InvalidDataException($"Invalid expected size {request.ExpectedSize} for {request.FilePath}.");
        }

        var targetTempPath = request.TargetTempPath;
        var filePath = request.FilePath;
        var targetDirectory = Path.GetDirectoryName(targetTempPath);
        if (!string.IsNullOrWhiteSpace(targetDirectory))
        {
            Directory.CreateDirectory(targetDirectory);
        }

        Exception? lastError = null;
        for (var retryIndex = 0; retryIndex < RetryDomainOrder.Length; retryIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (retryIndex > 0)
            {
                await retryDelayAsync(ComputeRetryDelay(retryIndex - 1), cancellationToken).ConfigureAwait(false);
            }

            var domain = ResolveRetryDomain(request.CdnConfig, RetryDomainOrder[retryIndex]);
            var downloadUri = new Uri(BuildDownloadUrl(domain, request.Source, filePath));

            try
            {
                var (existingLength, oversized) = InspectTempFile(targetTempPath, request.ExpectedSize);
                if (request.ExpectedSize > 0 && existingLength == request.ExpectedSize)
                {
                    // 上次会话已下满但未验证，安装阶段仍需校验。
                    return DownloadOutcome.AlreadyComplete();
                }

                if (oversized)
                {
                    File.Delete(targetTempPath);
                    await control.ReportProgressResetAsync(cancellationToken).ConfigureAwait(false);
                }

                var crc64 = await TransferAsync(
                    downloadUri, request, control, existingLength, cancellationToken).ConfigureAwait(false);
                if (crc64 == request.ExpectedHash)
                {
                    return DownloadOutcome.Transferred(crc64);
                }

                var downloadedLength = new FileInfo(targetTempPath).Length;
                File.Delete(targetTempPath);
                await control.ReportProgressResetAsync(cancellationToken).ConfigureAwait(false);

                await diagnostics.MessageAsync(
                    "FileDownload",
                    $"CRC64 mismatch after download{Environment.NewLine}" +
                    $"file: {filePath}{Environment.NewLine}" +
                    $"expected: {request.ExpectedHash}{Environment.NewLine}" +
                    $"actual:   {crc64}{Environment.NewLine}" +
                    $"size: {downloadedLength} / expected: {request.ExpectedSize}",
                    CancellationToken.None);

                if (retryIndex >= RetryDomainOrder.Length - 1)
                {
                    throw new InvalidDataException(
                        $"CRC64 mismatch after all retries: {filePath}.");
                }
            }
            catch (Exception ex) when (IsRetryableTransferFailure(ex, cancellationToken))
            {
                // HttpClient/连接超时会取消自身内部令牌而非调用方令牌。
                // 将这类超时保留在网络重试/续传路径中，并保留内部异常（含传输层的 Fake-IP 诊断标记）。
                var failure = ex is OperationCanceledException
                    ? new HttpRequestException($"Download request timed out: {filePath}.", ex)
                    : ex;
                // 只丢弃内容不合法的临时文件。网络中断保留续传进度，本地 I/O 失败不进入重试。
                if (failure is InvalidDataException && FileCleanup.TryDeleteIfExists(targetTempPath))
                {
                    await control.ReportProgressResetAsync(cancellationToken).ConfigureAwait(false);
                }

                await diagnostics.WarningAsync(
                    "FileDownload",
                    $"Transfer attempt {retryIndex + 1}/{RetryDomainOrder.Length} failed: " +
                    $"file={filePath}, host={downloadUri.Host}, " +
                    $"error={failure.GetType().Name}: {failure.Message}",
                    CancellationToken.None).ConfigureAwait(false);
                lastError = failure;
                if (retryIndex >= RetryDomainOrder.Length - 1)
                {
                    if (ReferenceEquals(failure, ex)) throw;
                    throw failure;
                }
            }
        }

        throw new HttpRequestException($"Download failed: {filePath}", lastError);
    }

    private async Task<string> TransferAsync(
        Uri initialUri,
        FileDownloadRequest request,
        FileDownloadOperationControl control,
        long existingLength,
        CancellationToken cancellationToken)
    {
        using var response = await control.Transport.SendAsync(
            initialUri,
            uri =>
            {
                var message = new HttpRequestMessage(HttpMethod.Get, uri);
                if (existingLength > 0)
                {
                    message.Headers.Range = new RangeHeaderValue(existingLength, null);
                }

                return message;
            },
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && File.Exists(request.TargetTempPath))
        {
            File.Delete(request.TargetTempPath);
            await control.ReportProgressResetAsync(cancellationToken).ConfigureAwait(false);
        }

        response.EnsureSuccessStatusCode();
        var (mode, maxBodyBytes) = ValidateResponse(response, request, existingLength);
        await using var stream = await OpenResponseBodyAsync(response.Content, cancellationToken).ConfigureAwait(false);
        using var reader = new ResponseBodyReader(stream, idleReadTimeout);
        await using var output = new FileStream(
            request.TargetTempPath, mode, FileAccess.Write, FileShare.Read, bufferSize: 1, FileOptions.Asynchronous);
        if (existingLength > 0 && mode == FileMode.Create)
        {
            // 服务器忽略 Range。必须在截断旧文件之后、写入新字节之前重新统计批次进度。
            await control.ReportProgressResetAsync(cancellationToken).ConfigureAwait(false);
        }

        return await WriteAndHashAsync(
            reader, output, request, control, mode, maxBodyBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>仅允许匹配当前偏移的部分响应追加写入。校验声明长度后才能打开或截断临时文件。</summary>
    private static (FileMode Mode, long MaxBodyBytes) ValidateResponse(
        HttpResponseMessage response,
        FileDownloadRequest request,
        long existingLength)
    {
        var append = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (append)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.Unit != "bytes"
                || range.From != existingLength
                || (range.Length is { } length && length != request.ExpectedSize))
            {
                throw new InvalidDataException($"Invalid Content-Range for resumed download: {request.FilePath}.");
            }
        }

        var maxBodyBytes = request.ExpectedSize - (append ? existingLength : 0);
        if (response.Content.Headers.ContentLength is { } declared && declared > maxBodyBytes)
        {
            throw new InvalidDataException(
                $"Response Content-Length {declared} exceeds expected size {maxBodyBytes} for {request.FilePath}.");
        }

        return (append ? FileMode.Append : FileMode.Create, maxBodyBytes);
    }

    private async Task<string> WriteAndHashAsync(
        ResponseBodyReader reader,
        FileStream output,
        FileDownloadRequest request,
        FileDownloadOperationControl control,
        FileMode mode,
        long maxBodyBytes,
        CancellationToken cancellationToken)
    {
        // 仅全量写入能在传输时计算完整 CRC。续传还需要校验已有的文件前缀。
        var computeIncrementalCrc = mode == FileMode.Create && crc64Service is Crc64Service;
        var incrementalCrc = Crc64Service.InitialValue;
        long writtenBytes = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            while (true)
            {
                await control.WaitWhilePausedAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                var read = await ReadResponseBodyAsync(reader, buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (read > maxBodyBytes - writtenBytes)
                {
                    throw new InvalidDataException(
                        $"Response body exceeded expected size {maxBodyBytes} for {request.FilePath}.");
                }

                if (computeIncrementalCrc)
                {
                    incrementalCrc = Crc64Service.Update(incrementalCrc, buffer.AsSpan(0, read));
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                writtenBytes += read;
                await control.ReportProgressAsync(read, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (!computeIncrementalCrc)
        {
            return await crc64Service.ComputeFileAsync(
                request.TargetTempPath, null, control.ReportVerificationProgress, cancellationToken).ConfigureAwait(false);
        }

        control.ReportVerificationProgress?.Invoke(0, writtenBytes);
        if (writtenBytes > 0)
        {
            control.ReportVerificationProgress?.Invoke(writtenBytes, writtenBytes);
        }

        return Crc64Service.Finalize(incrementalCrc);
    }

    /// <summary>
    /// 打开响应体流，并将对端引发的 <see cref="IOException"/>（如 <see cref="HttpIOException"/>、
    /// <see cref="HttpProtocolException"/>）标记为网络故障，使重试过滤器将其留在 CDN 重试与续传范围内。
    /// </summary>
    private static Task<Stream> OpenResponseBodyAsync(
        HttpContent content,
        CancellationToken cancellationToken) =>
        ResponseBodyReader.OpenStreamAsync(
            content,
            static failure =>
            {
                if (failure is IOException)
                {
                    failure.Data[NetworkReadFailureDataKey] = true;
                }

                return null;
            },
            cancellationToken);

    /// <summary>
    /// 读取一块响应体数据，并将对端引发的 <see cref="IOException"/> 标记为网络故障，
    /// 使重试过滤器将其留在续传重试范围内。本地磁盘 I/O 来自 <see cref="WriteAndHashAsync"/> 中的
    /// <see cref="FileStream"/> 写入，不会被标记。
    /// </summary>
    private static async ValueTask<int> ReadResponseBodyAsync(
        ResponseBodyReader reader,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException networkFailure)
        {
            networkFailure.Data[NetworkReadFailureDataKey] = true;
            throw;
        }
    }

    /// <summary>
    /// 判断异常是否属于可留在 CDN 重试/续传范围内的传输故障。
    /// 仅以下传输类故障可重试：<see cref="HttpRequestException"/>（含超时）、
    /// <see cref="InvalidDataException"/>（CRC64 不匹配或无效 Content-Range，会先删除 .tmp）
    /// 以及带网络读标记的 <see cref="IOException"/>（对端提前断开）。
    /// 本地磁盘异常（未标记的 <see cref="IOException"/>、<see cref="UnauthorizedAccessException"/>、
    /// <see cref="PathTooLongException"/> 等）必须原样上抛：重试无济于事、删掉 .tmp 会丢失续传进度，
    /// 且会话层会将其映射为面向用户的磁盘满或权限不足提示。
    /// </summary>
    private static bool IsRetryableTransferFailure(Exception exception, CancellationToken cancellationToken)
    {
        if (RemoteHttpRequestService.HasFakeIpDnsMarker(exception))
        {
            return false;
        }

        if (exception is OperationCanceledException)
        {
            return !cancellationToken.IsCancellationRequested;
        }

        if (exception is HttpRequestException or InvalidDataException)
        {
            return true;
        }

        return exception is IOException && exception.Data.Contains(NetworkReadFailureDataKey);
    }

    /// <summary>
    /// 根据 CDN 域名、资源路径和相对文件路径拼装完整下载 URL。
    /// 保留域名的主机权限（含显式端口）及路径前缀，避免上游配置携带非默认端口或子路径时被静默丢弃。
    /// </summary>
    internal static string BuildDownloadUrl(string? domain, string source, string filePath)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            throw new InvalidOperationException("CDN domain is empty.");
        }

        var uri = new Uri(domain);
        var pathItems = source
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Concat(filePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            .Select(Uri.EscapeDataString)
            .ToList();
        var prefix = uri.AbsolutePath.TrimEnd('/');
        return $"{uri.Scheme}://{uri.Authority}{prefix}/{string.Join("/", pathItems)}";
    }

    /// <summary>根据重试类型解析本次尝试使用的 CDN 域名。</summary>
    internal static string? ResolveRetryDomain(CdnConfigResponse cdnConfig, int retryType)
    {
        return retryType == 0 ? cdnConfig.BackUpCdn : cdnConfig.PrimaryCdn;
    }
}
