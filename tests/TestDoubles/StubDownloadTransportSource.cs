using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// 最简传输源替身：每次调用 <see cref="CreateAsync"/> 交出一个新的 <see cref="StubDownloadTransport"/>，
/// 并记录调用次数与请求的代理模式。
/// </summary>
public sealed class StubDownloadTransportSource : IDownloadTransportSource
{
    public int CreateCount { get; private set; }

    public List<string> RequestedProxyModes { get; } = [];

    public Task<IDownloadTransport> CreateAsync(string proxyMode, CancellationToken cancellationToken)
    {
        CreateCount++;
        RequestedProxyModes.Add(proxyMode);
        return Task.FromResult<IDownloadTransport>(new StubDownloadTransport());
    }
}
