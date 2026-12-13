using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 远程图片存储：按 CRC64 或 URL 键落盘缓存，并负责下载、新鲜度判定、按键串行与过期清理。
/// 对齐原 Electron 启动器的 IndexedDB 图片缓存。
/// </summary>
internal sealed class RemoteImageStore : IRemoteImageStore
{
    private const int MaxImageBytes = 25 * 1024 * 1024;
    private static readonly TimeSpan RemoteImageCacheLifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Entries older than this are swept once at startup. CRC-keyed .cache files and
    /// URL-keyed .remote files have no other eviction — the 24h freshness window only
    /// controls .remote reuse, not the file itself — so the sweep bounds disk growth
    /// for long-lived installs; anything evicted is simply re-downloaded when needed.
    /// Leftover .tmp files from crashed downloads age out the same way.
    /// </summary>
    internal static readonly TimeSpan CacheEntryLifetime = TimeSpan.FromDays(30);

    private readonly string cacheDir;
    private readonly string launcherVersion;
    private readonly IRemoteHttpTransport transport;
    private readonly ICrc64Service crc64Service;
    private readonly ILauncherDiagnostics? diagnostics;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> cacheLocks =
        new(StringComparer.Ordinal);
    private bool disposed;

    public RemoteImageStore(
        IRemoteHttpTransport transport,
        ICrc64Service crc64Service,
        LauncherDataRoot dataRoot,
        ILauncherDiagnostics? diagnostics = null,
        LauncherBuildIdentity? buildIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.transport = transport;
        this.crc64Service = crc64Service;
        this.diagnostics = diagnostics;
        launcherVersion = buildIdentity?.LauncherVersion ?? "";
        this.cacheDir = dataRoot.ImageCacheDirectory;
        try
        {
            Directory.CreateDirectory(cacheDir);
        }
        catch (Exception ex) when (StorageFailure.IsRecoverable(ex))
        {
            // Cache directory is non-critical — log and continue without caching
            diagnostics?.LogMessage(LogEntrySeverity.Warn, "ImageCache", $"failed to create cache directory: {ex.Message}");
        }

        _ = Task.Run(CleanupExpiredEntries);
    }

