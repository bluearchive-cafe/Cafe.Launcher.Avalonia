using System;
using System.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 在系统默认浏览器或邮件客户端中打开外部链接。仅允许 http、https 与 mailto 协议；
/// 拒绝 file://、cmd:// 等可能触发任意进程执行的协议。
/// </summary>
internal static class ExternalLinkService
{
    /// <summary>
    /// 使用系统默认程序打开外部 URL，仅允许 http、https 与 mailto 协议。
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
    /// 在写入日志前剥离 URL 中的查询参数、片段、用户信息及 mailto 地址，
    /// 避免敏感信息随统一日志进入诊断导出包。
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
