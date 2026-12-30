using System.Security.Cryptography;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class LauncherUpdateDownloaderTests
{
    private const string MirrorHost = "download.cafe-launcher.saibamidori.com";
    private static readonly byte[] PackageBytes = Encoding.UTF8.GetBytes("cafe launcher package payload");
    private static readonly string PackageSha = Sha256(PackageBytes);

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task DownloadAndVerifyAsync_WhenDigestMatches_WritesDestinationAndRemovesPart(bool overwriteExisting)
    {
        using var directory = TestDirectory.Create();
        var destination = Path.Combine(directory, "pkg.zip");
        if (overwriteExisting)
        {
            await System.IO.File.WriteAllTextAsync(destination, "old", TestContext.Current.CancellationToken);
        }

        var result = await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => PackageBytes))
            .DownloadAndVerifyAsync(PackageFile(), PackageSha, destination, progress: null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(destination, result.FilePath);
        Assert.Equal(PackageBytes, await System.IO.File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.False(System.IO.File.Exists(destination + ".part"));
    }

    [Theory]
    [InlineData("mismatch", nameof(LauncherUpdateDownloadStatus.ChecksumMismatch))]
    [InlineData("http", nameof(LauncherUpdateDownloadStatus.NetworkFailure))]
    [InlineData("shape", nameof(LauncherUpdateDownloadStatus.NetworkFailure))]
    [InlineData("blocked", nameof(LauncherUpdateDownloadStatus.UrlRejected))]
    public async Task DownloadAndVerifyAsync_WhenVerificationOrTransportFails_ReturnsExpectedStatusAndCleansUp(
        string failureKind, string expectedStatusName)
    {
        using var directory = TestDirectory.Create();
        var destination = Path.Combine(directory, "pkg.zip");
        object responderOutcome = failureKind switch
        {
            "mismatch" => PackageBytes,
            "http" => new HttpRequestException("boom"),
            "shape" => new InvalidOperationException("rejected"),
            "blocked" => BlockedAddressRejection(),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind))
        };

        var result = await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => responderOutcome))
            .DownloadAndVerifyAsync(PackageFile(), new string('0', 64), destination, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(Enum.Parse<LauncherUpdateDownloadStatus>(expectedStatusName), result.Status);
        Assert.False(System.IO.File.Exists(destination));
        Assert.False(System.IO.File.Exists(destination + ".part"));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_WhenMirrorUrlIsPresent_PrefersMirror()
    {
        using var directory = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(uri =>
            uri.Host == MirrorHost ? PackageBytes : throw new HttpRequestException("GitHub should not be used."));

        var result = await new LauncherUpdateDownloader(transport).DownloadAndVerifyAsync(
            PackageFile(withMirror: true), PackageSha, Path.Combine(directory, "pkg.zip"), progress: null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(MirrorHost, Assert.Single(transport.RequestedUris).Host);
    }

    [Theory]
    [InlineData("http"), InlineData("io"), InlineData("corrupt")]
    public async Task DownloadAndVerifyAsync_WhenMirrorFailsOrCorrupts_FallsBackToGitHub(string mirrorFailure)
    {
        using var directory = TestDirectory.Create();
        var destination = Path.Combine(directory, "pkg.zip");
        var transport = new StubRemoteHttpTransport(uri => uri.Host != MirrorHost
            ? PackageBytes
            : mirrorFailure switch
            {
                "http" => new HttpRequestException("mirror unavailable"),
                "io" => new RemoteBody(
                    ScriptedReadStream.ThrowingAfter([], 0, new HttpIOException(HttpRequestError.ResponseEnded, "premature EOF")),
                    PackageBytes.LongLength),
                "corrupt" => Encoding.UTF8.GetBytes("corrupted mirror payload"),
                _ => throw new ArgumentOutOfRangeException(nameof(mirrorFailure))
            });

        var result = await new LauncherUpdateDownloader(transport)
            .DownloadAndVerifyAsync(PackageFile(withMirror: true), PackageSha, destination, progress: null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal([MirrorHost, "github.com"], transport.RequestedUris.Select(uri => uri.Host));
        Assert.Equal(PackageBytes, await System.IO.File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.False(System.IO.File.Exists(destination + ".part"));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_WhenCancelled_ReturnsCancelled()
    {
        using var directory = TestDirectory.Create();
        var destination = Path.Combine(directory, "pkg.zip");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var result = await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => PackageBytes))
            .DownloadAndVerifyAsync(PackageFile(), PackageSha, destination, progress: null, cts.Token);

        Assert.Equal(LauncherUpdateDownloadStatus.Cancelled, result.Status);
        Assert.False(System.IO.File.Exists(destination));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_ReportsProgressAtLeastOnce()
    {
        using var directory = TestDirectory.Create();
        var progress = new RecordingProgress();
        await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => PackageBytes))
            .DownloadAndVerifyAsync(PackageFile(), PackageSha, Path.Combine(directory, "pkg.zip"), progress, TestContext.Current.CancellationToken);

        Assert.NotEmpty(progress.Reports);
        Assert.Equal(PackageBytes.Length, progress.Reports[^1].DownloadedBytes);
        Assert.True(progress.Reports[^1].BytesPerSecond > 0);
    }

    [Theory]
    [InlineData(false), InlineData(true)]
    public async Task ReadTextAsync_WhenBodyIsReadable_ReturnsText(bool asyncOnlyStream)
    {
        object outcome = asyncOnlyStream
            ? new RemoteBody(new AsyncOnlyReadStream(Encoding.UTF8.GetBytes("hash  name")), 10)
            : "hash  name";
        var text = await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => outcome))
            .ReadTextAsync(PackageFile(), TestContext.Current.CancellationToken);

        Assert.Equal("hash  name", text);
    }

    [Fact]
    public async Task ReadTextAsync_WhenTransportThrowsHttp_PropagatesFailure()
    {
        var downloader = new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => new HttpRequestException("boom")));
        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => downloader.ReadTextAsync(PackageFile(), TestContext.Current.CancellationToken));
        Assert.Equal("boom", exception.Message);
    }

    [Fact]
    public async Task ReadTextAsync_WhenMirrorFails_FallsBackToGitHub()
    {
        var transport = new StubRemoteHttpTransport(uri =>
            uri.Host == "github.com" ? "hash  name" : new HttpRequestException("mirror unavailable"));

        var text = await new LauncherUpdateDownloader(transport)
            .ReadTextAsync(PackageFile(withMirror: true), TestContext.Current.CancellationToken);

        Assert.Equal("hash  name", text);
        Assert.Equal(2, transport.RequestedUris.Count);
    }

    [Theory]
    [InlineData(0, true), InlineData(1, false)]
    public async Task ReadTextAsync_EnforcesMaxTextAssetBytesCap(int extraBytes, bool expectText)
    {
        var payload = new string('a', LauncherUpdateDownloader.MaxTextAssetBytes + extraBytes);
        var text = await new LauncherUpdateDownloader(new StubRemoteHttpTransport(_ => payload))
            .ReadTextAsync(PackageFile(), TestContext.Current.CancellationToken);

        Assert.Equal(expectText ? payload : null, text);
    }

    private static ReleaseFile PackageFile(bool withMirror = false) => new()
    {
        Name = "Cafe.Launcher_v1.2.3_win-x64.zip",
        Url = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.3/Cafe.Launcher_v1.2.3_win-x64.zip",
        MirrorUrl = withMirror ? $"https://{MirrorHost}/v1/downloads/v1.2.3/Cafe.Launcher_v1.2.3_win-x64.zip" : null,
        Size = PackageBytes.Length
    };

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static InvalidOperationException BlockedAddressRejection()
    {
        var exception = new InvalidOperationException("Remote URL resolves to a blocked network address. Blocked: 127.0.0.1");
        exception.Data[RemoteHttpUrlValidator.BlockedAddressDataKey] = true;
        return exception;
    }

    private sealed class RecordingProgress : IProgress<LauncherUpdateProgress>
    {
        public List<LauncherUpdateProgress> Reports { get; } = [];
        public void Report(LauncherUpdateProgress value) => Reports.Add(value);
    }

    private sealed class AsyncOnlyReadStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Async only.");
        public override int Read(Span<byte> buffer) => throw new NotSupportedException("Async only.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(inner.Read(buffer.Span));
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