    /// <summary>
    /// 纵深防御：只允许纯单段安全缓存键（ASCII 字母/数字/连字符/下划线），拒绝冒号、路径分隔符、
    /// 穿越序列与任何根路径语法，并二次断言解析结果严格位于缓存目录下。
    /// 查询与写入两侧共用这一处判据，只有「怎么反应」不同（查不到即未命中，写入则拒绝入参）。
    /// </summary>
    private static bool IsUnsafeCacheKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || Path.IsPathRooted(key))
        {
            return true;
        }

        foreach (var ch in key)
        {
            var isSafe = char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_';
            if (!isSafe)
            {
                return true;
            }
        }

        return false;
    }

    private bool TryResolveCachePath(string crc64Hash, out string cachePath)
    {
        cachePath = string.Empty;
        if (IsUnsafeCacheKey(crc64Hash))
        {
            return false;
        }

        var candidate = Path.Combine(cacheDir, $"{crc64Hash}.cache");
        if (!DirectoryTreeDeleter.IsUnder(candidate, cacheDir))
        {
            return false;
        }

        cachePath = candidate;
        return true;
    }

    /// <summary>
    /// Returns the cached file path if a cached copy exists for the given CRC64 hash.
    /// </summary>
    public string? GetCachedPath(string crc64Hash)
    {
        if (!TryResolveCachePath(crc64Hash, out var cachePath))
            return null;
        return File.Exists(cachePath) ? cachePath : null;
    }

    public async Task<string?> GetCachedPathAsync(string crc64Hash, CancellationToken ct = default)
    {
        var cachePath = GetCachedPath(crc64Hash);
        if (cachePath is null)
        {
            return null;
        }

        var actual = await crc64Service.ComputeFileAsync(cachePath, null, ct).ConfigureAwait(false);
        if (string.Equals(actual, crc64Hash, StringComparison.OrdinalIgnoreCase))
        {
            return cachePath;
        }

        FileCleanup.TryDelete(cachePath);
        return null;
    }

    /// <summary>
    /// Downloads an image from the given URL and caches it under the CRC64 hash.
    /// Returns the local file path. The proxy mode resolves from launcher settings
    /// via the transport.
    /// </summary>
    public Task<string> CacheImageAsync(string url, string crc64Hash, CancellationToken ct = default)
    {
        return CacheImageAsync(url, crc64Hash, ResolvedModeOptions(), ct);
    }

    private async Task<string> CacheImageAsync(
        string url,
        string crc64Hash,
        RemoteRequestOptions options,
        CancellationToken ct)
    {
        if (!TryResolveCachePath(crc64Hash, out var cachePath))
            throw new ArgumentException("CRC64 hash contains invalid characters.", nameof(crc64Hash));

        var cacheLock = cacheLocks.GetOrAdd(crc64Hash, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(cachePath))
            {
                return cachePath;
            }

            var bytes = await GetImageBytesAsync(new Uri(url), options, ct).ConfigureAwait(false);
            await WriteCacheFileAsync(cachePath, bytes, crc64Hash, ct).ConfigureAwait(false);
            return cachePath;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    /// <summary>
    /// Returns a URL-keyed image cache entry when it is still fresh, otherwise downloads and
    /// persists a new copy. Use this when the remote payload does not provide a content hash.
    /// The proxy mode resolves from launcher settings via the transport.
    /// </summary>
    public async Task<byte[]> GetCachedOrDownloadImageBytesAsync(
        string url,
        CancellationToken ct = default)
    {
        var cacheKey = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        var cachePath = Path.Combine(cacheDir, $"{cacheKey}.remote");
        var cacheLock = cacheLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await cacheLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(cachePath)
                && DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) <= RemoteImageCacheLifetime)
            {
                try
                {
                    return await File.ReadAllBytesAsync(cachePath, ct).ConfigureAwait(false);
                }
                catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
                {
                    FileCleanup.TryDelete(cachePath);
                }
            }

            var bytes = await GetImageBytesAsync(new Uri(url), ResolvedModeOptions(), ct).ConfigureAwait(false);
            try
            {
                await WriteCacheFileAsync(cachePath, bytes, null, ct).ConfigureAwait(false);
            }
            catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
            {
                // A cache write is optional: callers can still render the downloaded image.
                // 豁免：缓存写入是可选优化，失败时调用方仍可直接渲染下载内容。
                System.Diagnostics.Debug.WriteLine(
                    $"RemoteImageStore: failed to cache remote image: {exception.Message}");
            }

            return bytes;
        }
        finally
        {
            cacheLock.Release();
        }
    }

    /// <summary>
    /// Downloads the image bytes directly, pinning a direct connection: callers
    /// of this overload deliberately bypass the settings-resolved proxy mode.
    /// </summary>
    public Task<byte[]> GetImageBytesAsync(string url, CancellationToken ct = default)
    {
        return GetImageBytesAsync(new Uri(url), DirectModeOptions(), ct);
    }

    private async Task<byte[]> GetImageBytesAsync(
        Uri uri,
        RemoteRequestOptions options,
        CancellationToken ct)
    {
        var remote = await transport.GetStreamAsync(uri, options, ct).ConfigureAwait(false);
        using var input = remote.Content;

        MemoryStream output;
        try
        {
            // 停顿预算由传输层的流包装承担：每次读取都有空闲上限，
            // 静默断流会以 HttpRequestException 浮出而不是永久挂起。
            output = await RemoteBodyReader.ReadAllAsync(
                (chunk, token) => input.ReadAsync(chunk.AsMemory(), token).AsTask(),
                MaxImageBytes,
                remote.DeclaredContentLength,
                ct).ConfigureAwait(false);
        }
        catch (RemoteBodyTooLargeException)
        {
            throw new InvalidDataException("Image response is too large.");
        }

        using (output)
        {
            return ExtractBytes(output);
        }
    }

    /// <summary>
    /// 当 <see cref="MemoryStream"/> 的底层数组恰好与已写入字节完全对齐（如按声明的
    /// Content-Length 预分配并恰好写满）时直接复用该数组，避免 <see cref="MemoryStream.ToArray"/>
    /// 再做一次整块拷贝。
    /// </summary>
    internal static byte[] ExtractBytes(MemoryStream stream)
    {
        if (stream.TryGetBuffer(out var segment)
            && segment.Array is not null
            && segment.Offset == 0
            && segment.Count == segment.Array.Length)
        {
            return segment.Array;
        }

        return stream.ToArray();
    }

    private RemoteRequestOptions ResolvedModeOptions() => new()
    {
        Timeout = RequestTimeout,
        TotalBodyTimeout = RequestTimeout,
        ConfigureRequest = ConfigureImageRequest
    };

    private RemoteRequestOptions DirectModeOptions() => new()
    {
        ProxyMode = ProxyModes.Direct,
        Timeout = RequestTimeout,
        TotalBodyTimeout = RequestTimeout,
        ConfigureRequest = ConfigureImageRequest
    };

    private void ConfigureImageRequest(HttpRequestMessage request) =>
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            LauncherUserAgent.CreateWithRuntimeSuffix(launcherVersion));

    /// <summary>
    /// 通过临时文件写入再替换目标：中途失败不会留下半个缓存文件。给了
    /// <paramref name="expectedCrc64"/> 时先校验临时文件，避免坏内容顶掉可用缓存。
    /// 临时文件无论成败都清理。
    /// </summary>
    private async Task WriteCacheFileAsync(
        string cachePath,
        byte[] bytes,
        string? expectedCrc64,
        CancellationToken ct)
    {
        var tempPath = $"{cachePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
            if (expectedCrc64 is not null)
            {
                var actual = await crc64Service.ComputeFileAsync(tempPath, null, ct).ConfigureAwait(false);
                if (!string.Equals(actual, expectedCrc64, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Image CRC64 mismatch. Expected {expectedCrc64}, actual {actual}.");
                }
            }

            File.Move(tempPath, cachePath, overwrite: true);
        }
        finally
        {
            FileCleanup.TryDelete(tempPath);
        }
    }

    private void CleanupExpiredEntries() => CleanupExpiredEntries(DateTimeOffset.UtcNow);

    /// <summary>
    /// Deletes cache entries whose last write precedes <see cref="CacheEntryLifetime"/>
    /// relative to <paramref name="utcNow"/>. Individual failures are ignored — a file
    /// concurrently in use simply survives until the next sweep.
    /// </summary>
    internal void CleanupExpiredEntries(DateTimeOffset utcNow)
    {
        var expiryThreshold = utcNow - CacheEntryLifetime;
        try
        {
            foreach (var pattern in new[] { "*.cache", "*.remote", "*.tmp" })
            {
                foreach (var file in Directory.EnumerateFiles(cacheDir, pattern))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < expiryThreshold)
                        {
                            File.Delete(file);
                        }
                    }
                    catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
                    {
                        // 单个文件失败不阻塞其余清理（可能正被并发读取）。
                    }
                }
            }
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            diagnostics?.LogMessage(LogEntrySeverity.Warn, "ImageCache", $"cache sweep failed: {exception.Message}");
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;

        foreach (var semaphore in cacheLocks.Values)
        {
            semaphore.Dispose();
        }

        cacheLocks.Clear();
        GC.SuppressFinalize(this);
    }
}
