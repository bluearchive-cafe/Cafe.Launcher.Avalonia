using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// 通过共享远程传输层下载启动器发布资产。下载更新包时边写入 <c>.part</c> 临时文件边计算 SHA-256，
/// 仅在摘要与预期值一致时才重命名为目标文件，确保校验失败或传输截断的文件不会成为可执行产物。
/// </summary>
internal sealed class LauncherUpdateDownloader
{
    /// <summary>进度上报字节阈值：每累计写入该字节数上报一次进度，避免逐块频繁触发回调。</summary>
    internal const long ProgressReportThresholdBytes = 256 * 1024;

    /// <summary>文本资产读取上限；<c>SHA256SUMS</c> 通常仅几百字节。</summary>
    internal const int MaxTextAssetBytes = 256 * 1024;

    private static readonly TimeSpan TextAssetTimeout = TimeSpan.FromSeconds(30);
    private const int BufferSize = 81_920;

    private readonly IRemoteHttpTransport transport;

    public LauncherUpdateDownloader(IRemoteHttpTransport transport)
    {
        this.transport = transport;
    }

    /// <summary>
    /// 按镜像优先、源站兜底的顺序读取文本型发布资产（如 <c>SHA256SUMS</c>）；
    /// 若响应体超过 <see cref="MaxTextAssetBytes"/> 则返回 <c>null</c>。
    /// </summary>
    public async Task<string?> ReadTextAsync(ReleaseFile file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);

