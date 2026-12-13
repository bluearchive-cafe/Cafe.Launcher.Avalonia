using System.Text.Json;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class LocalInstallationStateStoreTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();
    private readonly string gamePath;
    private readonly LocalInstallationStateStore store = new(LauncherProfiles.BlueArchiveJapan);

    public LocalInstallationStateStoreTests() => gamePath = Path.Combine(tempDir, "YostarGames", "BlueArchive_JP");

    [Fact]
    public async Task ReadAsync_WhenInstallationDirectoryDoesNotExist_ReturnsNotInstalled()
    {
        var state = await store.ReadAsync(gamePath);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, state.Kind);
        Assert.Equal(Path.GetFullPath(gamePath), state.GamePath);
        Assert.Null(state.GameConfig);
        Assert.Null(state.Manifest);
    }

    [Fact]
    public async Task CommitAsync_WhenDataIsValid_WritesAndReadsValidInstallationState()
    {
        Directory.CreateDirectory(gamePath);
        var committed = await store.CommitAsync(gamePath, CreateCommit("1.2.3"));
        var state = await store.ReadAsync(gamePath);

        Assert.Equal(LocalInstallationStateKind.Valid, committed.Kind);
        Assert.Equal(LocalInstallationStateKind.Valid, state.Kind);
        var config = Assert.IsType<GameLauncherConfig>(state.GameConfig);
        var manifest = Assert.IsType<LocalManifest>(state.Manifest);
        Assert.Equal("1.2.3", config.Version);
        Assert.Equal("1.2.3", manifest.Version);
        Assert.Equal("BlueArchive", config.Name);
        Assert.Equal(["--test"], config.Params);
        var file = Assert.Single(manifest.Files);
        Assert.Equal(("BlueArchive.exe", "4", "1234"), (file.Path, file.Size, file.Hash));

        // The official launcher hashes these values in wire order.
        using var manifestJson = JsonDocument.Parse(await File.ReadAllTextAsync(InGame("manifest.json")));
        Assert.Equal(["name", "version", "basis", "vc", "files"], manifestJson.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["path", "hash", "size", "vc"], manifestJson.RootElement.GetProperty("files")[0].EnumerateObject().Select(p => p.Name));

        using var configJson = JsonDocument.Parse(await File.ReadAllTextAsync(InGame("game-launcher-config.json")));
        Assert.Equal(["tag", "name", "params", "version", "vc"], configJson.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task ReadAsync_WhenOnlyOneStateDocumentExists_ReturnsCorruptedWithoutPartialData()
    {
        Directory.CreateDirectory(gamePath);
        await File.WriteAllTextAsync(InGame("manifest.json"), "{}");

        var state = await store.ReadAsync(gamePath);
        Assert.Equal(LocalInstallationStateKind.Corrupted, state.Kind);
        Assert.Null(state.GameConfig);
        Assert.Null(state.Manifest);
    }

    [Fact]
    public async Task ReadAsync_WhenOnlyTempDocumentsExist_ReturnsNotInstalled()
    {
        Directory.CreateDirectory(gamePath);
        await File.WriteAllTextAsync(InGame("manifest.json.tmp"), "{}");
        await File.WriteAllTextAsync(InGame("game-launcher-config.json.tmp"), "{}");

        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.ReadAsync(gamePath)).Kind);
    }

    [Theory]
    [InlineData("invalidJson")]
    [InlineData("wrongCase")]
    [InlineData("invalidVc")]
    [InlineData("versionMismatch")]
    public async Task ReadAsync_WhenCommittedStateIsCorrupted_ReturnsCorrupted(string corruptionKind)
    {
        await CommitValidStateAsync();
        switch (corruptionKind)
        {
            case "invalidJson":
                await File.WriteAllTextAsync(InGame("manifest.json"), "{");
                break;
            case "wrongCase":
                await File.WriteAllTextAsync(InGame("manifest.json"), (await File.ReadAllTextAsync(InGame("manifest.json"))).Replace("\"name\"", "\"Name\"", StringComparison.Ordinal));
                break;
            case "invalidVc":
                await MutateConfigAsync(config => config.Vc = "invalid");
                break;
            case "versionMismatch":
                await MutateConfigAsync(config => { config.Version = "9.9.9"; config.Vc = OfficialHashService.GetGameConfigHash(config); });
                break;
        }

        Assert.Equal(LocalInstallationStateKind.Corrupted, (await store.ReadAsync(gamePath)).Kind);
    }

    [Fact]
    public async Task ReadAsync_WhenStateDocumentCannotBeOpened_ReturnsIoFailure()
    {
        await CommitValidStateAsync();
        await using var locked = new FileStream(InGame("manifest.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var state = await store.ReadAsync(gamePath);
        Assert.Equal(LocalInstallationStateKind.IoFailure, state.Kind);
        Assert.False(string.IsNullOrWhiteSpace(state.Error));
    }

    [Fact]
    public async Task CommitAsync_WhenTempValidationFails_DoesNotReplaceFormalState()
    {
        await CommitValidStateAsync();
        var failingStore = CreateStore((path, ct) => File.WriteAllTextAsync(Path.Combine(path, "manifest.json.tmp"), "{}", ct));

        var result = await failingStore.CommitAsync(gamePath, CreateCommit("2.0.0"));
        var state = await store.ReadAsync(gamePath);

        Assert.Equal(LocalInstallationStateKind.Corrupted, result.Kind);
        Assert.Equal(LocalInstallationStateKind.Valid, state.Kind);
        Assert.Equal("1.2.3", state.Manifest?.Version);
        AssertNoTempFiles();
    }

    [Fact]
    public async Task CommitAsync_WhenCancelledAfterWritingTempFiles_DeletesTemporaryFiles()
    {
        Directory.CreateDirectory(gamePath);
        using var cancellation = new CancellationTokenSource();
        var cancellingStore = CreateStore((_, ct) => { cancellation.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancellingStore.CommitAsync(gamePath, CreateCommit("2.0.0"), cancellation.Token));
        AssertNoTempFiles();
    }

    [Fact]
    public async Task CommitAsync_WhenSecondMoveFails_LeavesReadableCorruptedState()
    {
        Directory.CreateDirectory(gamePath);
        var failingStore = CreateStore((path, _) => { Directory.CreateDirectory(Path.Combine(path, "game-launcher-config.json")); return Task.CompletedTask; });

        Assert.Equal(LocalInstallationStateKind.IoFailure, (await failingStore.CommitAsync(gamePath, CreateCommit("2.0.0"))).Kind);
        Assert.Equal(LocalInstallationStateKind.Corrupted, (await store.ReadAsync(gamePath)).Kind);
    }

    [Fact]
    public async Task DeleteAsync_WhenRepeated_ReturnsNotInstalled()
    {
        await CommitValidStateAsync();
        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.DeleteAsync(gamePath)).Kind);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, (await store.DeleteAsync(gamePath)).Kind);
        AssertNoStateFiles();
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("18446744073709551616")]
    public async Task CommitAsync_WhenCrc64IsNotUnsignedDecimal_ThrowsWithoutWritingState(string crc64)
    {
        Directory.CreateDirectory(gamePath);
        var commit = CreateCommit("1.2.3") with { Files = [new LocalInstallationFile("BlueArchive.exe", 4, crc64)] };

        await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(gamePath, commit));
        AssertNoStateFiles();
        AssertNoTempFiles();
    }

    [Fact]
    public async Task CommitAndDeleteAsync_WhenStateFilesAreReadOnly_Succeed()
    {
        await CommitValidStateAsync();
        File.SetAttributes(InGame("manifest.json"), FileAttributes.ReadOnly);
        File.SetAttributes(InGame("game-launcher-config.json"), FileAttributes.ReadOnly);

        var updated = await store.CommitAsync(gamePath, CreateCommit("2.0.0"));
        Assert.Equal(LocalInstallationStateKind.Valid, updated.Kind);

        File.SetAttributes(InGame("manifest.json"), FileAttributes.ReadOnly);
        File.SetAttributes(InGame("game-launcher-config.json"), FileAttributes.ReadOnly);

        var deleted = await store.DeleteAsync(gamePath);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, deleted.Kind);
        AssertNoStateFiles();
    }

    [Fact]
    public async Task CommitAsync_WhenResolvedPathsRepeat_ThrowsWithoutWritingState()
    {
        Directory.CreateDirectory(gamePath);
        var duplicatePath = OperatingSystem.IsWindows() ? "data/FILE.bin" : "Data/./file.bin";
        var commit = CreateCommit("1.2.3") with
        {
            Files = [new LocalInstallationFile("Data/file.bin", 4, "1"), new LocalInstallationFile(duplicatePath, 4, "2")]
        };

        await Assert.ThrowsAsync<ArgumentException>(() => store.CommitAsync(gamePath, commit));
        AssertNoTempFiles();
    }

    [Fact]
    public async Task CommitAsync_WhenValid_ReturnedStateUsesFinalPathsAndMatchesReadAsync()
    {
        Directory.CreateDirectory(gamePath);
        var commit = new LocalInstallationStateCommit(
            "1.4.0", "manifest.json", "BlueArchive", ["--flag", "value"],
            [new LocalInstallationFile("BlueArchive.exe", 1024, "111"), new LocalInstallationFile("Data/pack.bin", 2048, "222")]);

        var committed = await store.CommitAsync(gamePath, commit);
        var readBack = await store.ReadAsync(gamePath);

        Assert.Equal(LocalInstallationStateKind.Valid, committed.Kind);
        Assert.Equal(Path.Combine(Path.GetFullPath(gamePath), LauncherPaths.GameConfigFileName), committed.ConfigPath);
        Assert.Equal(Path.Combine(Path.GetFullPath(gamePath), LauncherPaths.ManifestFileName), committed.ManifestPath);
        Assert.Equal((readBack.ConfigPath, readBack.ManifestPath), (committed.ConfigPath, committed.ManifestPath));
        Assert.Equal((readBack.GameConfig?.Version, readBack.GameConfig?.Vc), (committed.GameConfig?.Version, committed.GameConfig?.Vc));
        Assert.Equal((readBack.Manifest?.Version, readBack.Manifest?.Vc), (committed.Manifest?.Version, committed.Manifest?.Vc));
        Assert.Equal(
            readBack.Manifest?.Files.Select(f => (f.Path, f.Size, f.Hash, f.Vc)),
            committed.Manifest?.Files.Select(f => (f.Path, f.Size, f.Hash, f.Vc)));
    }

    [Fact]
    public async Task Operations_SerializePerPathWithoutBlockingDifferentPaths()
    {
        Directory.CreateDirectory(gamePath);
        TaskCompletionSource tempFilesWritten = new(TaskCreationOptions.RunContinuationsAsynchronously),
            releaseCommit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingStore = CreateStore(async (_, ct) => { tempFilesWritten.TrySetResult(); await releaseCommit.Task.WaitAsync(ct); });

        var commitTask = blockingStore.CommitAsync(gamePath, CreateCommit("1.2.3"));
        await tempFilesWritten.Task.WaitAsync(TimeSpan.FromSeconds(2));

        var samePathRead = blockingStore.ReadAsync(gamePath);
        var otherState = await blockingStore.ReadAsync(Path.Combine(tempDir, "other")).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(samePathRead.IsCompleted);
        Assert.Equal(LocalInstallationStateKind.NotInstalled, otherState.Kind);

        releaseCommit.TrySetResult();
        Assert.Equal(LocalInstallationStateKind.Valid, (await commitTask).Kind);
        Assert.Equal(LocalInstallationStateKind.Valid, (await samePathRead).Kind);
    }

    private string InGame(string fileName) => Path.Combine(gamePath, fileName);

    private static LocalInstallationStateStore CreateStore(Func<string, CancellationToken, Task> beforeMove) =>
        new(LauncherProfiles.BlueArchiveJapan, beforeMove);

    private Task<LocalInstallationState> CommitValidStateAsync()
    {
        Directory.CreateDirectory(gamePath);
        return store.CommitAsync(gamePath, CreateCommit("1.2.3"));
    }

    private async Task MutateConfigAsync(Action<GameLauncherConfig> mutate)
    {
        var path = InGame("game-launcher-config.json");
        var config = JsonSerializer.Deserialize<GameLauncherConfig>(await File.ReadAllTextAsync(path));
        Assert.NotNull(config);
        mutate(config);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(config));
    }

    private void AssertNoStateFiles()
    {
        Assert.False(File.Exists(InGame("manifest.json")));
        Assert.False(File.Exists(InGame("game-launcher-config.json")));
    }

    private void AssertNoTempFiles()
    {
        Assert.False(File.Exists(InGame("manifest.json.tmp")));
        Assert.False(File.Exists(InGame("game-launcher-config.json.tmp")));
    }

    private static LocalInstallationStateCommit CreateCommit(string version) =>
        new(version, "manifest.json", "BlueArchive", ["--test"], [new LocalInstallationFile("BlueArchive.exe", 4, "1234")]);

    public void Dispose() => tempDir.Dispose();
}
