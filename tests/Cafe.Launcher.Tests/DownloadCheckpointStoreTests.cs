using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public sealed class DownloadCheckpointStoreTests
{
    [Fact]
    public async Task SaveAsync_ValidState_ReplacesCheckpointAtomically()
    {
        var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "download_state.json");
        var store = new DownloadCheckpointStore( TestDataRoot.ForFile(path) );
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
        Assert.Equal(state.Version, actual.Version);
        Assert.Equal(state.Basis, actual.Basis);
        Assert.Equal(state.GamePath, actual.GamePath);
        Assert.Equal(state.IsRepair, actual.IsRepair);
        Assert.Equal(state.PatchUrlGroup, actual.PatchUrlGroup);
        Assert.Equal(state.StartedAt, actual.StartedAt);
        Assert.False(File.Exists(path + ".tmp"));
        directory.Dispose();
    }

    [Fact]
    public async Task LoadAsync_ExistingUiCheckpoint_RoundTripsWithTheSamePropertyNames()
    {
        using var directory = TestDirectory.Create();
        const string json = """
            {"version":"1.0.0","basis":"manifest.json","path":"game","repair":true,"patchUrlGroup":"official","startedAt":"2026-07-13T00:00:00Z"}
            """;
        await File.WriteAllTextAsync(directory.DataRoot.DownloadStatePath, json);
        var store = new DownloadCheckpointStore(directory.DataRoot);

        var state = await store.LoadAsync();
        Assert.NotNull(state);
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
        var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "download_state.json");
        await File.WriteAllTextAsync(path, "{");
        var store = new DownloadCheckpointStore( TestDataRoot.ForFile(path) );

        var actual = await store.LoadAsync();

        Assert.Null(actual);
        directory.Dispose();
    }

    [Fact]
    public async Task Clear_ExistingCheckpoint_RemovesCheckpointAndTemporaryFile()
    {
        var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "download_state.json");
        await File.WriteAllTextAsync(path, "{}");
        await File.WriteAllTextAsync(path + ".tmp", "{}");
        var store = new DownloadCheckpointStore( TestDataRoot.ForFile(path) );

        store.Clear();

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));
        directory.Dispose();
    }
}