        Exception? lastFailure = null;
        foreach (var uri in CreateCandidateUris(file))
        {
            try
            {
                return await ReadTextOnceAsync(uri, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (IsRetryableTransportFailure(exception, cancellationToken))
            {
                lastFailure = exception;
            }
        }

        throw lastFailure!;
    }

    private async Task<string?> ReadTextOnceAsync(Uri uri, CancellationToken cancellationToken)
    {
        var body = await transport
            .GetStreamAsync(
                uri,
                new RemoteRequestOptions
                {
                    Timeout = TextAssetTimeout,
                    TotalBodyTimeout = TextAssetTimeout
                },
                cancellationToken)
            .ConfigureAwait(false);
        await using var stream = body.Content;
        MemoryStream buffer;
        try
        {
            buffer = await RemoteBodyReader.ReadAllAsync(
                stream.ReadAsync,
                MaxTextAssetBytes,
                body.DeclaredContentLength,
                cancellationToken).ConfigureAwait(false);
        }
        catch (RemoteBodyTooLargeException)
        {
            return null;
        }

        using (buffer)
        {
            using var reader = new StreamReader(
                buffer,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                leaveOpen: true);
            return reader.ReadToEnd();
        }
    }

    /// <summary>
    /// 下载指定发布包并校验其 SHA-256 摘要，校验通过后原子移动至 <paramref name="destinationPath"/>；
    /// 若镜像源传输失败或校验不匹配，会自动回退到原始下载地址重试。
    /// </summary>
    public async Task<LauncherUpdateDownloadResult> DownloadAndVerifyAsync(
        ReleaseFile file,
        string expectedSha256,
        string destinationPath,
        IProgress<LauncherUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var partPath = destinationPath + ".part";
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var uris = CreateCandidateUris(file);
        Exception? lastFailure = null;
        for (var index = 0; index < uris.Length; index++)
        {
            var isLast = index + 1 == uris.Length;
            try
            {
                var result = await DownloadOnceAsync(
                    file,
                    uris[index],
                    expectedSha256,
                    destinationPath,
                    partPath,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                if (result.IsSuccess || isLast)
                {
                    return result;
                }

                // 镜像包哈希不符时再取一次可信的 GitHub 原包；两次都经过 SHA-256 校验。
                lastFailure = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                FileCleanup.TryDelete(partPath);
                return LauncherUpdateDownloadResult.Failed(
                    LauncherUpdateDownloadStatus.Cancelled,
                    "The launcher update download was cancelled.");
            }
            catch (Exception exception) when (IsRetryableTransportFailure(exception, cancellationToken))
            {
                FileCleanup.TryDelete(partPath);
                lastFailure = exception;
                if (isLast)
                {
                    return MapTransportFailure(exception);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileCleanup.TryDelete(partPath);
                return LauncherUpdateDownloadResult.Failed(
                    LauncherUpdateDownloadStatus.IoFailure,
                    exception.Message);
            }
        }

        return lastFailure is { } failure
            ? MapTransportFailure(failure)
            : LauncherUpdateDownloadResult.Failed(
                LauncherUpdateDownloadStatus.NetworkFailure,
                "No download source was available.");
    }

    private async Task<LauncherUpdateDownloadResult> DownloadOnceAsync(
        ReleaseFile file,
        Uri uri,
        string expectedSha256,
        string destinationPath,
        string partPath,
        IProgress<LauncherUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        FileCleanup.TryDelete(partPath);

        var body = await transport
            .GetStreamAsync(uri, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        await using var source = body.Content;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var destination = new FileStream(
            partPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            BufferSize,
            useAsync: true))
        {
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                long total = 0;
                long lastReported = 0;
                var startedAt = Stopwatch.GetTimestamp();
                while (true)
                {
                    int read;
                    try
                    {
                        read = await source
                            .ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (IOException exception)
                    {
                        // 网络流读取失败（含 HttpIOException、连接重置、提前 EOF）属于传输故障，
                        // 包装为 HttpRequestException 以触发镜像→GitHub 回退，区别于本地磁盘写盘失败。
                        throw new HttpRequestException(exception.Message, exception);
                    }

                    if (read <= 0)
                    {
                        break;
                    }

                    await destination
                        .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                        .ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    total += read;
                    if (total - lastReported >= ProgressReportThresholdBytes)
                    {
                        progress?.Report(CreateProgress(total, body.DeclaredContentLength, startedAt));
                        lastReported = total;
                    }
                }

                progress?.Report(CreateProgress(total, body.DeclaredContentLength, startedAt));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        var actual = Convert.ToHexString(hash.GetHashAndReset());
        if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            FileCleanup.TryDelete(partPath);
            return LauncherUpdateDownloadResult.Failed(
                LauncherUpdateDownloadStatus.ChecksumMismatch,
                $"SHA-256 mismatch for {file.Name}: expected {expectedSha256}, got {actual}.");
        }

        File.Move(partPath, destinationPath, overwrite: true);
        return LauncherUpdateDownloadResult.Succeeded(destinationPath);
    }

    /// <summary>镜像优先、GitHub 兜底；顺序由更新服务校验并决定。</summary>
    private static Uri[] CreateCandidateUris(ReleaseFile file)
    {
        if (string.IsNullOrWhiteSpace(file.MirrorUrl))
        {
            return [new Uri(file.Url)];
        }

        return [new Uri(file.MirrorUrl), new Uri(file.Url)];
    }

    private static bool IsRetryableTransportFailure(
        Exception exception,
        CancellationToken cancellationToken) =>
        exception is HttpRequestException or InvalidOperationException
        || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static LauncherUpdateDownloadResult MapTransportFailure(Exception exception)
    {
        if (exception is InvalidOperationException
            && RemoteHttpRequestService.IsBlockedAddressRejection(exception))
        {
            return LauncherUpdateDownloadResult.Failed(
                LauncherUpdateDownloadStatus.UrlRejected,
                exception.Message);
        }

        return LauncherUpdateDownloadResult.Failed(
            LauncherUpdateDownloadStatus.NetworkFailure,
            exception.Message);
    }

    private static LauncherUpdateProgress CreateProgress(long downloadedBytes, long? totalBytes, long startedAt)
    {
        var elapsedSeconds = Stopwatch.GetElapsedTime(startedAt).TotalSeconds;
        var bytesPerSecond = elapsedSeconds > 0
            ? (long)(downloadedBytes / elapsedSeconds)
            : 0;
        return new LauncherUpdateProgress(downloadedBytes, totalBytes, bytesPerSecond);
    }
}
