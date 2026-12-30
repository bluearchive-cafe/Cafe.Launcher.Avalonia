using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>远程响应正文超过调用方给定的字节上限。</summary>
internal sealed class RemoteBodyTooLargeException(long actualBytes, long? declaredBytes)
    : Exception($"Remote body exceeded the byte budget ({actualBytes} bytes).")
{
    /// <summary>触发上限的字节数：声明长度可判时即声明值，否则是流式读取的累计值。</summary>
    public long ActualBytes { get; } = actualBytes;

    /// <summary>响应声明的长度；未声明（分块传输）为 null。</summary>
    public long? DeclaredBytes { get; } = declaredBytes;
}

/// <summary>
/// 将 JSON、图片和更新文本读入有界缓冲。先检查声明长度，再按实际读取量检查，
/// 避免缺失或不准确的 Content-Length 绕过上限。超限由各调用方映射成自己的失败结果。
/// </summary>
internal static class RemoteBodyReader
{
    private const int ChunkBytes = 64 * 1024;

    /// <summary>成功返回可从头读取的缓冲，失败时由本方法释放缓冲。</summary>
    public static async Task<MemoryStream> ReadAllAsync(
        Func<Memory<byte>, CancellationToken, ValueTask<int>> readAsync,
        int maxBytes,
        long? declaredBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(readAsync);

        if (declaredBytes is { } declared && declared > maxBytes)
        {
            throw new RemoteBodyTooLargeException(declared, declared);
        }

        var buffer = new MemoryStream(declaredBytes is > 0 ? (int)declaredBytes.Value : 0);
        var chunk = ArrayPool<byte>.Shared.Rent(ChunkBytes);
        try
        {
            while (true)
            {
                var read = await readAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    buffer.Position = 0;
                    return buffer;
                }

                if (buffer.Length + read > maxBytes)
                {
                    throw new RemoteBodyTooLargeException(buffer.Length + read, declaredBytes);
                }

                buffer.Write(chunk, 0, read);
            }
        }
        catch
        {
            // 发生异常（包括超限或读取失败）时缓冲不交给调用方，由这里释放，调用方只需处理异常。
            buffer.Dispose();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }
}
