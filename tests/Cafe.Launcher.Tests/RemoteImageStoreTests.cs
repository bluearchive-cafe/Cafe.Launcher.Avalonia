using System.Text.Json.Serialization.Metadata;
﻿using System.Net;
using System.Net.Http;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class RemoteImageStoreTests : IDisposable
{
    private readonly TestDirectory rootDir = TestDirectory.Create();
    private readonly string tempDir;

    public RemoteImageStoreTests()
    {
        // 缓存目录由数据根派生（<root>/image-cache）：把测试工作目录取成派生结果，
        // 于是用例仍按"文件就落在 tempDir 下"断言。
        tempDir = Path.Combine(rootDir, LauncherDataRoot.ImageCacheFolderName);
        Directory.CreateDirectory(tempDir);
    }

    [Fact]
    public void CleanupExpiredEntries_WhenEntriesExceedLifetime_DeletesExpiredAndKeepsFresh()
    {
        // 守卫（缓存清扫）：.cache/.remote/遗留 .tmp 三类文件超过生命周期即删除，
        // 新鲜文件保留。生产路径在构造时后台清扫一次，测试直接驱动确定性重载。
        var now = DateTimeOffset.UtcNow;
        var expiredCache = Path.Combine(tempDir, "expired.cache");
        var freshCache = Path.Combine(tempDir, "fresh.cache");
        var expiredRemote = Path.Combine(tempDir, "expired.remote");
        var staleTemp = Path.Combine(tempDir, "crashed.download.tmp");
        File.WriteAllText(expiredCache, "x");
        File.WriteAllText(freshCache, "x");
        File.WriteAllText(expiredRemote, "x");
        File.WriteAllText(staleTemp, "x");
        var expiredTime = (now - RemoteImageStore.CacheEntryLifetime - TimeSpan.FromHours(1)).UtcDateTime;
        File.SetLastWriteTimeUtc(expiredCache, expiredTime);
        File.SetLastWriteTimeUtc(expiredRemote, expiredTime);
        File.SetLastWriteTimeUtc(staleTemp, expiredTime);
        using var service = CreateService(null);

        service.CleanupExpiredEntries(now);

        Assert.False(File.Exists(expiredCache));
        Assert.False(File.Exists(expiredRemote));
        Assert.False(File.Exists(staleTemp));
        Assert.True(File.Exists(freshCache));
    }

    [Fact]
    public async Task Dispose_TracksAndCompletesBackgroundCleanupTask()
    {
        var service = CreateService(null);
        var cleanupTask = service.CleanupTask;

        service.Dispose();

        await cleanupTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(cleanupTask.IsCompleted);
    }

    [Fact]
    public async Task GetCachedPathAsync_WhenCacheHashMatches_ReturnsCachedPath()
    {
        var bytes = "cached-image"u8.ToArray();
        var hash = await ComputeHashAsync(bytes);
        var cachePath = Path.Combine(tempDir, $"{hash}.cache");
        await File.WriteAllBytesAsync(cachePath, bytes);
        using var service = CreateService(null);

        var result = await service.GetCachedPathAsync(hash);

        Assert.Equal(cachePath, result);
    }

    [Fact]
    public async Task GetCachedPathAsync_WhenCacheHashDoesNotMatch_DeletesCachedFile()
    {
        var expectedHash = await ComputeHashAsync("expected"u8.ToArray());
        var cachePath = Path.Combine(tempDir, $"{expectedHash}.cache");
        await File.WriteAllBytesAsync(cachePath, "actual"u8.ToArray());
        using var service = CreateService(null);

        var result = await service.GetCachedPathAsync(expectedHash);

        Assert.Null(result);
        Assert.False(File.Exists(cachePath));
    }

    [Fact]
    public async Task CacheImageAsync_WhenConcurrentCallsUseSameHash_DownloadsOnce()
    {
        var bytes = "downloaded-image"u8.ToArray();
        var hash = await ComputeHashAsync(bytes);
        var transport = new StubRemoteHttpTransport(_ => bytes);
        using var service = CreateServiceWithTransport(transport);

        var results = await Task.WhenAll(
            service.CacheImageAsync("https://images.example.invalid/a.png", hash),
            service.CacheImageAsync("https://images.example.invalid/a.png", hash));

        Assert.Single(transport.RequestedUris);
        Assert.Equal(results[0], results[1]);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(results[0]));
    }

    [Fact]
    public async Task GetCachedOrDownloadImageBytesAsync_WhenUrlIsRequestedTwice_ReusesDiskCache()
    {
        var bytes = "remote-banner"u8.ToArray();
        var transport = new StubRemoteHttpTransport(_ => bytes);
        using var service = CreateServiceWithTransport(transport);

        var first = await service.GetCachedOrDownloadImageBytesAsync(
            "https://images.example.invalid/banner.png");
        var second = await service.GetCachedOrDownloadImageBytesAsync(
            "https://images.example.invalid/banner.png");

        Assert.Equal(bytes, first);
        Assert.Equal(bytes, second);
        Assert.Single(transport.RequestedUris);
    }

    [Theory]
    [InlineData("../hash")]
    [InlineData("folder/hash")]
    [InlineData("folder\\hash")]
    [InlineData("C:evil")]
    [InlineData("evil:stream")]
    [InlineData("C:\\evil")]
    public async Task CacheImageAsync_WhenHashContainsPathSyntax_Throws(string hash)
    {
        using var service = CreateService(null);

        Assert.Null(service.GetCachedPath(hash));
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CacheImageAsync("https://images.example.invalid/a.png", hash));
    }

    [Fact]
    public async Task CacheImageAsync_WhenDownloadedHashDoesNotMatch_RemovesTemporaryFile()
    {
        var expectedHash = await ComputeHashAsync("expected"u8.ToArray());
        using var service = CreateService(_ => "actual"u8.ToArray());

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CacheImageAsync(
                "https://images.example.invalid/a.png",
                expectedHash));

        Assert.Empty(Directory.EnumerateFiles(tempDir, "*.tmp"));
        Assert.False(File.Exists(Path.Combine(tempDir, $"{expectedHash}.cache")));
    }

    [Fact]
    public async Task GetImageBytesAsync_WhenContentLengthExceedsLimit_Throws()
    {
        var oversized = new byte[25 * 1024 * 1024 + 1];
        using var service = CreateService(_ => oversized);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.GetImageBytesAsync("https://images.example.invalid/a.png"));
    }

    [Fact]
    public async Task GetImageBytesAsync_WhenStreamExceedsLimit_Throws()
    {
        using var service = CreateServiceWithTransport(new UnknownLengthTransport());

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.GetImageBytesAsync("https://images.example.invalid/a.png"));
    }

    [Fact]
    public async Task GetImageBytesAsync_WhenResponseIsFailure_Throws()
    {
        using var service = CreateService(
            _ => new HttpRequestException("bad gateway", null, HttpStatusCode.BadGateway));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.GetImageBytesAsync("https://images.example.invalid/a.png"));
    }

    [Fact]
    public async Task GetImageBytesAsync_WhenCanceled_PropagatesCancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var service = CreateService(_ => new OperationCanceledException("canceled"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetImageBytesAsync(
                "https://images.example.invalid/a.png",
                cts.Token));
    }

    [Fact]
    public void ExtractBytes_WhenBufferMatchesStreamLength_ReusesUnderlyingArrayWithoutCopy()
    {
        var payload = "exact-size-image"u8.ToArray();
        using var stream = new MemoryStream(payload.Length);
        stream.Write(payload, 0, payload.Length);
        Assert.True(stream.TryGetBuffer(out var segment));

        var extracted = RemoteImageStore.ExtractBytes(stream);

        Assert.Same(segment.Array, extracted);
        Assert.Equal(payload, extracted);
    }

    [Fact]
    public void ExtractBytes_WhenBufferExceedsStreamLength_ReturnsTrimmedCopy()
    {
        var payload = "small"u8.ToArray();
        using var stream = new MemoryStream(64);
        stream.Write(payload, 0, payload.Length);

        var extracted = RemoteImageStore.ExtractBytes(stream);

        Assert.Equal(payload, extracted);
        Assert.Equal(payload.Length, extracted.Length);
    }

    private RemoteImageStore CreateService(Func<Uri, object?>? responder) =>
        new(new StubRemoteHttpTransport(responder), new Crc64Service(), TestDataRoot.ForDirectory(rootDir));

    private RemoteImageStore CreateServiceWithTransport(IRemoteHttpTransport transport) =>
        new(transport, new Crc64Service(), TestDataRoot.ForDirectory(rootDir));

    private async Task<string> ComputeHashAsync(byte[] bytes)
    {
        var path = Path.Combine(tempDir, $"{Guid.NewGuid():N}.bin");
        await File.WriteAllBytesAsync(path, bytes);
        return await new Crc64Service().ComputeFileAsync(path);
    }

    public void Dispose()
    {
        rootDir.Dispose();
    }

    /// <summary>声明长度缺失、纯累计超限的响应体：声明长度守卫放行后由累计守卫兜住。</summary>
    private sealed class UnknownLengthTransport : IRemoteHttpTransport
    {
        public Task<T?> GetJsonAsync<T>(
            Uri uri,
            JsonTypeInfo<T> jsonTypeInfo,
            RemoteRequestOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RemoteBody> GetStreamAsync(
            Uri uri,
            RemoteRequestOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new RemoteBody(
                new SyntheticReadStream(25 * 1024 * 1024 + 1),
                DeclaredContentLength: null));
    }
}
