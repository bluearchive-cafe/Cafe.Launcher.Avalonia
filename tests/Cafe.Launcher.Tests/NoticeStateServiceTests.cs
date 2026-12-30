using System.Text.Json.Nodes;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class NoticeStateServiceTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task ReadShownNoticesAsync_WhenFileMissing_ReturnsEmpty()
    {
        var service = new NoticeStateService(tempDir.DataRoot);

        var result = await service.ReadShownNoticesAsync();

        Assert.Empty(result);
    }

    [Fact]
    public async Task SaveAndRead_RoundTripsWithUnifiedSchema()
    {
        var service = new NoticeStateService(tempDir.DataRoot);

        await service.SaveShownNoticeAsync("hash1");
        await service.SaveShownNoticeAsync("hash2");
        await service.SaveShownNoticeAsync("hash1"); // 重复项

        var result = await service.ReadShownNoticesAsync();

        Assert.Equal(2, result.Count);
        Assert.Contains("hash1", result);
        Assert.Contains("hash2", result);

        var raw = JsonNode.Parse(await File.ReadAllTextAsync(tempDir.DataRoot.NoticeStatePath))!.AsObject();
        Assert.Equal(1, raw["schemaVersion"]!.GetValue<int>());
        var hashes = raw["hashes"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        Assert.Equal(["hash1", "hash2"], hashes);
    }

    [Fact]
    public async Task SaveShownNoticeAsync_WhenFileCorrupt_RecoversWithoutThrowing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(tempDir.DataRoot.NoticeStatePath)!);
        await File.WriteAllTextAsync(tempDir.DataRoot.NoticeStatePath, "not valid json");
        var service = new NoticeStateService(tempDir.DataRoot);

        var exception = await Record.ExceptionAsync(
            () => service.SaveShownNoticeAsync("hash1"));
        Assert.Null(exception);
        Assert.Equal(["hash1"], (await service.ReadShownNoticesAsync()).ToArray());
    }

    [Fact]
    public async Task ReadShownNoticesAsync_WhenFileCorrupt_ReturnsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(tempDir.DataRoot.NoticeStatePath)!);
        await File.WriteAllTextAsync(tempDir.DataRoot.NoticeStatePath, "{{{broken json");
        var service = new NoticeStateService(tempDir.DataRoot);

        var result = await service.ReadShownNoticesAsync();

        Assert.Empty(result);
    }

    [Theory]
    [InlineData("""{"hashes":["hash1"]}""")]
    [InlineData("""{"schemaVersion":2,"hashes":["hash1"]}""")]
    public async Task ReadShownNoticesAsync_WhenSchemaVersionMissingOrUnsupported_ReturnsEmpty(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(tempDir.DataRoot.NoticeStatePath)!);
        await File.WriteAllTextAsync(tempDir.DataRoot.NoticeStatePath, json);
        var service = new NoticeStateService(tempDir.DataRoot);

        var result = await service.ReadShownNoticesAsync();

        Assert.Empty(result);
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }
}
