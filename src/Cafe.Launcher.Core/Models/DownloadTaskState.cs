using System.Text.Json.Serialization;

namespace Cafe.Launcher.Core.Models;

/// <summary>
/// 进行中的游戏下载任务的可序列化状态，用于重启后续传
/// （保存于 <c>games/&lt;gameId&gt;/download-state.json</c>）。
/// </summary>
internal sealed class DownloadTaskState
{
    public const int CurrentSchemaVersion = 1;

    [JsonRequired]
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("basis")]
    public string Basis { get; set; } = "";

    [JsonPropertyName("path")]
    public string GamePath { get; set; } = "";

    [JsonPropertyName("repair")]
    public bool IsRepair { get; set; }

    [JsonPropertyName("patchUrlGroup")]
    public string PatchUrlGroup { get; set; } = PatchUrlGroups.Official;

    [JsonPropertyName("startedAt")]
    public string StartedAt { get; set; } = "";
}
