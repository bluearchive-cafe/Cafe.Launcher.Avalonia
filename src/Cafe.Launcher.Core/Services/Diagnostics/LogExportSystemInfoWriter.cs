using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 构建并向诊断日志导出归档中写入 <c>system-info.json</c> 摘要条目。
/// </summary>
internal static class LogExportSystemInfoWriter
{
    internal static void Write(
        ZipArchive zip,
        LogExportOptions options,
        LogExportArchiveBuilder.ExportManifest manifest,
        LauncherBuildIdentity? buildIdentity,
        GraphicsInfo? graphics,
        IReadOnlyList<ProtonBuild>? protonBuilds,
        string? runningProtonBuild)
    {
        var systemInfo = new SystemInfoDocument(
            SystemInfoDocument.CurrentSchemaVersion,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            buildIdentity?.LauncherVersion ?? "",
            buildIdentity?.CommitSha ?? "",
            Environment.OSVersion.ToString(),
            RuntimeInformation.FrameworkDescription,
            buildIdentity?.BuildConfiguration ?? "",
            ReadDesktopSession(),
            graphics is null ? null : new GraphicsDocument(graphics.Vulkan, graphics.OpenGl),
            protonBuilds is { Count: > 0 } ? protonBuilds : null,
            runningProtonBuild,
            new ExportDocument(
                options.Range.ToString(),
                manifest.Window.From?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                manifest.Window.To?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                options.IncludeCrashReports,
                options.IncludeUserData,
                manifest.Entries,
                manifest.Skipped.Select(skip => new SkippedDocument(
                    skip.EntryName,
                    skip.Failure.GetType().Name))));
        var json = JsonSerializer.Serialize(systemInfo, LogExportJsonContext.Default.SystemInfoDocument);
        var entry = zip.CreateEntry("system-info.json");
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, Encoding.UTF8);
        writer.Write(json);
    }

    /// <summary>
    /// 读取导出时所处的桌面会话环境变量；未声明任何会话变量时返回 <see langword="null"/>。
    /// Wine/UMU 排查需明确区分 Wayland/X11 与桌面环境，因此直接记录原始环境而非猜测。
    /// </summary>
    private static DesktopSessionDocument? ReadDesktopSession()
    {
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
        var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var x11Display = Environment.GetEnvironmentVariable("DISPLAY");
        if (string.IsNullOrWhiteSpace(sessionType)
            && string.IsNullOrWhiteSpace(desktop)
            && string.IsNullOrWhiteSpace(waylandDisplay)
            && string.IsNullOrWhiteSpace(x11Display))
        {
            return null;
        }

        return new DesktopSessionDocument(
            sessionType,
            desktop,
            !string.IsNullOrWhiteSpace(waylandDisplay),
            !string.IsNullOrWhiteSpace(x11Display));
    }

    internal sealed record SystemInfoDocument(
        int SchemaVersion,
        string Timestamp,
        string Version,
        string CommitSha,
        string Os,
        string Framework,
        string BuildConfig,
        DesktopSessionDocument? Session,
        GraphicsDocument? Graphics,
        IReadOnlyList<ProtonBuild>? ProtonBuilds,
        string? RunningProtonBuild,
        ExportDocument Export)
    {
        public const int CurrentSchemaVersion = 1;
    }

    internal sealed record DesktopSessionDocument(string? Type, string? Desktop, bool WaylandDisplay, bool X11Display);

    internal sealed record GraphicsDocument(
        string? Vulkan,
        [property: JsonPropertyName("opengl")] string? OpenGl);

    internal sealed record ExportDocument(
        string Range,
        string? From,
        string? To,
        bool IncludeCrashReports,
        bool IncludeUserData,
        IReadOnlyList<string> Entries,
        IEnumerable<SkippedDocument> Skipped);

    internal sealed record SkippedDocument(string Entry, string Reason);
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LogExportSystemInfoWriter.SystemInfoDocument))]
internal sealed partial class LogExportJsonContext : JsonSerializerContext;
