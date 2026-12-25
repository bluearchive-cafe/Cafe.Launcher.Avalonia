using System;
using System.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// Opens URLs in the system browser. Only browser links and mail links are allowed;
/// file://, cmd://, and other schemes that could trigger arbitrary process execution
/// are rejected.
/// </summary>
internal static class ExternalLinkService
{
    /// <summary>
    /// Opens a URL in the system browser. Only http, https, and mailto schemes are allowed.
    /// </summary>
    public static void Open(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        if (!TryCreateAllowedUri(url, out var uri))
        {
            LauncherLog.LogSync("ExternalLink", "Scheme validation blocked external link.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            LauncherLog.LogSync("ExternalLink", $"Failed to open external link ({DescribeUriForLog(uri)}): {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// Strips query, fragment and userinfo (and mailto address) before a URL reaches logs,
    /// because unified logs are included in every diagnostic export.
    /// </summary>
    internal static string DescribeUriForLog(Uri? uri)
    {
        if (uri is null)
        {
            return "unknown";
        }

        return uri.Scheme == "mailto"
            ? "mailto"
            : uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
    }

    public static bool TryCreateAllowedUri(string url, out Uri uri)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri!))
        {
            return false;
        }

        return uri.Scheme is "http" or "https" or "mailto";
    }
}
