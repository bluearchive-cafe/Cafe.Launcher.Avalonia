using System;
using System.Net;
using System.Net.Http;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// <see cref="HttpClient"/> 的作用域租约：根据所有权标记决定在释放租约时是否一并释放客户端实例。
/// </summary>
internal sealed class HttpClientLease : IDisposable
{
    private readonly bool ownsClient;

    /// <summary>
    /// 借用长生命周期客户端；租约不接管其所有权，释放时不会销毁 <paramref name="client"/>。
    /// </summary>
    public HttpClientLease(HttpClient client)
    {
        Client = client;
    }

    /// <summary>
    /// 包装一个 <see cref="HttpClient"/>，并通过 <paramref name="ownsClient"/> 指定租约释放时是否同步释放该客户端（其底层处理程序通常由连接池共享）。
    /// </summary>
    public HttpClientLease(HttpClient client, bool ownsClient)
    {
        Client = client;
        this.ownsClient = ownsClient;
    }

    public HttpClient Client { get; }

    /// <summary>
    /// 此租约发起连接时使用的代理；直连时为 <see langword="null"/>。
    /// 验证远程 URL 时会据此代理判断单个 URI 是否绕过代理。
    /// </summary>
    public IWebProxy? ConnectionProxy { get; init; }

    public void Dispose()
    {
        if (ownsClient)
        {
            Client.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
