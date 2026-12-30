using System;
using Cafe.Launcher.Core;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 兼容前缀的使用元数据：记录创建时间、最近运行器与版本、最近 Proton、最近一次启动时间与次数。
/// 仅作记录，不做任何自动迁移——版本变化不等于必须迁移，元数据也不保证前缀可回滚。
/// 自定义前缀的所有权仍归用户所有：元数据仅写入启动器数据根目录，不向用户的 prefix 目录写入任何文件。
/// </summary>
internal sealed record PrefixMetadata(
    string PrefixPath,
    string GameId,
    string RunnerId,
    string? RunnerVersion,
    string? ProtonPath,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastLaunchedAt,
    int LaunchCount);

/// <summary>
/// 最近一次启动所用前缀的元数据存储：单文件、每次启动覆盖，前缀变化即重置创建信息与计数。
/// 写入失败不影响启动。
/// </summary>
internal sealed class PrefixMetadataStore
{
    private readonly LauncherDataRoot dataRoot;
    private readonly LauncherBuildIdentity? buildIdentity;

    /// <summary>初始化前缀元数据存储。</summary>
    /// <param name="dataRoot">启动器数据根目录，用于定位前缀元数据文件路径。</param>
    /// <param name="buildIdentity">写入元数据的启动器构建标识（用于记录启动器版本）；为空时版本字段留空。</param>
    public PrefixMetadataStore(LauncherDataRoot dataRoot, LauncherBuildIdentity? buildIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.dataRoot = dataRoot;
        this.buildIdentity = buildIdentity;
    }

    internal string FilePath => dataRoot.PrefixMetadataPath;

    /// <summary>
    /// 记录一次启动使用的组合并返回元数据。与前一条记录同前缀时保留创建时间并累加次数，否则
    /// 视作新前缀重新开始。不做自动迁移。
    /// </summary>
    internal PrefixMetadata Record(
        string prefixPath,
        string gameId,
        string runnerId,
        string? runnerVersion,
        string? protonPath)
    {
        string normalized;
        try
        {
            normalized = Path.GetFullPath(prefixPath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalized = prefixPath;
        }

        var now = DateTimeOffset.UtcNow;
        var (createdAt, launchCount) = ReadPrevious(normalized);
        var metadata = new PrefixMetadata(
            normalized,
            gameId,
            runnerId,
            runnerVersion,
            protonPath,
            createdAt ?? now,
            now,
            launchCount + 1);
        TryWrite(metadata);
        return metadata;
    }

    private (DateTimeOffset? CreatedAt, int LaunchCount) ReadPrevious(string prefixPath)
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return (null, 0);
            }

            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = document.RootElement;
            if (!root.TryGetProperty("prefixPath", out var stored)
                || !string.Equals(stored.GetString(), prefixPath, GamePathValidator.PathComparison))
            {
                return (null, 0);
            }

            var createdAt = root.TryGetProperty("createdAt", out var created)
                && created.GetString() is { } text
                && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                    ? (DateTimeOffset?)parsed
                    : null;
            var launchCount = root.TryGetProperty("launchCount", out var count) && count.TryGetInt32(out var value)
                ? value
                : 0;
            return (createdAt, launchCount);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return (null, 0);
        }
    }

    private void TryWrite(PrefixMetadata metadata)
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var payload = new PrefixMetadataDocument(
                PrefixMetadataDocument.CurrentSchemaVersion,
                metadata.PrefixPath,
                metadata.GameId,
                metadata.RunnerId,
                metadata.RunnerVersion,
                metadata.ProtonPath,
                buildIdentity?.LauncherVersion ?? "",
                metadata.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                metadata.LastLaunchedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                metadata.LaunchCount);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(payload, CoreCamelStorageJsonContext.Default.PrefixMetadataDocument));
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // 诊断增强：元数据写不进去不影响启动。
        }
    }

    internal sealed record PrefixMetadataDocument(
        int SchemaVersion,
        string PrefixPath,
        string GameId,
        string RunnerId,
        string? RunnerVersion,
        string? ProtonPath,
        string LauncherVersion,
        string CreatedAt,
        string LastLaunchedAt,
        int LaunchCount)
    {
        public const int CurrentSchemaVersion = 1;
    }
}
