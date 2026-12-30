using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 面向远程 JSON 与流式拉取的出站 HTTP 传输模块（服务于 API、更新、资源面板与图片缓存客户端）：
/// 每次调用统一执行租约获取、URL 校验、手动重定向循环、状态码校验与缓冲/流式读取保障。
/// 调用方只需说明要拉取的目标 URI 与可选策略，本传输层负责安全获取——包括代理感知租约、
/// 按单次 URI 出口方式判定的 SSRF 校验、手动重定向、非 2xx 拒绝、带上下文诊断的
/// 有界 JSON 缓冲与空闲读取停顿预算。
/// </summary>
/// <remarks>
/// <para>接口契约（调用方必须了解的行为）：</para>
/// <para><b>错误模式：</b>DNS 解析失败、非 2xx 响应、重定向超限、HTTPS→HTTP 降级尝试，以及正文读取中断、
/// 停顿、总超时或超限时抛出 <see cref="HttpRequestException"/>；正文不是合法 JSON 时抛出
/// <see cref="JsonException"/>（错误消息包含不含查询字符串的请求 URL、状态码、Content-Type 与字节预览）；
/// 调用方取消或租约超时抛出 <see cref="TaskCanceledException"/>；URL 校验器拒绝目标
/// （scheme、端口、userinfo、localhost、私网地址等）时抛出 <see cref="InvalidOperationException"/>。
/// 传输层不引入其他自定义异常类型。</para>
/// <para><b>重试策略：</b>每次重试都会重新申请连接租约，不会复用已失败的连接。
/// <see cref="RemoteRequestOptions.RetryScope"/> 决定哪些失败可重试，
/// <see cref="RemoteRequestOptions.MaxAttempts"/> 限定总尝试次数（1 表示不重试），
/// 退避等待可注入以便测试无需真实等待。业务信封错误码属于调用方职责，不在此处重试。</para>
/// <para><b>流式读取：</b><see cref="GetStreamAsync"/> 在校验响应头后立即返回；
/// 返回的 <see cref="RemoteBody.Content"/> 持有响应消息及其连接租约，必须由调用方释放。
/// 每次读取均受停顿预算约束，静默断流会抛出 <see cref="HttpRequestException"/> 而不会永久挂起。</para>
/// <para><b>作用域边界（两条刻意分离的出站通道）：</b>本模块服务于上述 JSON 与流式拉取场景。
/// 游戏文件下载通道是另一条独立出口：由批次级的 <see cref="IDownloadTransportSource"/> /
/// <see cref="IDownloadTransport"/> 包装同一处理器池的长超时租约，仅共享逐跳发送核心
/// （<see cref="RemoteHttpRequestService"/>），并自行维护状态码与缓冲策略。两条通道边界
/// 刻意分离，此处声明的保障不适用于下载通道，未经重新评审不得合并。</para>
/// </remarks>
public interface IRemoteHttpTransport
{
    Task<T?> GetJsonAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<RemoteBody> GetStreamAsync(
        Uri uri,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 允许触发重试的失败范围。各档位对应启动器调用方的实际语义，瞬时状态码分类（408/429/5xx）
/// 与 <c>LauncherApiClient.IsRetryableRequestFailure</c> 一致。所有档位均排除确定性的无响应失败
/// （重定向超限、缺少 Location、HTTPS→HTTP 降级、正文超限），因为对同一目标重试无法改变结果。
/// </summary>
public enum RemoteRetryScope
{
    /// <summary>从不重试。<see cref="RemoteRequestOptions.MaxAttempts"/> 必须为 1。</summary>
    None = 0,

    /// <summary>
    /// 仅在完全未获得响应时重试：连接级 <see cref="HttpRequestException"/>（状态码为 null）
    /// 或 HttpClient 超时（<see cref="TaskCanceledException"/>）。适用于状态码校验位于重试循环之外的场景。
    /// </summary>
    Network,

    /// <summary>
    /// 在 <see cref="Network"/> 基础上，额外重试 JSON 解析失败与瞬时 HTTP 状态码（408、429、5xx）。
    /// 适用于清单与接口信封拉取：服务端要求稍后重试时再次请求，而 404 等明确响应立即返回错误。
    /// </summary>
    Transient
}

/// <summary>
/// <see cref="IRemoteHttpTransport"/> 的单次调用策略。所有字段均有默认值，
/// 使用默认策略时可不传入选项。
/// </summary>
public sealed record RemoteRequestOptions
{
    /// <summary>
    /// 覆盖本次调用从启动器设置解析出的代理模式。
    /// 例如图片缓存直连路径通过此项固定为 <see cref="Cafe.Launcher.Core.Models.ProxyModes.Direct"/>。
    /// </summary>
    public string? ProxyMode { get; init; }

    /// <summary>包含首次请求在内的总尝试次数。当 <see cref="RetryScope"/> 为 <see cref="RemoteRetryScope.None"/> 时必须为 1。</summary>
    public int MaxAttempts { get; init; } = 1;

    /// <summary>
    /// 第 <c>i</c> 次重试前的等待时长（从 0 开始）。当 <see cref="MaxAttempts"/> 大于 1 时必须提供，
    /// 不设隐式默认退避策略。
    /// </summary>
    public Func<int, TimeSpan>? Backoff { get; init; }

    /// <summary>可重试的失败范围。仅在 <see cref="MaxAttempts"/> 大于 1 时生效。</summary>
    public RemoteRetryScope RetryScope { get; init; } = RemoteRetryScope.Network;

    /// <summary>
    /// 在发送每个请求前对其进行配置。每次重试与每次重定向跳都会重新调用，
    /// 以便重新计算带时间戳签名的请求头（如嵌入当前 Unix 时间的 API 授权头）而非重放旧头。
    /// </summary>
    public Action<HttpRequestMessage>? ConfigureRequest { get; init; }

    /// <summary>
    /// 本次调用的租约超时（在仅读取响应头模式下覆盖直到收到响应头的耗时）。为 null 时使用工厂默认值。
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// 除单次读取空闲预算外，读取完整响应正文的总墙钟时长上限。
    /// 对 <see cref="IRemoteHttpTransport.GetJsonAsync{T}"/>，为 null 时应用
    /// <see cref="RemoteHttpTransport.DefaultTotalBodyTimeout"/>（JSON 为有界元数据）；
    /// 对 <see cref="IRemoteHttpTransport.GetStreamAsync"/>，为 null 时不设总上限，
    /// 以便支持任意大小的流式下载并由调用方自行控制节奏（图片拉取会显式指定上限）。
    /// </summary>
    public TimeSpan? TotalBodyTimeout { get; init; }
}

/// <summary>
/// 已校验的流式响应正文。<see cref="Content"/> 拥有响应消息及其连接租约，
/// 释放它即释放本次调用持有的全部资源。
/// </summary>
public readonly record struct RemoteBody(Stream Content, long? DeclaredContentLength);

/// <summary>
/// 执行经校验、代理感知的远程 HTTP 请求，并统一管理重定向、重试、响应生命周期、
/// 缓冲与正文停顿策略。
/// </summary>
internal sealed partial class RemoteHttpTransport : IRemoteHttpTransport
{
    private readonly Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync;
    private readonly RemoteHttpUrlValidator urlValidator;
    private readonly Func<string> resolveProxyMode;
    private readonly Func<TimeSpan, CancellationToken, Task>? delayAsync;
    private readonly TimeSpan? idleReadTimeout;
    private readonly TimeSpan defaultTotalBodyTimeout;

    /// <summary>
    /// 缓冲 JSON 调用的默认正文总时长上限。仅靠空闲超时只能约束停顿的读取，
    /// 持续慢速滴流仍会不断重置空闲计时，把 64 MiB 上限的正文拖长至数小时；
    /// 元数据载荷在正常链路上数秒内即可完成，2 分钟既足够宽裕又能兜底单次尝试总耗时。
    /// </summary>
    internal static readonly TimeSpan DefaultTotalBodyTimeout = TimeSpan.FromMinutes(2);

    /// <summary>生产环境构造函数：从启动器设置解析代理模式，并从共享工厂申请连接租约。</summary>
    public RemoteHttpTransport(
        HttpClientFactory leaseSource,
        RemoteHttpUrlValidator urlValidator,
        Func<string> resolveProxyMode)
        : this(
            (proxyMode, timeout, cancellationToken) =>
                leaseSource.CreateLeaseAsync(proxyMode, baseAddress: null, timeout, cancellationToken),
            urlValidator,
            resolveProxyMode,
            delayAsync: null,
            idleReadTimeout: null,
            totalBodyTimeout: null)
    {
    }

    /// <summary>
    /// 可注入构造函数：接受自定义租约工厂与固定代理模式以便测试（测试可直接返回预配置客户端，
    /// 无需真实网络连接）。退避等待、空闲读取与正文总超时均可注入，避免测试等待真实时间。
    /// </summary>
    internal RemoteHttpTransport(
        Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync,
        RemoteHttpUrlValidator urlValidator,
        string fixedProxyMode,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeSpan? idleReadTimeout = null,
        TimeSpan? totalBodyTimeout = null)
        : this(
            createLeaseAsync,
            urlValidator,
            () => fixedProxyMode,
            delayAsync,
            idleReadTimeout,
            totalBodyTimeout)
    {
    }

    private RemoteHttpTransport(
        Func<string, TimeSpan?, CancellationToken, Task<HttpClientLease>> createLeaseAsync,
        RemoteHttpUrlValidator urlValidator,
        Func<string> resolveProxyMode,
        Func<TimeSpan, CancellationToken, Task>? delayAsync,
        TimeSpan? idleReadTimeout,
        TimeSpan? totalBodyTimeout)
    {
        this.createLeaseAsync = createLeaseAsync;
        this.urlValidator = urlValidator;
        this.resolveProxyMode = resolveProxyMode;
        this.delayAsync = delayAsync;
        this.idleReadTimeout = idleReadTimeout;
        defaultTotalBodyTimeout = totalBodyTimeout ?? DefaultTotalBodyTimeout;
    }

    /// <inheritdoc />
    public async Task<T?> GetJsonAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var policy = Normalize(uri, options);
        return await ExecuteWithRetryAsync(
            policy,
            ct => SendJsonOnceAsync(uri, jsonTypeInfo, policy, ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RemoteBody> GetStreamAsync(
        Uri uri,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var policy = Normalize(uri, options);
        var response = await ExecuteWithRetryAsync(
            policy, ct => SendOnceAsync(uri, policy, ct), cancellationToken).ConfigureAwait(false);

        try
        {
            var content = await OpenBodyAsync(response.Message.Content, cancellationToken).ConfigureAwait(false);
            var length = response.Message.Content.Headers.ContentLength;
            var stream = new OwnedRemoteResponseBodyStream(content, response, idleReadTimeout, policy.TotalBodyTimeout);
            return new RemoteBody(stream, length);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}
