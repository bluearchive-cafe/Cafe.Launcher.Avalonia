using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public sealed class DownloadCheckpointStoreTests
{
    [Fact]
    public async Task SaveAsync_ValidState_ReplacesCheckpointAtomically()
    {
        using var directory = TestDirectory.Create();
        var store = new DownloadCheckpointStore(directory.DataRoot);
        var state = new DownloadTaskState
        {
            Version = "1.0.0",
            Basis = "manifest.json",
            GamePath = Path.Combine(directory, "BlueArchive_JP"),
            IsRepair = true,
            PatchUrlGroup = PatchUrlGroups.Cafe,
            StartedAt = "2026-07-13T00:00:00.0000000+00:00"
        };

        await store.SaveAsync(state);

        var actual = await store.LoadAsync();
        Assert.NotNull(actual);
        Assert.Equal(DownloadTaskState.CurrentSchemaVersion, actual.SchemaVersion);
        Assert.Equal(state.Version, actual.Version);
        Assert.Equal(state.Basis, actual.Basis);
        Assert.Equal(state.GamePath, actual.GamePath);
        Assert.Equal(state.IsRepair, actual.IsRepair);
        Assert.Equal(state.PatchUrlGroup, actual.PatchUrlGroup);
        Assert.Equal(state.StartedAt, actual.StartedAt);
        Assert.False(File.Exists(directory.DataRoot.DownloadStatePath + ".tmp"));
    }

    [Fact]
    public async Task LoadAsync_UnifiedCheckpoint_RoundTripsWithTheSamePropertyNames()
    {
        using var directory = TestDirectory.Create();
        const string json = """
            {"schemaVersion":1,"version":"1.0.0","basis":"manifest.json","path":"game","repair":true,"patchUrlGroup":"official","startedAt":"2026-07-13T00:00:00Z"}
            """;
        Directory.CreateDirectory(Path.GetDirectoryName(directory.DataRoot.DownloadStatePath)!);
        await File.WriteAllTextAsync(directory.DataRoot.DownloadStatePath, json);
        var store = new DownloadCheckpointStore(directory.DataRoot);

        var state = await store.LoadAsync();
        Assert.NotNull(state);
        Assert.Equal(1, state.SchemaVersion);
        Assert.Equal("game", state.GamePath);
        Assert.True(state.IsRepair);
        await store.SaveAsync(state);

        var saved = await File.ReadAllTextAsync(directory.DataRoot.DownloadStatePath);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(json), System.Text.Json.Nodes.JsonNode.Parse(saved)));
    }

    [Fact]
    public async Task LoadAsync_MalformedCheckpoint_ReturnsNull()
    {
        using var directory = TestDirectory.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(directory.DataRoot.DownloadStatePath)!);
        await File.WriteAllTextAsync(directory.DataRoot.DownloadStatePath, "{");
        var store = new DownloadCheckpointStore(directory.DataRoot);

        var actual = await store.LoadAsync();

        Assert.Null(actual);
    }

    [Theory]
    [InlineData("""{"version":"1.0.0","basis":"manifest.json","path":"game","repair":true,"patchUrlGroup":"official","startedAt":"2026-07-13T00:00:00Z"}""")]
    [InlineData("""{"schemaVersion":2,"version":"1.0.0","basis":"manifest.json","path":"game","repair":true,"patchUrlGroup":"official","startedAt":"2026-07-13T00:00:00Z"}""")]
    public async Task LoadAsync_WhenSchemaVersionMissingOrUnsupported_ReturnsNull(string json)
    {
        using var directory = TestDirectory.Create();
        Directory.CreateDirectory(Path.GetDirectoryName(directory.DataRoot.DownloadStatePath)!);
        await File.WriteAllTextAsync(directory.DataRoot.DownloadStatePath, json);
        var store = new DownloadCheckpointStore(directory.DataRoot);

        var actual = await store.LoadAsync();

        Assert.Null(actual);
    }

    [Fact]
    public async Task Clear_ExistingCheckpoint_RemovesCheckpointAndTemporaryFile()
    {
        using var directory = TestDirectory.Create();
        var path = directory.DataRoot.DownloadStatePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "{}");
        await File.WriteAllTextAsync(path + ".tmp", "{}");
        var store = new DownloadCheckpointStore(directory.DataRoot);

        store.Clear();

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public async Task Clear_WhenCheckpointIsLocked_ReportsFailureAndDiscardsAcrossRestarts()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows sharing rules.");
        using var directory = TestDirectory.Create();
        var store = new DownloadCheckpointStore(directory.DataRoot);
        await store.SaveAsync(new DownloadTaskState
        {
            GamePath = directory.Sub("game"),
            Version = "1.0.0",
            Basis = "manifest.json",
            PatchUrlGroup = PatchUrlGroups.Cafe
        });

        using (File.Open(directory.DataRoot.DownloadStatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(store.Clear);
            Assert.True(File.Exists(directory.DataRoot.DownloadDiscardMarkerPath));
            Assert.Null(await new DownloadCheckpointStore(directory.DataRoot).LoadAsync());
        }

        Assert.Null(await new DownloadCheckpointStore(directory.DataRoot).LoadAsync());
        Assert.False(File.Exists(directory.DataRoot.DownloadStatePath));
        Assert.False(File.Exists(directory.DataRoot.DownloadDiscardMarkerPath));
    }

    [Fact]
    public async Task Clear_WhenDiscardMarkerAlsoFails_SuppressesResumeUntilCleanupSucceeds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses Windows sharing rules.");
        using var directory = TestDirectory.Create();
        var root = directory.DataRoot;
        var store = new DownloadCheckpointStore(root);
        await store.SaveAsync(new DownloadTaskState { Version = "1.0" });
        Directory.CreateDirectory(root.DownloadDiscardMarkerPath);
        using (File.Open(root.DownloadStatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Assert.ThrowsAny<IOException>(store.Clear);
            Assert.Contains(root.DownloadDiscardMarkerPath, error.Message, StringComparison.Ordinal);
            Assert.Null(await store.LoadAsync());
        }

        Directory.Delete(root.DownloadDiscardMarkerPath);
        Assert.Null(await store.LoadAsync());
        Assert.False(File.Exists(root.DownloadStatePath));
    }

    [Fact]
    public async Task SaveAsync_ReplacesDiscardedCheckpointBeforeEnablingResume()
    {
        using var directory = TestDirectory.Create();
        var root = directory.DataRoot;
        var store = new DownloadCheckpointStore(root);
        await store.SaveAsync(new DownloadTaskState { Version = "1.0" });
        await File.WriteAllTextAsync(root.DownloadDiscardMarkerPath, "");
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var next = new DownloadTaskState { Version = "2.0" };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(next, canceled.Token));
        Assert.True(File.Exists(root.DownloadDiscardMarkerPath));
        await store.SaveAsync(next);
        Assert.False(File.Exists(root.DownloadDiscardMarkerPath));
        Assert.Equal("2.0", (await new DownloadCheckpointStore(root).LoadAsync())?.Version);
    }
}
