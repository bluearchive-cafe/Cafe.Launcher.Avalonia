using System.Security.Cryptography;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Update;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class LauncherSelfUpdateServiceTests
{
    private const string PackageUrl = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.3/Cafe.Launcher_v1.2.3_win-x64.zip";
    private const string ManifestUrl = "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/v1.2.3/SHA256SUMS";
    private const string PackageName = "Cafe.Launcher_v1.2.3_win-x64.zip";
    private const string Version = "1.2.3";

    private static readonly byte[] PackageBytes = Encoding.UTF8.GetBytes("launcher package payload");
    private static readonly string PackageSha = Convert.ToHexString(SHA256.HashData(PackageBytes)).ToLowerInvariant();

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task PrepareAsync_WhenInAppPathIsUnavailable_ReturnsExternalDownloadWithoutFetching(
        bool isWindows, bool includeManifest, bool isHelperAvailable)
    {
        using var directory = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(Responder($"{PackageSha}  {PackageName}"));
        var service = CreateService(Host(isWindows), transport, directory.DataRoot, isHelperAvailable);

        var preparation = await service.PrepareAsync(
            ReleaseFiles(includeManifest: includeManifest), Version, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(LauncherSelfUpdatePreparationStatus.ExternalDownload, preparation.Status);
        Assert.Empty(transport.RequestedUris);
    }

    [Fact]
    public async Task PrepareAsync_WhenPackageVerifies_ReturnsReadyWithStagedPath()
    {
        using var directory = TestDirectory.Create();
        var service = CreateService(Host(), Responder($"{PackageSha}  {PackageName}"), directory.DataRoot);

        var preparation = await service.PrepareAsync(ReleaseFiles(), Version, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(LauncherSelfUpdatePreparationStatus.Ready, preparation.Status);
        Assert.Equal(LauncherUpdateTarget.WindowsPortable, preparation.Target);
        Assert.Equal(PackageSha, preparation.ExpectedSha256);
        Assert.NotNull(preparation.PackagePath);
        Assert.True(System.IO.File.Exists(preparation.PackagePath));
        Assert.StartsWith(directory.DataRoot.UpdateDirectory, preparation.PackagePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unparseable", nameof(LauncherSelfUpdateFailureKind.Verification), null)]
    [InlineData("omits-package", nameof(LauncherSelfUpdateFailureKind.Verification), null)]
    [InlineData("digest-mismatch", nameof(LauncherSelfUpdateFailureKind.Verification), null)]
    [InlineData("manifest-blocked", nameof(LauncherSelfUpdateFailureKind.UrlRejected), "could not be fetched|127.0.0.1")]
    [InlineData("manifest-network", nameof(LauncherSelfUpdateFailureKind.Network), "connection refused")]
    [InlineData("package-blocked", nameof(LauncherSelfUpdateFailureKind.UrlRejected), null)]
    public async Task PrepareAsync_WhenManifestOrDownloadFails_ReturnsExpectedFailureAndLogs(
        string scenario, string expectedKindName, string? expectedLogTokens)
    {
        using var directory = TestDirectory.Create();
        var diagnostics = new RecordingDiagnostics();
        Func<Uri, object?> responder = scenario switch
        {
            "unparseable" => Responder("not a manifest"),
            "omits-package" => Responder($"{new string('a', 64)}  some-other-file.zip"),
            "digest-mismatch" => Responder($"{new string('0', 64)}  {PackageName}"),
            "manifest-blocked" => uri => IsManifest(uri) ? BlockedAddressRejection() : PackageBytes,
            "manifest-network" => uri => IsManifest(uri) ? new HttpRequestException("connection refused") : PackageBytes,
            "package-blocked" => uri => IsManifest(uri) ? $"{PackageSha}  {PackageName}" : BlockedAddressRejection(),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        var service = CreateService(Host(), responder, directory.DataRoot, diagnostics: diagnostics);
        var preparation = await service.PrepareAsync(ReleaseFiles(), Version, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(LauncherSelfUpdatePreparationStatus.Failed, preparation.Status);
        Assert.Equal(Enum.Parse<LauncherSelfUpdateFailureKind>(expectedKindName), preparation.FailureKind);
        if (expectedLogTokens is not null)
        {
            var log = Assert.Single(diagnostics.Messages);
            foreach (var token in expectedLogTokens.Split('|'))
            {
                Assert.Contains(token, log, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(false, true, true, nameof(LauncherUpdateInAppAvailability.PlatformUnsupported))]
    [InlineData(true, false, true, nameof(LauncherUpdateInAppAvailability.PackageUnverifiable))]
    [InlineData(true, true, false, nameof(LauncherUpdateInAppAvailability.HelperMissing))]
    [InlineData(true, true, true, nameof(LauncherUpdateInAppAvailability.Available))]
    public void ResolveInAppAvailability_ReportsExpectedReason(
        bool isWindows, bool includeManifest, bool isHelperAvailable, string expectedAvailabilityName)
    {
        using var directory = TestDirectory.Create();
        var service = CreateService(Host(isWindows), Responder($"{PackageSha}  {PackageName}"), directory.DataRoot, isHelperAvailable);

        Assert.Equal(
            Enum.Parse<LauncherUpdateInAppAvailability>(expectedAvailabilityName),
            service.ResolveInAppAvailability(ReleaseFiles(includeManifest: includeManifest)));
    }

    [Fact]
    public void ResolveInAppAvailability_IsTheOnlyPublicVerdict_NoBareBoolean()
    {
        var verdicts = typeof(LauncherSelfUpdateService)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => (m.Name, m.ReturnType))
            .ToArray();

        Assert.Contains(verdicts, v => v.Name == "ResolveInAppAvailability" && v.ReturnType == typeof(LauncherUpdateInAppAvailability));
        Assert.DoesNotContain(verdicts, v => v.ReturnType == typeof(bool));
    }

    [Theory]
    [InlineData("..\\..\\x_win-x64.zip"), InlineData("..\\x_win-x64.zip"), InlineData("../x_win-x64.zip")]
    [InlineData("a\\b/c_win-x64.zip"), InlineData("C:\\temp\\x_win-x64.zip"), InlineData("/tmp/x_win-x64.zip")]
    public async Task PrepareAsync_WhenThePackageNameIsNotASingleFileName_FailsBeforeDownloading(string packageName)
    {
        using var directory = TestDirectory.Create();
        var transport = new StubRemoteHttpTransport(_ => throw new InvalidOperationException("No request may be made."));
        var service = CreateService(Host(), transport, directory.DataRoot);

        var preparation = await service.PrepareAsync(
            ReleaseFiles(packageName: packageName), Version, progress: null, TestContext.Current.CancellationToken);

        Assert.Equal(LauncherSelfUpdatePreparationStatus.Failed, preparation.Status);
        Assert.Equal(LauncherSelfUpdateFailureKind.Verification, preparation.FailureKind);
        Assert.Empty(transport.RequestedUris);
        Assert.False(System.IO.Directory.Exists(directory.DataRoot.UpdateDirectory));
    }

    [Theory]
    [InlineData(".."), InlineData("."), InlineData("../.."), InlineData("..\\.."), InlineData("1.2/../..")]
    public async Task PrepareAsync_WhenTheVersionSegmentWouldEscape_StagesInsideTheUpdateDirectory(string version)
    {
        using var directory = TestDirectory.Create();
        var service = CreateService(Host(), Responder($"{PackageSha}  {PackageName}"), directory.DataRoot);

        var preparation = await service.PrepareAsync(ReleaseFiles(), version, progress: null, TestContext.Current.CancellationToken);

        Assert.True(preparation.Status == LauncherSelfUpdatePreparationStatus.Ready, preparation.FailureMessage);
        Assert.NotNull(preparation.PackagePath);
        Assert.True(System.IO.File.Exists(preparation.PackagePath));
        Assert.StartsWith(
            System.IO.Path.TrimEndingDirectorySeparator(directory.DataRoot.UpdateDirectory) + System.IO.Path.DirectorySeparatorChar,
            preparation.PackagePath,
            StringComparison.Ordinal);
    }

    private static LauncherUpdateHostInfo Host(bool isWindows = true) =>
        new(IsWindows: isWindows, IsX64: true, IsInstallerInstall: false);

    private static bool IsManifest(Uri uri) => uri.AbsolutePath.EndsWith("SHA256SUMS", StringComparison.Ordinal);

    private static Func<Uri, object?> Responder(string manifestText) => uri => IsManifest(uri) ? manifestText : PackageBytes;

    private static LauncherSelfUpdateService CreateService(
        LauncherUpdateHostInfo host, Func<Uri, object?> responder, LauncherDataRoot dataRoot,
        bool isHelperAvailable = true, ILauncherDiagnostics? diagnostics = null) =>
        CreateService(host, new StubRemoteHttpTransport(responder), dataRoot, isHelperAvailable, diagnostics);

    private static LauncherSelfUpdateService CreateService(
        LauncherUpdateHostInfo host, StubRemoteHttpTransport transport, LauncherDataRoot dataRoot,
        bool isHelperAvailable = true, ILauncherDiagnostics? diagnostics = null) =>
        new(new LauncherUpdateDownloader(transport), new LauncherUpdateHostInfoProviderFake(host),
            new StubLauncherUpdateApplier(isHelperAvailable), dataRoot, diagnostics ?? new LocalDiagnostics());

    private static InvalidOperationException BlockedAddressRejection()
    {
        var exception = new InvalidOperationException("Remote URL resolves to a blocked network address. Blocked: 127.0.0.1");
        exception.Data[RemoteHttpUrlValidator.BlockedAddressDataKey] = true;
        return exception;
    }

    private static List<ReleaseFile> ReleaseFiles(string packageName = PackageName, bool includeManifest = true)
    {
        List<ReleaseFile> files = [new() { Name = packageName, Url = PackageUrl, Size = PackageBytes.Length }];
        if (includeManifest)
        {
            files.Add(new() { Name = "SHA256SUMS", Url = ManifestUrl, Size = 128 });
        }
        return files;
    }

    [Fact]
    public async Task PrepareAsync_WhenCancelledDuringPackageDownload_PropagatesCancellationWithoutWarningAndCleansPartFile()
    {
        using var directory = TestDirectory.Create();
        using var cts = new CancellationTokenSource();
        var diagnostics = new RecordingDiagnostics();
        var service = CreateService(
            Host(),
            uri => IsManifest(uri)
                ? $"{PackageSha}  {PackageName}"
                : new RemoteBody(new CancellingAfterFirstChunkStream(PackageBytes, deliveredBytes: 8, cts), PackageBytes.LongLength),
            directory.DataRoot,
            diagnostics: diagnostics);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.PrepareAsync(ReleaseFiles(), Version, progress: null, cts.Token));

        Assert.Empty(diagnostics.Messages);
        if (System.IO.Directory.Exists(directory.DataRoot.UpdateDirectory))
        {
            Assert.Empty(System.IO.Directory.GetFiles(directory.DataRoot.UpdateDirectory, "*", SearchOption.AllDirectories));
        }
    }

    private sealed class LauncherUpdateHostInfoProviderFake(LauncherUpdateHostInfo info) : ILauncherUpdateHostInfoProvider
    {
        public LauncherUpdateHostInfo GetHostInfo() => info;
    }

    private sealed class CancellingAfterFirstChunkStream(byte[] payload, int deliveredBytes, CancellationTokenSource cts) : Stream
    {
        private int offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => payload.Length;
        public override long Position { get => offset; set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (offset == 0)
            {
                var count = Math.Min(Math.Min(deliveredBytes, payload.Length), buffer.Length);
                payload.AsMemory(0, count).CopyTo(buffer);
                offset = count;
                return ValueTask.FromResult(count);
            }

            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new OperationCanceledException(cts.Token);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
