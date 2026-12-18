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
    // Property declaration order defines the serialized JSON key order, which MUST match the
    // official manifest (path, hash, size, vc). The vc integrity hash is computed over the
    // values in this exact order (see OfficialHashService.GetManifestFileHash); keeping the
    // serialization order identical lets the official and rewritten launchers read each
    // other's manifest.json without flagging it corrupted.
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
    /// Size in bytes with the historical zero fallback for display and local manifests.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long SizeBytes => TryParseSizeBytes(out var s) ? s : 0;

    // Remote manifests must explicitly declare even a zero-byte file. Reading Size must
    // never turn a missing or null wire value into a valid declaration.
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
