using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// 可脚本化的 <see cref="IDownloadTransport"/> 测试替身。<see cref="Responder"/>
/// 将请求（URI 与用于检查请求头的请求工厂）映射为要返回的 <see cref="HttpResponseMessage"/>；
/// 在应答器中抛出异常即可模拟网络故障。每次请求的 URI 与 Range 起始偏移都会被记录。
/// </summary>
public sealed class StubDownloadTransport : IDownloadTransport
{
    private Func<Uri, Func<Uri, HttpRequestMessage>, HttpResponseMessage> responder =
        static (_, _) => new HttpResponseMessage(System.Net.HttpStatusCode.OK);

    public StubDownloadTransport(
        Func<Uri, Func<Uri, HttpRequestMessage>, HttpResponseMessage>? responder = null)
    {
        if (responder is not null)
        {
            this.responder = responder;
        }
    }

    /// <summary>可读写；赋值即整体替换应答映射（构造器注入与后续赋值等价生效）。</summary>
    public Func<Uri, Func<Uri, HttpRequestMessage>, HttpResponseMessage> Responder
    {
        get => responder;
        set => responder = value ?? (static (_, _) =>
            new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }

    public List<Uri> RequestedUris { get; } = [];

    public List<long?> RangeStarts { get; } = [];

    public Task<HttpResponseMessage> SendAsync(
        Uri uri,
        Func<Uri, HttpRequestMessage> createRequest,
        CancellationToken cancellationToken)
    {
        RequestedUris.Add(uri);
        using var request = createRequest(uri);
        RangeStarts.Add(request.Headers.Range?.Ranges.FirstOrDefault()?.From);
        return Task.FromResult(responder(uri, createRequest));
    }

    public void Dispose()
    {
    }
}
