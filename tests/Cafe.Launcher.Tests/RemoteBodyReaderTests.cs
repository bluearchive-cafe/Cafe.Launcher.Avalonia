using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class RemoteBodyReaderTests
{
    [Fact]
    public async Task ReadAllAsync_WhenStreamExceedsMaxBytesDespiteSmallerDeclaredBytes_PreservesDeclaredBytes()
    {
        using var source = new MemoryStream(new byte[12]);

        var exception = await Assert.ThrowsAsync<RemoteBodyTooLargeException>(() =>
            RemoteBodyReader.ReadAllAsync(
                source.ReadAsync,
                maxBytes: 8,
                declaredBytes: 4,
                CancellationToken.None));

        Assert.Equal(4, exception.DeclaredBytes);
        Assert.Equal(12, exception.ActualBytes);
    }

    [Fact]
    public async Task ReadAllAsync_WhenDeclaredBytesIsNullAndStreamExceedsMaxBytes_ReportsNullDeclaredBytes()
    {
        using var source = new MemoryStream(new byte[12]);

        var exception = await Assert.ThrowsAsync<RemoteBodyTooLargeException>(() =>
            RemoteBodyReader.ReadAllAsync(
                source.ReadAsync,
                maxBytes: 8,
                declaredBytes: null,
                CancellationToken.None));

        Assert.Null(exception.DeclaredBytes);
        Assert.Equal(12, exception.ActualBytes);
    }

    [Fact]
    public async Task ReadAllAsync_WhenDeclaredBytesExceedsMaxBytes_ThrowsBeforeReadingStream()
    {
        var readCalled = false;

        var exception = await Assert.ThrowsAsync<RemoteBodyTooLargeException>(() =>
            RemoteBodyReader.ReadAllAsync(
                (_, _) =>
                {
                    readCalled = true;
                    return ValueTask.FromResult(0);
                },
                maxBytes: 8,
                declaredBytes: 16,
                CancellationToken.None));

        Assert.False(readCalled);
        Assert.Equal(16, exception.DeclaredBytes);
        Assert.Equal(16, exception.ActualBytes);
    }
}
