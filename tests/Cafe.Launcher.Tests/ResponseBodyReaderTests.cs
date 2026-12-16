using System.Net.Http;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

/// <summary>
/// <see cref="ResponseBodyReader"/> 的空闲读预算语义：停滞转可重试的
/// HttpRequestException、调用方取消照常传播、正常进展不受影响。
/// </summary>
public sealed class ResponseBodyReaderTests
{
    [Fact]
    public async Task ReadAsync_WhenStreamNeverProducesBytes_ThrowsHttpRequestExceptionAndKeepsCallerTokenLive()
    {
        using var callerCts = new CancellationTokenSource();
        using var stream = ScriptedReadStream.Stalled();
        using var reader = new ResponseBodyReader(stream, TimeSpan.FromMilliseconds(50));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => reader.ReadAsync(new byte[16], callerCts.Token).AsTask());

        Assert.Contains("stalled", exception.Message, StringComparison.Ordinal);
        // 预算超时不得污染调用方的取消令牌：上层重试仍可复用该令牌继续请求。
        Assert.False(callerCts.IsCancellationRequested);
    }

    [Fact]
    public async Task ReadAsync_WhenCallerCancels_ThrowsOperationCanceledException()
    {
        using var callerCts = new CancellationTokenSource();
        using var stream = ScriptedReadStream.Stalled();
        using var reader = new ResponseBodyReader(stream);
        var readTask = reader.ReadAsync(new byte[16], callerCts.Token).AsTask();

        callerCts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => readTask);
    }

    [Fact]
    public async Task ReadAsync_WhenStreamYieldsBytes_ReturnsReadCount()
    {
        using var stream = ScriptedReadStream.DeliveringOnce(5);
        using var reader = new ResponseBodyReader(stream);

        var read = await reader.ReadAsync(new byte[16], CancellationToken.None);

        Assert.Equal(5, read);
    }

    [Fact]
    public async Task ReadAsync_WhenChunkSucceedsThenStalls_AppliesIdleTimeoutAgain()
    {
        using var callerCts = new CancellationTokenSource();
        using var stream = ScriptedReadStream.StallingAfter("abcdefgh"u8.ToArray(), deliveredBytes: 4);
        using var reader = new ResponseBodyReader(stream, TimeSpan.FromMilliseconds(50));
        var buffer = new byte[16];

        Assert.Equal(4, await reader.ReadAsync(buffer, callerCts.Token));
        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => reader.ReadAsync(buffer, callerCts.Token).AsTask());

        Assert.Contains("stalled", exception.Message, StringComparison.Ordinal);
        Assert.False(callerCts.IsCancellationRequested);
    }
}
