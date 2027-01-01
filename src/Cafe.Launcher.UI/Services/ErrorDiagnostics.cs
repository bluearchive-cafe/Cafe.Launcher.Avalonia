using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;

namespace Cafe.Launcher.UI.Services;

internal interface IErrorDiagnostics
{
    Task RecordAsync(string context, Exception exception);
}

/// <summary>调用方决定反馈位置。诊断只收集结构化字段，排除异常原文、请求和环境变量。</summary>
internal sealed class ErrorDiagnostics(ILauncherDiagnostics diagnostics) : IErrorDiagnostics
{
    public Task RecordAsync(string context, Exception exception) =>
        RecordAsync(diagnostics, "Launcher", context, exception);

    // 保留日志分类，但不把原始异常（包括 InnerException 和 Data）交给日志格式化程序。
    internal static Task RecordAsync(ILauncherDiagnostics sink, string category, string context, Exception exception) =>
        sink.ErrorAsync(category, context, new InvalidOperationException(Describe(exception)), CancellationToken.None);

    internal static string Describe(Exception exception)
    {
        var details = new StringBuilder();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (details.Length > 0) details.AppendLine();
            details.Append(current.GetType().Name).Append(CultureInfo.InvariantCulture, $" (0x{current.HResult:X8})");
            if (current is HttpRequestException { StatusCode: { } status }) details.Append(CultureInfo.InvariantCulture, $" HTTP {(int)status}");
            if (current is SocketException socket) details.Append(CultureInfo.InvariantCulture, $" {socket.SocketErrorCode}");
        }
        return details.ToString();
    }

    internal static string UserMessage(LocalizationService localizer, LocalizationKeys operation, Exception? exception)
    {
        var message = localizer.T(operation);
        if (exception is not null && RemoteHttpRequestService.HasFakeIpDnsMarker(exception))
            return $"{message} {localizer.T(LocalizationKeys.ErrorFakeIpDns)}";
        return exception is HttpRequestException or HttpIOException or SocketException or WebException or TimeoutException or TaskCanceledException
            ? $"{message} {localizer.T(LocalizationKeys.ErrorNetworkUnavailable)}" : message;
    }
}
