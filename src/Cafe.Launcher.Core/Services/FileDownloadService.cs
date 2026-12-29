using System;
using System.Buffers;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// Production implementation of <see cref="IFileDownloadService"/>.
/// </summary>
internal sealed class FileDownloadService : IFileDownloadService
{
    /// <summary>
    /// Retry domain order: 0 = backup CDN, 1 = primary CDN (matching the original Electron launcher).
    /// The first 4 attempts use the primary CDN, then 3 on backup, then 3 on primary.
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
    /// Computes the bounded exponential backoff before retry <paramref name="attempt"/>
    /// (0-based retry index: 100ms, 200ms, 400ms, 800ms, capped at 1000ms).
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
                // HttpClient/ConnectTimeout cancel their own token, not the caller's.
                // Keep these failures in the network retry/resume path; preserve the
                // inner exception (including the transport's Fake-IP diagnostic marker).
                var failure = ex is OperationCanceledException
                    ? new HttpRequestException($"Download request timed out: {filePath}.", ex)
                    : ex;
                // 只丢弃内容不合法的临时文件。网络中断保留续传进度，本地 I/O 失败不进入重试。
                if (failure is InvalidDataException && TryDiscardInvalidFile(targetTempPath))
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

    private static bool TryDiscardInvalidFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.Delete(path);
            return true;
        }
        catch
        {
            // 清理失败时保留原始传输异常。
            return false;
        }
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
    /// Opens the response body stream, tagging peer-side <see cref="IOException"/> failures
    /// (such as <see cref="HttpIOException"/> / <see cref="HttpProtocolException"/>) as network
    /// failures so the retry filter keeps them in the CDN retry/resume domain.
    /// </summary>
    private static async Task<Stream> OpenResponseBodyAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        try
        {
            return await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException networkFailure)
        {
            networkFailure.Data[NetworkReadFailureDataKey] = true;
            throw;
        }
    }

    /// <summary>
    /// Reads one body chunk, tagging peer-side <see cref="IOException"/> failures as
    /// network failures so the retry filter keeps them in the resume domain. Local
    /// disk IO comes from the <see cref="FileStream"/> writes in <see cref="WriteAndHashAsync"/>
    /// and is never tagged.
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
    /// Decides whether a failure stays in the CDN retry/resume domain. Only
    /// transfer-shaped failures qualify: <see cref="HttpRequestException"/> (the
    /// transport's error mode, including its timeouts), <see cref="InvalidDataException"/>
    /// (CRC64 mismatch or an invalid Content-Range, which discard the .tmp), and body
    /// reads the peer cut short (tagged <see cref="IOException"/>). Local disk failures —
    /// <see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>,
    /// <see cref="PathTooLongException"/> and friends — propagate as-is: retrying them
    /// cannot help, deleting the .tmp would throw away resumable progress, and the
    /// session layer maps disk-full and permission problems into user-facing messages.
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
    /// Build the full download URL from a CDN domain, source path, and file path.
    /// The domain's authority (including an explicit port) and path prefix are
    /// preserved: upstream CDN domains are plain hosts today, but silently dropping
    /// a path or port would misroute every file request the moment one appears.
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

    /// <summary>Resolve CDN URL for a retry attempt.</summary>
    internal static string? ResolveRetryDomain(CdnConfigResponse cdnConfig, int retryType)
    {
        return retryType == 0 ? cdnConfig.BackUpCdn : cdnConfig.PrimaryCdn;
    }
}
