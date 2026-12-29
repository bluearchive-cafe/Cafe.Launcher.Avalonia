using System;
using System.Collections.Generic;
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
/// Builds and writes the <c>system-info.json</c> summary entry inside a diagnostic log export archive.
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
            DateTimeOffset.Now.ToString("O"),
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
                manifest.Window.From?.ToString("O"),
                manifest.Window.To?.ToString("O"),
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
    /// The desktop session the export ran in, or null where none is declared. Wine/UMU guidance
    /// differs by Wayland/X11 and desktop, and the P0-A verification record asks for it, so it is
    /// recorded rather than inferred.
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
        ExportDocument Export);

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
