using System.Text.Json.Nodes;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameDeviceOptionTests
{
    [Fact]
    public async Task ApplyAsync_SetsWindowedModeAndPreservesOtherOptions()
    {
        using var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "DeviceOption");
        await File.WriteAllTextAsync(path, """{"ScreenModeType":0,"ScreenRatioType":2,"windowRect":{"x":375,"m_Width":800,"m_Height":600},"sound":true}""");

        await GameDeviceOption.ApplyAsync(path, GameWindowModes.Windowed, (1280, 720));
        var options = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Equal(1, options["ScreenModeType"]!.GetValue<int>());
        Assert.Equal(2, options["ScreenRatioType"]!.GetValue<int>());

        Assert.Equal(1280, options["windowRect"]!["m_Width"]!.GetValue<int>());
        Assert.Equal(720, options["windowRect"]!["m_Height"]!.GetValue<int>());

        Assert.Equal(375, options["windowRect"]!["x"]!.GetValue<int>());
        Assert.True(options["sound"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ApplyAsync_CanReturnFromWindowedToFullscreenWithoutChangingWindowRect()
    {
        using var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "DeviceOption");
        await File.WriteAllTextAsync(path, """{"ScreenModeType":1,"ScreenRatioType":1,"windowRect":{"m_Width":1280,"m_Height":720},"sound":true}""");

        await GameDeviceOption.ApplyAsync(path, GameWindowModes.Fullscreen);
        var options = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Equal(0, options["ScreenModeType"]!.GetValue<int>());
        Assert.Equal(1, options["ScreenRatioType"]!.GetValue<int>());
        Assert.Equal(1280, options["windowRect"]!["m_Width"]!.GetValue<int>());
        Assert.Equal(720, options["windowRect"]!["m_Height"]!.GetValue<int>());
        Assert.True(options["sound"]!.GetValue<bool>());

        await GameDeviceOption.ApplyAsync(path, GameWindowModes.Windowed, (1600, 900));
        options = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Equal(1, options["ScreenModeType"]!.GetValue<int>());
        Assert.Equal(1600, options["windowRect"]!["m_Width"]!.GetValue<int>());
    }

    [Fact]
    public async Task ApplyAsync_PreservesMissingRatioAndHonorsCancellation()
    {
        using var directory = TestDirectory.Create();
        var path = directory.Sub("DeviceOption");
        const string original = """{"ScreenModeType":0}""";
        await File.WriteAllTextAsync(path, original);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GameDeviceOption.ApplyAsync(path, GameWindowModes.Windowed, cancellationToken: new CancellationToken(true)));
        Assert.Equal(original, await File.ReadAllTextAsync(path));
        await GameDeviceOption.ApplyAsync(path, GameWindowModes.Windowed);
        var options = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        Assert.Null(options["ScreenRatioType"]);
        Assert.Equal(1, options["ScreenModeType"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(GameWindowModes.Default, "{ \"ScreenModeType\": 0 }")]
    [InlineData(GameWindowModes.Minimized, "{ \"ScreenModeType\": 0 }")]
    [InlineData(GameWindowModes.Maximized, "{ \"ScreenModeType\": 0 }")]
    [InlineData(GameWindowModes.Windowed, "{ \"ScreenModeType\": 1 }")]
    [InlineData(GameWindowModes.Windowed, "{ \"ScreenModeType\": 3 }")]
    [InlineData(GameWindowModes.Windowed, "{}")]
    [InlineData(GameWindowModes.Fullscreen, "{broken")]
    [InlineData("unknown", "{ \"ScreenModeType\": 0 }")]
    [InlineData(GameWindowModes.Windowed, "{broken")]
    public async Task ApplyAsync_LeavesMissingOrUnmanagedFileAlone(string mode, string content)
    {
        using var directory = TestDirectory.Create();
        var path = Path.Combine(directory, "DeviceOption");
        await GameDeviceOption.ApplyAsync(path, mode);
        Assert.False(File.Exists(path));
        await File.WriteAllTextAsync(path, content);
        await GameDeviceOption.ApplyAsync(path, mode);
        Assert.Equal(content, await File.ReadAllTextAsync(path));
    }
}
