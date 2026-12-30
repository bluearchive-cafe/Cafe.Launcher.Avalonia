using System.Text.Json;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

/// <summary>
/// 守护与官方启动器逐字节一致的 vc 校验兼容性。下方期望值均直接采自官方 BlueArchive_JP 启动器（v1.7.2）
/// 生成的 manifest.json / game-launcher-config.json。一旦失配，共享游戏目录时官方启动器与本启动器会互相将本地状态判为损坏。
/// </summary>
public sealed class OfficialHashServiceTests
{
    [Fact]
    public void GetManifestFileHash_MatchesOfficialLauncherValue()
    {
        // 官方键序为 path、hash、size -> vc = MD5("path;hash;size").Base64
        var file = new ManifestFile
        {
            Path = "/BlueArchive.exe",
            Hash = "3728022668935248752",
            Size = "653824"
        };

        Assert.Equal("Y9wcFnJEDjSOmyEb+MZbVg==", OfficialHashService.GetManifestFileHash(file));

        file.Vc = OfficialHashService.GetManifestFileHash(file);
        Assert.True(OfficialHashService.IsManifestFileHashValid(file));
    }

    [Fact]
    public void GetManifestInfoHash_MatchesOfficialLauncherValue()
    {
        var hash = OfficialHashService.GetManifestInfoHash(
            "BlueArchive_JP",
            "1.70.0",
            "prod/ZIP_TEMP/BlueArchive_JP_TEMP/BlueArchive_JP-1.70.436321-game.zip");

        Assert.Equal("Atlr5dlO+GQmTpjmHGGGLQ==", hash);
    }

    [Fact]
    public void GetGameConfigHash_MatchesOfficialLauncherValue()
    {
        var config = new GameLauncherConfig
        {
            Tag = "BlueArchive_JP",
            Name = "xldr_BlueArchiveOnline_JP_loader_x64",
            Params = ["BlueArchive.exe"],
            Version = "1.70.0"
        };

        Assert.Equal("jeQcbtiEIHEKA2k6s2fw5A==", OfficialHashService.GetGameConfigHash(config));
        Assert.True(OfficialHashService.IsGameConfigHashValid(
            new GameLauncherConfig
            {
                Tag = config.Tag,
                Name = config.Name,
                Params = config.Params,
                Version = config.Version,
                Vc = "jeQcbtiEIHEKA2k6s2fw5A=="
            }));
    }

    [Fact]
    public void ManifestFile_SerializedKeyOrder_MatchesOfficialManifestOrder()
    {
        // 官方启动器对反序列化对象的 Object.values(file) 计算 vc，因此序列化键序属于互通契约的一部分。
        // 调换属性顺序不会破坏本启动器自身的读取（GetManifestFileHash 按显式字段取值），
        // 但会导致官方启动器无法通过本启动器写入的 manifest 校验。
        var json = JsonSerializer.Serialize(new ManifestFile
        {
            Path = "data/a.bin",
            Hash = "1",
            Size = "2",
            Vc = "vc"
        });

        Assert.Equal(["path", "hash", "size", "vc"], ReadKeyOrder(json));
    }

    [Fact]
    public void GameLauncherConfig_SerializedKeyOrder_MatchesOfficialConfigOrder()
    {
        var json = JsonSerializer.Serialize(new GameLauncherConfig
        {
            Tag = "tag",
            Name = "name",
            Params = ["param"],
            Version = "version",
            Vc = "vc"
        });

        Assert.Equal(["tag", "name", "params", "version", "vc"], ReadKeyOrder(json));
    }

    private static string[] ReadKeyOrder(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
    }
}
