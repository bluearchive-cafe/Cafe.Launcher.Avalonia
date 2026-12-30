using System;
using System.Globalization;
using System.Text.Json.Serialization;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core;

namespace Cafe.Launcher.UI.Services.Diagnostics;

/// <summary>描述一次不可恢复的启动器崩溃的可序列化快照。</summary>
public sealed record CrashReport
{
    /// <summary>
    /// 三处快照构造（正常持久化路径、日志不可用时的瞬态报告、读不到快照时的占位报告）共用的
    /// 构建身份字段：版本、提交、UI 区域性。OS 描述、异常类型与细节三者各不相同，由调用方传入。
    /// </summary>
    /// <remarks>
    /// 构建身份必须只有一处：版本与提交由宿主注入的 <see cref="LauncherBuildIdentity"/> 提供，
    /// 漏填会让用户回报的快照指不到具体构建（缺省时留空，不猜）。
    /// </remarks>
    public static CrashReport Build(
        string id,
        DateTimeOffset occurredAt,
        string source,
        string operatingSystem,
        string exceptionType,
        string technicalDetails,
        LauncherBuildIdentity? buildIdentity = null) => new()
        {
            Id = id,
            OccurredAt = occurredAt,
            Source = source,
            AppVersion = buildIdentity?.LauncherVersion ?? "",
            BuildSha = buildIdentity?.CommitSha ?? "",
            OperatingSystem = operatingSystem,
            UiCulture = CultureInfo.CurrentUICulture.Name,
            ExceptionType = exceptionType,
            TechnicalDetails = technicalDetails
        };

    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string Id { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public required string Source { get; init; }

    public required string AppVersion { get; init; }

    /// <summary>生成该崩溃构建所对应的提交哈希，用于定位具体构建版本。</summary>
    public required string BuildSha { get; init; }

    public required string OperatingSystem { get; init; }

    public required string UiCulture { get; init; }

    public required string ExceptionType { get; init; }

    public required string TechnicalDetails { get; init; }

    /// <summary>
    /// 持久化快照的绝对路径。仅在运行时使用：所有读取方都从调用方获取路径（崩溃报告进程通过命令行参数接收，
    /// <see cref="CrashReportStore.TryRead"/> 按传入参数重新推导），将其序列化只会把包含操作系统账户名的
    /// 用户目录路径写入本应可安全分享的崩溃文档。
    /// </summary>
    [JsonIgnore]
    public string SnapshotPath { get; init; } = "";
}
