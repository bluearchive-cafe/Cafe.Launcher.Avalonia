using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.UI.Services;

/// <summary>非致命错误处理的标准化选项。</summary>
public sealed class ErrorHandlingOptions
{
    /// <summary>显示在提示条异常详情之前的自定义操作提示文本。</summary>
    public string? ToastMessage { get; init; }

    /// <summary>是否显示提示条通知，默认为 <see langword="true"/>。</summary>
    public bool ShowToast { get; init; } = true;

    /// <summary>
    /// 可恢复错误提示条中是否包含异常详情。当异常可能暴露资源键等内部实现细节时，应将其设为 <see langword="false"/>。
    /// </summary>
    public bool IncludeExceptionDetails { get; init; } = true;
}

/// <summary>
/// ViewModel 层的集中错误处理服务，统一完成诊断日志记录与可选的提示条通知，
/// 避免各调用点重复编写相同逻辑。
/// </summary>
internal interface IErrorHandlingService
{
    /// <summary>
    /// 记录错误日志并按需显示提示条通知，适用于用户仍可继续操作的可恢复故障。
    /// </summary>
    Task HandleErrorAsync(string context, Exception exception, ErrorHandlingOptions? options = null);
}

/// <summary>
/// 实现可恢复错误处理，负责写入本地诊断日志并向界面发送提示条通知。
/// </summary>
internal sealed class ErrorHandlingService : IErrorHandlingService
{
    private readonly LocalizationService localizer;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly ToastService toastService;

    /// <summary>使用本地化、诊断日志与提示条协作者初始化错误处理服务。</summary>
    public ErrorHandlingService(
        LocalizationService localizer,
        ILauncherDiagnostics diagnostics,
        ToastService toastService)
    {
        this.localizer = localizer;
        this.diagnostics = diagnostics;
        this.toastService = toastService;
    }

    /// <summary>记录可恢复故障的诊断日志，并按选项决定是否向界面展示提示条。</summary>
    public async Task HandleErrorAsync(string context, Exception exception, ErrorHandlingOptions? options = null)
    {
        options ??= new ErrorHandlingOptions();

        await diagnostics.ErrorAsync("ErrorHandling", exception, CancellationToken.None);

        if (options.ShowToast)
        {
            var toastMessage = options.IncludeExceptionDetails
                ? FormatToastMessage(
                    options.ToastMessage ?? context,
                    exception,
                    localizer.T(LocalizationKeys.ErrorNetworkUnavailable),
                    localizer.T(LocalizationKeys.ErrorFakeIpDns))
                : options.ToastMessage ?? context;
            toastService.ShowError(toastMessage);
        }
    }

    /// <summary>
    /// 格式化不含堆栈跟踪与源码位置的用户可读异常摘要。
    /// 网络类异常会替换为友好的本地化归因文案而非原始异常链：无论底层套接字错误如何，
    /// 用户可采取的排查动作一致，具体根因已记录在诊断日志中。
    /// 若异常链携带 Fake-IP DNS 标记（直连请求解析结果全部落入 Fake-IP 网段且随后连接失败，
    /// 见 <see cref="RemoteHttpRequestService.HasFakeIpDnsMarker"/>），则优先使用更具体的 Fake-IP
    /// 引导文案替代通用网络提示，明确告知用户可切换代理模式或启用 TUN。
    /// </summary>
    internal static string FormatToastMessage(
        string? operationMessage,
        Exception exception,
        string networkFailureText,
        string? fakeIpFailureText = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (!string.IsNullOrEmpty(fakeIpFailureText)
            && RemoteHttpRequestService.HasFakeIpDnsMarker(exception))
        {
            return string.IsNullOrWhiteSpace(operationMessage)
                ? fakeIpFailureText
                : $"{operationMessage.Trim()}：{fakeIpFailureText}";
        }

        if (IsNetworkFamily(exception))
        {
            return string.IsNullOrWhiteSpace(operationMessage)
                ? networkFailureText
                : $"{operationMessage.Trim()}：{networkFailureText}";
        }

        var message = new StringBuilder(operationMessage?.Trim());
        var isFirstException = true;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var exceptionType = current.GetType().Name;
            var exceptionDetail = string.IsNullOrWhiteSpace(current.Message)
                ? exceptionType
                : $"{exceptionType}：{current.Message}";

            if (isFirstException && message.Length > 0)
            {
                message.Append('（').Append(exceptionType).Append('）');
                if (!string.IsNullOrWhiteSpace(current.Message))
                {
                    message.Append('：').Append(current.Message);
                }
            }
            else if (isFirstException)
            {
                message.Append(exceptionDetail);
            }
            else
            {
                message.Append(" → ").Append(exceptionDetail);
            }

            isFirstException = false;
        }

        return message.ToString();
    }

    /// <summary>
    /// 判定最外层异常是否属于网络家族。超时常以 TaskCanceledException 呈现，
    /// 用户能采取的动作与连接失败相同，归入同一文案；内层异常不改写判定，
    /// 保留原有「类型：消息」链的诊断价值（IO 家族的失败由调用点给出专属文案）。
    /// </summary>
    private static bool IsNetworkFamily(Exception exception) =>
        exception is HttpRequestException
            or HttpIOException
            or SocketException
            or WebException
            or TimeoutException
            or TaskCanceledException;
}
