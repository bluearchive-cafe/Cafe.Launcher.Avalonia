using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

public sealed class DownloadExecutorTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    private static CdnConfigResponse DefaultCdn() => new()
    {
        PrimaryCdn = "https://primary.example.invalid",
        BackUpCdn = "https://backup.example.invalid"
    };

    private DownloadExecutor CreateExecutor(
        IFileDownloadService? transfer = null,
        Func<Task>? waitWhilePaused = null,
        Func<bool>? isPaused = null,
        Func<long>? timestampProvider = null,
        long? timestampFrequency = null,
        ILauncherDiagnostics? diagnostics = null) =>
        new(transfer ?? new StubFileDownloadService(), new Crc64Service(), new StubDownloadTransportSource(),
            diagnostics ?? new LocalDiagnostics(), waitWhilePaused ?? (() => Task.CompletedTask), isPaused ?? (() => false),
            timestampProvider: timestampProvider, timestampFrequency: timestampFrequency);

    private Task<IReadOnlyList<ManifestFile>> InstallAsync(
        IReadOnlyList<ManifestFile> manifest,
        IReadOnlyList<ManifestFile>? downloaded = null,
        Dictionary<string, string>? verified = null,
        Dictionary<string, PlannedFileHash>? planned = null,
        Action<int>? onProgress = null,
        CancellationToken cancellationToken = default) =>
        CreateExecutor().InstallDownloadedFilesAsync(
            tempDir, manifest, downloaded ?? manifest,
            verified ?? new Dictionary<string, string>(),
            planned ?? new Dictionary<string, PlannedFileHash>(),
            onProgress ?? (_ => { }), cancellationToken);

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenCanceledDuringVerification_DoesNotApplyFiles()
    {
        var target = Path.Combine(tempDir, "data.bin");
        var temp = DownloadExecutor.GetTempName(target);
        await File.WriteAllTextAsync(target, "original");
        await File.WriteAllTextAsync(temp, "replacement");
        var file = new ManifestFile { Path = "data.bin", Size = "11", Hash = await new Crc64Service().ComputeFileAsync(temp) };
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            InstallAsync([file], [file], new Dictionary<string, string> { [file.Path] = file.Hash }, onProgress: _ => cts.Cancel(), cancellationToken: cts.Token));
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Equal("replacement", await File.ReadAllTextAsync(temp));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenTargetFileIsReadOnly_ReplacesInstalledFile()
    {
        var target = Path.Combine(tempDir, "data.bin");
        var temp = DownloadExecutor.GetTempName(target);
        var payload = new byte[] { 1, 2, 3, 4 };
        await File.WriteAllBytesAsync(temp, payload);
        await File.WriteAllTextAsync(target, "stale");
        File.SetAttributes(target, FileAttributes.ReadOnly);

        var file = new ManifestFile { Path = "data.bin", Size = "4", Hash = await new Crc64Service().ComputeFileAsync(temp) };
        Assert.Empty(await InstallAsync([file]));
        Assert.Equal(payload, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenCrcMismatch_DeletesTempFileAndReportsFailure()
    {
        var temp = DownloadExecutor.GetTempName(Path.Combine(tempDir, "mismatch.bin"));
        await File.WriteAllBytesAsync(temp, [9, 9, 9]);
        var failed = await InstallAsync([new ManifestFile { Path = "mismatch.bin", Size = "3", Hash = "deadbeef" }]);
        Assert.Single(failed);
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenHashPreVerified_SkipsRecheckAndInstalls()
    {
        var target = Path.Combine(tempDir, "verified.bin");
        var temp = DownloadExecutor.GetTempName(target);
        await File.WriteAllBytesAsync(temp, [1, 2, 3]);
        var file = new ManifestFile { Path = "verified.bin", Size = "3", Hash = "trusted-hash" };

        Assert.Empty(await InstallAsync([file], verified: new Dictionary<string, string> { ["verified.bin"] = "trusted-hash" }));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_PlannedFileWitness_SkipsWhenFreshAndRechecksWhenStale()
    {
        var freshPath = Path.Combine(tempDir, "planned.bin");
        await File.WriteAllBytesAsync(freshPath, [9, 9, 9]);
        var freshPlanned = new Dictionary<string, PlannedFileHash>(StringComparer.Ordinal) { ["planned.bin"] = PlannedFileHash.Capture(freshPath, "planned-hash") };
        Assert.Empty(await InstallAsync([new ManifestFile { Path = "planned.bin", Size = "3", Hash = "planned-hash" }], downloaded: [], planned: freshPlanned));

        var stalePath = Path.Combine(tempDir, "planned-stale.bin");
        await File.WriteAllBytesAsync(stalePath, [9, 9, 9]);
        var stalePlanned = new Dictionary<string, PlannedFileHash>(StringComparer.Ordinal) { ["planned-stale.bin"] = PlannedFileHash.Capture(stalePath, "planned-hash") };
        File.SetLastWriteTimeUtc(stalePath, stalePlanned["planned-stale.bin"].LastWriteUtc.AddMinutes(-1));
        Assert.Single(await InstallAsync([new ManifestFile { Path = "planned-stale.bin", Size = "3", Hash = "planned-hash" }], downloaded: [], planned: stalePlanned));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenManyFilesVerifyInParallel_ReassemblesFailuresInManifestOrder()
    {
        const int fileCount = 12, downloadedCount = 8;
        var crc64 = new Crc64Service();
        var manifestFiles = new List<ManifestFile>();
        var downloadedFiles = new List<ManifestFile>();
        var finalPaths = new string[fileCount];
        var tempPaths = new string[fileCount];
        for (var i = 0; i < fileCount; i++)
        {
            var name = $"file{i:D2}.bin";
            var correct = new byte[] { (byte)i, 0xAA, 0x55 };
            finalPaths[i] = Path.Combine(tempDir, name);
            tempPaths[i] = DownloadExecutor.GetTempName(finalPaths[i]);
            await File.WriteAllBytesAsync(finalPaths[i], correct);
            var mf = new ManifestFile { Path = name, Size = "3", Hash = await crc64.ComputeFileAsync(finalPaths[i]) };
            manifestFiles.Add(mf);
            if (i < downloadedCount)
            {
                File.Delete(finalPaths[i]);
                downloadedFiles.Add(mf);
                await File.WriteAllBytesAsync(tempPaths[i], i == 3 ? new byte[] { 0xFF, 0xFF, 0xFF } : correct);
            }
            else if (i == 9) await File.WriteAllBytesAsync(finalPaths[i], new byte[] { 0xEE, 0xEE, 0xEE });
        }

        var progress = new CallbackRecorder<int>();
        var failed = await InstallAsync(manifestFiles, downloadedFiles, onProgress: progress.Add);

        Assert.Equal(["file03.bin", "file09.bin"], failed.Select(f => f.Path));
        Assert.Equal([manifestFiles[3].Hash, manifestFiles[9].Hash], failed.Select(f => f.Hash));
        Assert.False(File.Exists(tempPaths[3]));
        Assert.False(File.Exists(finalPaths[9]));
        for (var i = 0; i < fileCount; i++)
        {
            if (i is 3 or 9) continue;
            Assert.True(File.Exists(finalPaths[i]));
            if (i < downloadedCount) Assert.False(File.Exists(tempPaths[i]));
        }
        Assert.Equal(progress.Count, progress.Distinct().Count());
        Assert.All(progress, p => Assert.InRange(p, 0, 100));
        Assert.Contains(100, progress);
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenDownloadedTempIsMissing_MarksOnlyThatFileFailed()
    {
        var crc64 = new Crc64Service();
        var presentPath = Path.Combine(tempDir, "present.bin");
        await File.WriteAllBytesAsync(presentPath, [1, 2, 3]);
        var present = new ManifestFile { Path = "present.bin", Size = "3", Hash = await crc64.ComputeFileAsync(presentPath) };
        File.Move(presentPath, DownloadExecutor.GetTempName(presentPath));

        var untouchedPath = Path.Combine(tempDir, "untouched.bin");
        await File.WriteAllBytesAsync(untouchedPath, [4, 5, 6]);
        var untouched = new ManifestFile { Path = "untouched.bin", Size = "3", Hash = await crc64.ComputeFileAsync(untouchedPath) };
        var missing = new ManifestFile { Path = "missing.bin", Size = "3", Hash = "whatever" };

        var failed = await InstallAsync([present, missing, untouched], [present, missing]);
        Assert.Equal("missing.bin", Assert.Single(failed).Path);
        Assert.True(File.Exists(untouchedPath));
    }

    [Fact]
    public async Task InstallDownloadedFilesAsync_WhenManyFilesSharePercentBuckets_DeduplicatesProgress()
    {
        const int fileCount = 400;
        var crc64 = new Crc64Service();
        var manifest = new List<ManifestFile>(fileCount);
        for (var i = 0; i < fileCount; i++)
        {
            var name = $"bulk{i:D4}.bin";
            var path = Path.Combine(tempDir, name);
            await File.WriteAllBytesAsync(path, [(byte)i]);
            manifest.Add(new ManifestFile { Path = name, Size = "1", Hash = await crc64.ComputeFileAsync(path) });
        }

        var delivered = new CallbackRecorder<int>();
        Assert.Empty(await InstallAsync(manifest, downloaded: [], onProgress: delivered.Add));
        Assert.True(delivered.Count < fileCount, $"progress delivered {delivered.Count} times; percent gate did not collapse repeats.");
        Assert.Equal(delivered.Count, delivered.Distinct().Count());
        Assert.All(delivered, p => Assert.InRange(p, 0, 100));
        Assert.Contains(100, delivered);
    }

    [Fact]
    public void RemoveFiles_WhenFileIsReadOnly_DeletesFile()
    {
        var filePath = Path.Combine(tempDir, "removed.bin");
        File.WriteAllText(filePath, "data");
        File.SetAttributes(filePath, FileAttributes.ReadOnly);
        ManifestFileRemover.DeleteAll(tempDir, [new ManifestFile { Path = "removed.bin" }]);
        Assert.False(File.Exists(filePath));
    }

    [Fact]
    public async Task DownloadFilesAsync_RespectsParallelConcurrencyLimit()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);
        var files = Enumerable.Range(0, 15).Select(i => new ManifestFile { Path = $"file{i}.bin", Size = "10", Hash = "hash" }).ToArray();
        var (current, max) = (0, 0);
        var transfer = new StubFileDownloadService(async (_, control, ct) =>
        {
            var value = Interlocked.Increment(ref current);
            while (true)
            {
                var snap = Volatile.Read(ref max);
                if (snap >= value || Interlocked.CompareExchange(ref max, value, snap) == snap) break;
            }
            try
            {
                Assert.NotNull(control.Transport);
                await control.ReportProgressAsync(10, ct);
                await Task.Delay(50, ct);
            }
            finally { Interlocked.Decrement(ref current); }
        });
        var progress = new CallbackRecorder<GameOperationProgress>();
        await CreateExecutor(transfer).DownloadFilesAsync(gamePath, DefaultCdn(), "source", files, ProxyModes.Direct, 0, GameOperationKind.Download, progress.Add, CancellationToken.None);

        Assert.InRange(max, 2, 10);
        Assert.True(progress.Count > 0);
    }

    [Fact]
    public async Task DownloadFilesAsync_WhenProgressIsReportedAndReset_CountsBytesInMemory()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);
        await File.WriteAllBytesAsync(DownloadExecutor.GetTempName(GamePathValidator.GetSafeFilePath(gamePath, "progress.bin")), new byte[8]);
        var transfer = new StubFileDownloadService(async (_, control, ct) =>
        {
            await control.ReportProgressAsync(4, ct);
            await control.ReportProgressResetAsync(ct);
            await control.ReportProgressAsync(8, ct);
        })
        {
            ExistingSize = (path, expected) => { var len = File.Exists(path) ? new FileInfo(path).Length : 0; return len <= expected ? len : 0; }
        };
        var snapshots = new List<GameOperationProgress>();
        await CreateExecutor(transfer).DownloadFilesAsync(gamePath, DefaultCdn(), "source",
            [new ManifestFile { Path = "progress.bin", Size = "16", Hash = "hash" }], ProxyModes.Direct, 0, GameOperationKind.Download, snapshots.Add, CancellationToken.None);

        Assert.Equal(16, snapshots[^1].DownloadedSize);
        Assert.Equal(16, snapshots[^1].TotalSize);
        Assert.Contains(snapshots, s => s.DownloadedSize == 8);
    }

    [Fact]
    public async Task DownloadFilesAsync_WhenResumedAfterPause_ReportsSpeedExcludingPausedTime()
    {
        var clock = new MutableTimestampClock();
        var pauseSource = new TaskCompletionSource();
        var transfer = new StubFileDownloadService(async (_, control, ct) =>
        {
            clock.Now = 101;
            await control.ReportProgressAsync(1000, ct);
            var waitTask = control.WaitWhilePausedAsync();
            clock.Now = 10101;
            pauseSource.TrySetResult();
            await waitTask.WaitAsync(TimeSpan.FromSeconds(2), ct);
            clock.Now = 10202;
            await control.ReportProgressAsync(1000, ct);
        })
        {
            OutcomeFactory = _ => DownloadOutcome.Transferred("handshake-hash")
        };
        var snapshots = new List<GameOperationProgress>();
        await CreateExecutor(transfer, () => pauseSource.Task, () => !pauseSource.Task.IsCompleted, clock.GetTimestamp, 1000)
            .DownloadFilesAsync(Path.Combine(tempDir, "YostarGames", "BlueArchive_JP"), DefaultCdn(), "source",
                [new ManifestFile { Path = "handshake.bin", Size = "2000", Hash = "handshake-hash" }],
                ProxyModes.Direct, 10_000_000, GameOperationKind.Download, snapshots.Add, CancellationToken.None);

        var maxSpeed = snapshots.Max(s => s.BytesPerSecond);
        Assert.True(maxSpeed > 5000, $"expected paused time excluded from speed, got {maxSpeed} B/s.");
    }

    [Theory]
    [InlineData(""), InlineData("."), InlineData("sub/..")]
    public async Task DownloadFilesAsync_WhenEntryCanonicalizesToGameRoot_ThrowsAndWritesNothingOutside(string relativePath)
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateExecutor().DownloadFilesAsync(
            gamePath, DefaultCdn(), "source", [new ManifestFile { Path = relativePath, Size = "10", Hash = "hash" }],
            ProxyModes.Direct, 0, GameOperationKind.Download, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(gamePath + ".tmp"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(gamePath)!));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070))]
    [InlineData(unchecked((int)0x80070027))]
    public async Task DownloadFilesAsync_WhenNetworkFailsBeforeDiskFull_RethrowsDiskFullAndLogsSecondaryFailures(int diskFullHResult)
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);
        var files = new[]
        {
            new ManifestFile { Path = "file0.bin", Size = "10", Hash = "h0" },
            new ManifestFile { Path = "file1.bin", Size = "10", Hash = "h1" },
            new ManifestFile { Path = "file2.bin", Size = "10", Hash = "h2" }
        };

        var networkFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accessDeniedFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var diskFull = new IOException("No space left on device.", diskFullHResult);
        var accessDenied = new UnauthorizedAccessException("Access denied.");
        var diagnostics = new RecordingDiagnostics();

        var transfer = new StubFileDownloadService(async (request, _, ct) =>
        {
            switch (request.FilePath)
            {
                case "file0.bin":
                    networkFailed.TrySetResult();
                    throw new HttpRequestException("transient 503");
                case "file1.bin":
                    await networkFailed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    accessDeniedFailed.TrySetResult();
                    throw accessDenied;
                default:
                    await accessDeniedFailed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    throw diskFull;
            }
        });

        var thrown = await Assert.ThrowsAsync<IOException>(() => CreateExecutor(transfer, diagnostics: diagnostics).DownloadFilesAsync(
            gamePath, DefaultCdn(), "source", files, ProxyModes.Direct, 0, GameOperationKind.Download, _ => { }, CancellationToken.None));

        Assert.Same(diskFull, thrown);
        Assert.Equal(2, diagnostics.Errors.Count);
        Assert.Contains(diagnostics.Errors, e => e.Title == "GameDownload" && e.Message!.Contains("transient 503", StringComparison.Ordinal));
        Assert.Contains(diagnostics.Errors, e => e.Title == "GameDownload" && e.Message!.Contains("Access denied.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DownloadFilesAsync_WhenMultipleFailuresOccur_PrioritizesAccessDeniedOverGenericIoAndDeduplicatesSecondaries()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);
        var files = new[]
        {
            new ManifestFile { Path = "net1.bin", Size = "10", Hash = "h0" },
            new ManifestFile { Path = "net2.bin", Size = "10", Hash = "h1" },
            new ManifestFile { Path = "io.bin", Size = "10", Hash = "h2" },
            new ManifestFile { Path = "denied.bin", Size = "10", Hash = "h3" }
        };

        var net1Failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ioFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var accessDenied = new UnauthorizedAccessException("Read-only target.");
        var diagnostics = new RecordingDiagnostics();

        var transfer = new StubFileDownloadService(async (request, _, ct) =>
        {
            switch (request.FilePath)
            {
                case "net1.bin":
                    net1Failed.TrySetResult();
                    throw new HttpRequestException("same network error");
                case "net2.bin":
                    throw new HttpRequestException("same network error");
                case "io.bin":
                    await net1Failed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    ioFailed.TrySetResult();
                    throw new IOException("disk read error");
                default:
                    await ioFailed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                    throw accessDenied;
            }
        });

        var thrown = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CreateExecutor(transfer, diagnostics: diagnostics).DownloadFilesAsync(
            gamePath, DefaultCdn(), "source", files, ProxyModes.Direct, 0, GameOperationKind.Download, _ => { }, CancellationToken.None));

        Assert.Same(accessDenied, thrown);
        Assert.Equal(2, diagnostics.Errors.Count);
        Assert.Single(diagnostics.Errors, e => e.Message!.Contains("same network error", StringComparison.Ordinal));
        Assert.Single(diagnostics.Errors, e => e.Message!.Contains("disk read error", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DownloadFilesAsync_WhenNetworkFailsBeforeGenericIo_PrioritizesGenericIo()
    {
        var gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");
        Directory.CreateDirectory(gamePath);
        var files = new[]
        {
            new ManifestFile { Path = "net.bin", Size = "10", Hash = "h0" },
            new ManifestFile { Path = "io.bin", Size = "10", Hash = "h1" }
        };

        var netFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ioFailure = new IOException("sharing violation");
        var diagnostics = new RecordingDiagnostics();

        var transfer = new StubFileDownloadService(async (request, _, ct) =>
        {
            if (request.FilePath == "net.bin")
            {
                netFailed.TrySetResult();
                throw new HttpRequestException("timeout");
            }

            await netFailed.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            throw ioFailure;
        });

        var thrown = await Assert.ThrowsAsync<IOException>(() => CreateExecutor(transfer, diagnostics: diagnostics).DownloadFilesAsync(
            gamePath, DefaultCdn(), "source", files, ProxyModes.Direct, 0, GameOperationKind.Download, _ => { }, CancellationToken.None));

        Assert.Same(ioFailure, thrown);
        var secondary = Assert.Single(diagnostics.Errors);
        Assert.Equal("GameDownload", secondary.Title);
        Assert.Contains("timeout", secondary.Message, StringComparison.Ordinal);
    }

    public void Dispose() => tempDir.Dispose();
}
