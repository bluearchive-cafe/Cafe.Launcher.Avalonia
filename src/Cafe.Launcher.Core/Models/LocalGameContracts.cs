using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace Cafe.Launcher.Core.Models;

public sealed class LocalManifest
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("basis")]
    public string? Basis { get; set; }

    [JsonPropertyName("vc")]
    public string? Vc { get; set; }

    [JsonPropertyName("files")]
    public List<ManifestFile> Files { get; set; } = [];
}

public sealed class RemoteManifest
{
    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("file")]
    public List<ManifestFile> File { get; set; } = [];
}

public sealed class ManifestFile
{
    // 属性声明顺序决定序列化后的 JSON 键顺序，必须与官方清单保持一致（path、hash、size、vc）。
    // vc 完整性哈希按该精确顺序计算各字段值（见 OfficialHashService.GetManifestFileHash）；
    // 保持序列化顺序一致可确保官方启动器与本启动器互相读取 manifest.json 时不会误判为损坏。
    [JsonPropertyName("path")]
    public string Path { get => path ??= ""; set => path = value ?? ""; }
    private string? path = "";

    [JsonPropertyName("hash")]
    public string Hash { get => hash ??= ""; set => hash = value ?? ""; }
    private string? hash = "";

    [JsonPropertyName("size")]
    public string Size { get => size ?? "0"; set => size = value; }
    private string? size;

    /// <summary>
    /// 以字节为单位的文件大小，用于展示与本地清单（解析失败时按历史约定回退为 0）。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long SizeBytes => TryParseSizeBytes(out var s) ? s : 0;

    // 远程清单必须显式声明文件大小（即使是 0 字节文件）。读取 Size 不得将缺失或 null 的原始值视作有效声明。
    internal bool TryParseSizeBytes(out long bytes) =>
        long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out bytes);

    [JsonPropertyName("vc")]
    public string? Vc { get; set; }
}

public sealed class GameLauncherConfig
{
    [JsonPropertyName("tag")]
    public string? Tag { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("params")]
    public string[] Params { get => parameters ??= []; set => parameters = value ?? []; }
    private string[] parameters = [];

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("vc")]
    public string? Vc { get; set; }
}
