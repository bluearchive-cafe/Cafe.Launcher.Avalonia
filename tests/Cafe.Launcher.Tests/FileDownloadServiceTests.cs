using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class FileDownloadServiceTests : IDisposable
{
    private const string PrimaryHost = "primary.example.invalid";
    private const string BackupHost = "backup.example.invalid";
    private static readonly byte[] DefaultBytes = Encoding.UTF8.GetBytes("complete-content");

    private readonly TestDirectory tempDir = TestDirectory.Create();

    public void Dispose() => tempDir.Dispose();

    private string TempFilePath => Path.Combine(tempDir, "file.bin.tmp");

    private static HttpResponseMessage OkBytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static HttpResponseMessage PartialBytes(byte[] bytes, int from, int? headerFrom = null)
    {
        var content = new ByteArrayContent(bytes[from..]);
        content.Headers.ContentRange = new ContentRangeHeaderValue(headerFrom ?? from, bytes.Length - 1, bytes.Length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "404")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task DownloadAsync_WhenServerRespondsNonSuccess_ThrowsHttpRequestExceptionAfterAllRetries(
        HttpStatusCode statusCode, string expectedStatusText)
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(statusCode));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService().DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, "0"), CreateControl(transport), CancellationToken.None));

        Assert.Contains(expectedStatusText, ex.Message, StringComparison.Ordinal);
        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, transport.RequestedUris.Count);
        Assert.Equal(ExpectedHostSequence(), transport.RequestedUris.Select(u => u.Host).ToArray());
        Assert.Equal(DefaultBytes[..4], await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenConnectionTimesOut_RetriesAndResumesPartialFile()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var attempts = 0;
        using var transport = new StubDownloadTransport((_, _) => ++attempts == 1
            ? throw new TaskCanceledException("Connect timeout", new TimeoutException())
            : PartialBytes(DefaultBytes, 4));

        var outcome = await CreateService().DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, expectedHash), CreateControl(transport), CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(new long?[] { 4, 4 }, transport.RangeStarts);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenEveryRequestTimesOut_ExhaustsDomainsAndKeepsPartialFile()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, new byte[4]);
        using var transport = new StubDownloadTransport((_, _) => throw new TaskCanceledException("Header timeout", new TimeoutException()));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService().DownloadAsync(CreateRequest(targetPath, 16, "0"), CreateControl(transport), CancellationToken.None));

        Assert.IsType<TaskCanceledException>(ex.InnerException);
        Assert.Equal(ExpectedHostSequence(), transport.RequestedUris.Select(u => u.Host).ToArray());
        Assert.Equal(4, new FileInfo(targetPath).Length);
    }

    [Fact]
    public async Task DownloadAsync_WhenCallerCancelsBeforeHeaders_DoesNotRetryOrDeletePartialFile()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, new byte[4]);
        using var cts = new CancellationTokenSource();
        using var transport = new StubDownloadTransport((_, _) => { cts.Cancel(); throw new OperationCanceledException(cts.Token); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService().DownloadAsync(CreateRequest(targetPath, 16, "0"), CreateControl(transport), cts.Token));

        Assert.Single(transport.RequestedUris);
        Assert.Equal(4, new FileInfo(targetPath).Length);
    }

    [Fact]
    public async Task DownloadAsync_WhenCancelledMidStream_PropagatesCancellationAndKeepsPartialFile()
    {
        var targetPath = TempFilePath;
        const int deliveredBytes = 4;
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(ScriptedReadStream.StallingAfter(DefaultBytes, deliveredBytes))
        });
        using var cts = new CancellationTokenSource();
        var firstChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var downloadTask = CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, "0"),
            CreateControl(transport, progress: (_, _) => { firstChunk.TrySetResult(); return Task.CompletedTask; }),
            cts.Token);

        await firstChunk.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloadTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(DefaultBytes[..deliveredBytes], await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenBodyStallsAfterHeaders_ThrowsHttpRequestExceptionAfterAllRetries()
    {
        var targetPath = TempFilePath;
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(ScriptedReadStream.StallingAfter(DefaultBytes, deliveredBytes: 0))
        });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService(TimeSpan.FromMilliseconds(200)).DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, "0"), CreateControl(transport), CancellationToken.None));

        Assert.Contains("stalled", ex.Message, StringComparison.Ordinal);
        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, transport.RequestedUris.Count);
        Assert.True(File.Exists(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenBodyIsShorterThanDeclaredContentLength_FailsCrcCheckAndRemovesPartialFile()
    {
        var targetPath = TempFilePath;
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var resetCount = 0;
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(ScriptedReadStream.EndingAfter(DefaultBytes, deliveredBytes: 4)) { Headers = { ContentLength = DefaultBytes.Length } }
        });

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
            CancellationToken.None));

        Assert.Contains("CRC64 mismatch after all retries", ex.Message, StringComparison.Ordinal);
        Assert.Contains("file.bin", ex.Message, StringComparison.Ordinal);
        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, transport.RequestedUris.Count);
        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, resetCount);
        Assert.False(File.Exists(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenTemporaryFileExistsAndServerHonorsRange_AppendsFromExistingLength()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        using var transport = new StubDownloadTransport((_, _) => PartialBytes(DefaultBytes, 4));

        var outcome = await CreateService().DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, expectedHash), CreateControl(transport), CancellationToken.None);

        Assert.Single(transport.RequestedUris);
        Assert.Equal(new long?[] { 4 }, transport.RangeStarts);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
    }

    [Fact]
    public async Task DownloadAsync_WhenTransferVerified_ReturnsTransferredOutcomeWithComputedCrc64()
    {
        var targetPath = TempFilePath;
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));
        var pauseCount = 0;
        var progressTotal = 0L;
        var verificationProgress = new List<long>();

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport,
                pauseAwaiter: () => { pauseCount++; return Task.CompletedTask; },
                progress: (bytes, _) => { progressTotal += bytes; return Task.CompletedTask; }) with
            { ReportVerificationProgress = (bytes, _) => verificationProgress.Add(bytes) },
            CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Single(transport.RequestedUris);
        Assert.True(pauseCount >= 1);
        Assert.Equal(DefaultBytes.Length, progressTotal);
        Assert.Equal(0, verificationProgress[0]);
        Assert.Contains((long)DefaultBytes.Length, verificationProgress);
    }

    [Fact]
    public async Task DownloadAsync_WhenFreshMultiChunkDownloadCompletes_ComputesIncrementalCrcAcrossChunks()
    {
        var targetPath = Path.Combine(tempDir, "large.bin.tmp");
        var expectedBytes = Enumerable.Range(0, 300 * 1024 + 19).Select(i => (byte)((i * 17 + 5) & 0xFF)).ToArray();
        var expectedHash = await ComputeExpectedHashAsync(expectedBytes);
        using var transport = new StubDownloadTransport((_, _) => OkBytes(expectedBytes));
        var verificationProgress = new List<(long Read, long Total)>();

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, expectedBytes.Length, expectedHash),
            CreateControl(transport) with { ReportVerificationProgress = (read, total) => verificationProgress.Add((read, total)) },
            CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(targetPath));
        Assert.Equal((0L, expectedBytes.LongLength), verificationProgress[0]);
        Assert.Equal((expectedBytes.LongLength, expectedBytes.LongLength), verificationProgress[^1]);
    }

    [Fact]
    public async Task DownloadAsync_WhenTempFileAlreadyComplete_ReturnsAlreadyCompleteOutcomeWithoutTransfer()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes);
        using var transport = new StubDownloadTransport();

        var outcome = await CreateService().DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, "irrelevant-hash"), CreateControl(transport), CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.AlreadyComplete, outcome.Kind);
        Assert.Null(outcome.Crc64);
        Assert.Empty(transport.RequestedUris);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenTempFileExceedsExpectedSize_DeletesFileResetsProgressAndRestartsFromZero()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, [.. DefaultBytes, .. DefaultBytes]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var resetCount = 0;
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
            CancellationToken.None);

        Assert.Single(transport.RequestedUris);
        Assert.Null(transport.RangeStarts.Single());
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
        Assert.Equal(1, resetCount);
        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
    }

    [Fact]
    public async Task DownloadAsync_WhenResumedContentRangeIsInvalid_DiscardsTempFileAndRestartsFromFullDownload()
    {
        var targetPath = TempFilePath;
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        File.WriteAllBytes(targetPath, DefaultBytes[..4]);
        var resetCount = 0;
        var attempt = 0;
        using var transport = new StubDownloadTransport((_, _) => ++attempt == 1 ? PartialBytes(DefaultBytes, 4, headerFrom: 2) : OkBytes(DefaultBytes));

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
            CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Equal([4, null], transport.RangeStarts);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(1, resetCount);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenServerIgnoresRangeAndReturnsFullBody_RebuildsTempFileAndResetsProgressBeforeWriting()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));
        var events = new List<string>();
        var lengthAtReset = -1L;
        var reportedBytes = 0L;

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport,
                progress: (bytes, _) => { reportedBytes += bytes; events.Add("progress"); return Task.CompletedTask; },
                reset: _ => { events.Add("reset"); lengthAtReset = File.Exists(targetPath) ? new FileInfo(targetPath).Length : -1; return Task.CompletedTask; }),
            CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Single(transport.RequestedUris);
        Assert.Equal(new long?[] { 4 }, transport.RangeStarts);
        Assert.Equal("reset", events[0]);
        Assert.Equal(0, lengthAtReset);
        Assert.Equal(DefaultBytes.Length, reportedBytes);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenTempFileIsLockedDuringWrite_PropagatesIOExceptionWithoutRetryOrCleanup()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        using var transport = new StubDownloadTransport((_, _) => PartialBytes(DefaultBytes, 4));
        var resetCount = 0;

        using (new FileStream(targetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => CreateService().DownloadAsync(
                CreateRequest(targetPath, DefaultBytes.Length, "0"),
                CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
                CancellationToken.None));
        }

        Assert.Single(transport.RequestedUris);
        Assert.Equal(new long?[] { 4 }, transport.RangeStarts);
        Assert.Equal(0, resetCount);
        Assert.Equal(DefaultBytes[..4], await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenWriteIsDenied_PropagatesUnauthorizedAccessExceptionWithoutRetryOrCleanup()
    {
        var targetPath = TempFilePath;
        Directory.CreateDirectory(targetPath);
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));
        var resetCount = 0;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, "0"),
            CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
            CancellationToken.None));

        Assert.Single(transport.RequestedUris);
        Assert.Equal(0, resetCount);
        Assert.True(Directory.Exists(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenLocalVerificationHitsDiskFull_PropagatesIOExceptionForSessionMapping()
    {
        var targetPath = TempFilePath;
        const int diskFullHResult = unchecked((int)0x80070070);
        var diskFull = new IOException("There is not enough space on the disk.", diskFullHResult);
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));
        var resetCount = 0;

        var ex = await Assert.ThrowsAsync<IOException>(() => CreateService(crc64Service: new ThrowingCrc64Service(diskFull)).DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, "0"),
            CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }),
            CancellationToken.None));

        Assert.Same(diskFull, ex);
        Assert.Equal(diskFullHResult, ex.HResult);
        Assert.Single(transport.RequestedUris);
        Assert.Equal(0, resetCount);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenNetworkBodyReadBreaksMidStream_RetriesAndResumes()
    {
        var targetPath = TempFilePath;
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        const int deliveredBytes = 4;
        var attempt = 0;
        using var transport = new StubDownloadTransport((_, _) => ++attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(ScriptedReadStream.ThrowingAfter(DefaultBytes, deliveredBytes, new IOException("The response ended prematurely."))) }
            : PartialBytes(DefaultBytes, deliveredBytes));

        var outcome = await CreateService().DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, expectedHash), CreateControl(transport), CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(new long?[] { null, deliveredBytes }, transport.RangeStarts);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenFailureHasFakeIpDnsMarker_PropagatesImmediatelyWithoutRetry()
    {
        var targetPath = TempFilePath;
        var partialBytes = Encoding.UTF8.GetBytes("part");
        await File.WriteAllBytesAsync(targetPath, partialBytes);
        using var transport = new StubDownloadTransport((_, _) =>
        {
            var failure = new HttpRequestException("Connection refused on Fake-IP");
            failure.Data[RemoteHttpRequestService.FakeIpDnsDataKey] = true;
            throw failure;
        });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService().DownloadAsync(CreateRequest(targetPath, 16, "0"), CreateControl(transport), CancellationToken.None));

        Assert.True(RemoteHttpRequestService.HasFakeIpDnsMarker(ex));
        Assert.Single(transport.RequestedUris);
        Assert.Equal(partialBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenResumedBodyExceedsRemainingBytes_DiscardsPartialAndRetriesFromZero()
    {
        await File.WriteAllBytesAsync(TempFilePath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var progress = new List<long>();
        var attempts = 0;
        using var transport = new StubDownloadTransport((_, _) =>
        {
            if (++attempts > 1)
            {
                return OkBytes(DefaultBytes);
            }

            // Content-Range 匹配，未声明 Content-Length，只有逐块计数能识别超限。
            var content = new StreamContent(new SyntheticReadStream(DefaultBytes.Length, declaresLength: false));
            content.Headers.ContentRange = new ContentRangeHeaderValue(4, DefaultBytes.Length - 1, DefaultBytes.Length);
            return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
        });
        var control = CreateControl(transport,
            progress: (count, _) => { progress.Add(count); return Task.CompletedTask; },
            reset: _ => { progress.Add(0); return Task.CompletedTask; });

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(TempFilePath, DefaultBytes.Length, expectedHash), control, CancellationToken.None);

        Assert.Equal(DownloadOutcome.Transferred(expectedHash), outcome);
        Assert.Equal([4, null], transport.RangeStarts);
        Assert.Equal([0L, DefaultBytes.Length], progress);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(TempFilePath));
    }

    [Fact]
    public async Task DownloadAsync_WhenServerResponds416_DeletesTempFileResetsProgressAndRetriesFullDownload()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var resetCount = 0;
        var attempt = 0;
        using var transport = new StubDownloadTransport((_, _) => ++attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable)
            : OkBytes(DefaultBytes));
        var delays = new List<TimeSpan>();

        var outcome = await CreateService(retryDelayAsync: (d, ct) => { ct.ThrowIfCancellationRequested(); delays.Add(d); return Task.CompletedTask; })
            .DownloadAsync(CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
                CreateControl(transport, reset: _ => { resetCount++; return Task.CompletedTask; }), CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal([4, null], transport.RangeStarts);
        Assert.Equal(1, resetCount);
        Assert.Equal([TimeSpan.FromMilliseconds(100)], delays);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenRetriesFailConsecutively_AppliesBoundedIncreasingBackoffBetweenAttempts()
    {
        var delays = new List<TimeSpan>();
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            CreateService(retryDelayAsync: (d, ct) => { ct.ThrowIfCancellationRequested(); delays.Add(d); return Task.CompletedTask; })
                .DownloadAsync(CreateRequest(TempFilePath, 16, "0"), CreateControl(transport), CancellationToken.None));

        Assert.Equal(FileDownloadService.RetryDomainOrder.Length, transport.RequestedUris.Count);
        Assert.Equal([100, 200, 400, 800, 1000, 1000, 1000, 1000, 1000], delays.Select(d => (int)d.TotalMilliseconds).ToArray());
    }

    [Fact]
    public async Task DownloadAsync_WhenCancelledDuringRetryBackoff_InterruptsDelayImmediatelyWithoutNextAttempt()
    {
        var backoffEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var downloadTask = CreateService(retryDelayAsync: (_, ct) => { backoffEntered.TrySetResult(); return Task.Delay(Timeout.InfiniteTimeSpan, ct); })
            .DownloadAsync(CreateRequest(TempFilePath, 16, "0"), CreateControl(transport), cts.Token);

        await backoffEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloadTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(transport.RequestedUris);
    }

    [Theory]
    [InlineData(4, 16, 4)]
    [InlineData(16, 16, 16)]
    [InlineData(20, 16, 0)]
    [InlineData(4, 0, 0)]
    [InlineData(-1, 16, 0)]
    public void GetExistingDownloadedSize_ReturnsExpectedLength(int existingBytes, long expectedSize, long expectedResult)
    {
        var path = existingBytes >= 0 ? TempFilePath : Path.Combine(tempDir, "missing.bin.tmp");
        if (existingBytes >= 0) File.WriteAllBytes(path, new byte[existingBytes]);
        Assert.Equal(expectedResult, CreateService().GetExistingDownloadedSize(path, expectedSize));
    }

    private static FileDownloadService CreateService(
        TimeSpan? idleReadTimeout = null,
        ICrc64Service? crc64Service = null,
        Func<TimeSpan, CancellationToken, Task>? retryDelayAsync = null) => new(
        crc64Service ?? new Crc64Service(),
        new LocalDiagnostics(),
        idleReadTimeout,
        retryDelayAsync ?? (static (_, ct) => { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }));

    private sealed class ThrowingCrc64Service(Exception failure) : ICrc64Service
    {
        public Task<string> ComputeFileAsync(string filePath, Action<int>? progress = null, CancellationToken cancellationToken = default) => Task.FromException<string>(failure);
        public Task<string> ComputeFileAsync(string filePath, Action<int>? progress, Action<long, long>? byteProgress, CancellationToken cancellationToken) => Task.FromException<string>(failure);
    }

    private async Task<string> ComputeExpectedHashAsync(byte[] content)
    {
        var hashPath = Path.Combine(tempDir, "hash-source.bin");
        await File.WriteAllBytesAsync(hashPath, content);
        return await new Crc64Service().ComputeFileAsync(hashPath);
    }

    private static FileDownloadRequest CreateRequest(string targetTempPath, long expectedSize, string expectedHash) => new(
        targetTempPath, new CdnConfigResponse { PrimaryCdn = $"https://{PrimaryHost}", BackUpCdn = $"https://{BackupHost}" },
        "source", expectedSize, expectedHash, "file.bin");

    private static FileDownloadOperationControl CreateControl(
        StubDownloadTransport transport,
        Func<Task>? pauseAwaiter = null,
        Func<long, CancellationToken, Task>? progress = null,
        Func<CancellationToken, Task>? reset = null) => new(
        transport,
        pauseAwaiter ?? (static () => Task.CompletedTask),
        progress ?? (static (_, _) => Task.CompletedTask),
        reset ?? (static _ => Task.CompletedTask));

    private static string[] ExpectedHostSequence() =>
        FileDownloadService.RetryDomainOrder.Select(t => t == 0 ? BackupHost : PrimaryHost).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DownloadAsync_WhenEmptyFileGetsNonemptyBody_WritesNoBytes(bool declaresLength)
    {
        var emptyHash = await ComputeExpectedHashAsync([]);
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = declaresLength
                ? new ByteArrayContent(DefaultBytes)
                : new StreamContent(new SyntheticReadStream(DefaultBytes.Length, declaresLength: false))
        });
        long written = 0;
        var control = CreateControl(transport, progress: (count, _) =>
        {
            written += count;
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => CreateService().DownloadAsync(
            CreateRequest(TempFilePath, 0, emptyHash), control, CancellationToken.None));
        Assert.Equal(0, written);
        Assert.False(File.Exists(TempFilePath));
    }

    [Fact]
    public async Task DownloadAsync_WhenExpectedSizeIsNegative_RejectsBeforeRequestOrDiskWrite()
    {
        using var transport = new StubDownloadTransport((_, _) => OkBytes(DefaultBytes));
        await Assert.ThrowsAsync<InvalidDataException>(() => CreateService().DownloadAsync(
            CreateRequest(TempFilePath, -1, "0"), CreateControl(transport), CancellationToken.None));
        Assert.Empty(transport.RequestedUris);
        Assert.False(File.Exists(TempFilePath));
    }

    [Fact]
    public async Task DownloadAsync_WhenOpeningResponseStreamThrowsHttpIOException_RetriesAndResumes()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        var expectedHash = await ComputeExpectedHashAsync(DefaultBytes);
        var attempt = 0;
        using var transport = new StubDownloadTransport((_, _) => ++attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ThrowingStreamHttpContent(
                    () => new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely."),
                    contentRange: new ContentRangeHeaderValue(4, DefaultBytes.Length - 1, DefaultBytes.Length))
            }
            : PartialBytes(DefaultBytes, 4));

        var outcome = await CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, expectedHash),
            CreateControl(transport),
            CancellationToken.None);

        Assert.Equal(DownloadOutcomeKind.Transferred, outcome.Kind);
        Assert.Equal(expectedHash, outcome.Crc64);
        Assert.Equal(2, transport.RequestedUris.Count);
        Assert.Equal(new long?[] { 4, 4 }, transport.RangeStarts);
        Assert.Equal(DefaultBytes, await File.ReadAllBytesAsync(targetPath));
    }

    [Fact]
    public async Task DownloadAsync_WhenOpeningResponseStreamAlwaysThrowsHttpIOException_ExhaustsCdnRetryOrderAndKeepsPartialFile()
    {
        var targetPath = TempFilePath;
        await File.WriteAllBytesAsync(targetPath, DefaultBytes[..4]);
        using var transport = new StubDownloadTransport((_, _) => new HttpResponseMessage(HttpStatusCode.PartialContent)
        {
            Content = new ThrowingStreamHttpContent(
                () => new HttpIOException(HttpRequestError.ResponseEnded, "HTTP/2 stream reset."),
                contentRange: new ContentRangeHeaderValue(4, DefaultBytes.Length - 1, DefaultBytes.Length))
        });

        await Assert.ThrowsAsync<HttpIOException>(() => CreateService().DownloadAsync(
            CreateRequest(targetPath, DefaultBytes.Length, "0"),
            CreateControl(transport),
            CancellationToken.None));

        Assert.Equal(ExpectedHostSequence(), transport.RequestedUris.Select(u => u.Host).ToArray());
        Assert.Equal(DefaultBytes[..4], await File.ReadAllBytesAsync(targetPath));
    }

    private sealed class ThrowingStreamHttpContent : HttpContent
    {
        private readonly Func<Exception> exceptionFactory;

        public ThrowingStreamHttpContent(Func<Exception> exceptionFactory, ContentRangeHeaderValue? contentRange = null)
        {
            this.exceptionFactory = exceptionFactory;
            if (contentRange is not null)
            {
                Headers.ContentRange = contentRange;
            }
        }

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromException<Stream>(exceptionFactory());

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task DownloadAsync_WhenEmptyFileGetsEmptyBody_ReplacesOversizedTempAndVerifiesHash()
    {
        await File.WriteAllBytesAsync(TempFilePath, DefaultBytes);
        var emptyHash = await ComputeExpectedHashAsync([]);
        using var transport = new StubDownloadTransport((_, _) => OkBytes([]));
        var outcome = await CreateService().DownloadAsync(
            CreateRequest(TempFilePath, 0, emptyHash), CreateControl(transport), CancellationToken.None);

        Assert.Equal(DownloadOutcome.Transferred(emptyHash), outcome);
        Assert.Empty(await File.ReadAllBytesAsync(TempFilePath));
        Assert.Null(Assert.Single(transport.RangeStarts));
    }
}
