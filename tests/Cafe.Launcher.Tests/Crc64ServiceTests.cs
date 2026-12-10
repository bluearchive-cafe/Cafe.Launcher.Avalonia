using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

public sealed class Crc64ServiceTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task ComputeFileAsync_WhenCanonicalCrc64XzVector_MatchesSpecCheckValue()
    {
        // CRC-64/XZ 规范校验值：check("123456789") = 0x995DC9BBDF1939FA。
        var filePath = Path.Combine(tempDir, "canonical.txt");
        await File.WriteAllBytesAsync(filePath, "123456789"u8.ToArray());
        var service = new Crc64Service();

        var result = await service.ComputeFileAsync(filePath);

        Assert.Equal("11051210869376104954", result);
    }

    [Theory]
    [InlineData(1, 2582559429254684254UL)]
    [InlineData(7, 5556657517272146431UL)]
    [InlineData(8, 12222807979173201616UL)]
    [InlineData(9, 3452146847344984940UL)]
    [InlineData(16, 16365817571135009565UL)]
    [InlineData(63, 11021987937096340637UL)]
    [InlineData(65, 16847853975378864881UL)]
    [InlineData(1048581, 3926898253094299527UL)]
    public async Task ComputeFileAsync_WhenLengthCrossesSlicingBlocks_MatchesIndependentReference(
        int length,
        ulong expected)
    {
        // 向量由独立参考实现（逐字节 CRC-64/XZ）生成，覆盖 8 字节分块的全部
        // 边界——slicing-by-8 必须与逐位算法一致；1048581 跨越 1MB 读缓冲。
        var filePath = Path.Combine(tempDir, $"len-{length}.bin");
        await File.WriteAllBytesAsync(
            filePath,
            Enumerable.Range(0, length).Select(i => (byte)((i * 31 + 7) & 0xFF)).ToArray());
        var service = new Crc64Service();

        var result = await service.ComputeFileAsync(filePath);

        Assert.Equal(expected.ToString(System.Globalization.CultureInfo.InvariantCulture), result);
    }

    [Fact]
    public async Task ComputeFileAsync_WhenFileIsEmpty_ReturnsZero()
    {
        var filePath = Path.Combine(tempDir, "empty.bin");
        await File.WriteAllBytesAsync(filePath, []);
        var service = new Crc64Service();

        var result = await service.ComputeFileAsync(filePath);

        Assert.Equal("0", result);
    }

    [Fact]
    public async Task ComputeFileAsync_WhenComputedTwice_ReturnsSameHash()
    {
        var filePath = Path.Combine(tempDir, "data.bin");
        await File.WriteAllTextAsync(filePath, "Hello, World!");
        var service = new Crc64Service();

        var first = await service.ComputeFileAsync(filePath);
        var second = await service.ComputeFileAsync(filePath);

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task ComputeFileAsync_WhenFileHasContent_ReturnsNonZeroString()
    {
        var filePath = Path.Combine(tempDir, "data.bin");
        await File.WriteAllTextAsync(filePath, "Test content for CRC64 verification.");
        var service = new Crc64Service();

        var result = await service.ComputeFileAsync(filePath);

        Assert.NotNull(result);
        Assert.NotEmpty(result);
        Assert.NotEqual("0", result);
    }

    [Fact]
    public async Task ComputeFileAsync_WhenSameContentDifferentFiles_ReturnsSameHash()
    {
        var fileA = Path.Combine(tempDir, "a.bin");
        var fileB = Path.Combine(tempDir, "b.bin");
        var content = new byte[] { 1, 2, 3, 4, 5 };
        await File.WriteAllBytesAsync(fileA, content);
        await File.WriteAllBytesAsync(fileB, content);
        var service = new Crc64Service();

        var hashA = await service.ComputeFileAsync(fileA);
        var hashB = await service.ComputeFileAsync(fileB);

        Assert.Equal(hashA, hashB);
    }

    [Fact]
    public async Task ComputeFileAsync_WhenContentDiffers_ReturnsDifferentHash()
    {
        var fileA = Path.Combine(tempDir, "a.bin");
        var fileB = Path.Combine(tempDir, "b.bin");
        await File.WriteAllBytesAsync(fileA, [1, 2, 3]);
        await File.WriteAllBytesAsync(fileB, [4, 5, 6]);
        var service = new Crc64Service();

        var hashA = await service.ComputeFileAsync(fileA);
        var hashB = await service.ComputeFileAsync(fileB);

        Assert.NotEqual(hashA, hashB);
    }

    [Fact]
    public async Task IncrementalUpdateAndFinalize_WhenChunkedAcrossBoundaries_MatchesComputeFileAsync()
    {
        var payload = Enumerable.Range(0, 17_321).Select(i => (byte)((i * 29 + 13) & 0xFF)).ToArray();
        var filePath = Path.Combine(tempDir, "incremental.bin");
        await File.WriteAllBytesAsync(filePath, payload);
        var service = new Crc64Service();

        var expected = await service.ComputeFileAsync(filePath);

        var chunkSizes = new[] { 1, 3, 7, 8, 9, 15, 64, 1024, 4097 };
        var crc = Crc64Service.InitialValue;
        var offset = 0;
        var sizeIndex = 0;
        while (offset < payload.Length)
        {
            var length = Math.Min(chunkSizes[sizeIndex % chunkSizes.Length], payload.Length - offset);
            crc = Crc64Service.Update(crc, payload.AsSpan(offset, length));
            offset += length;
            sizeIndex++;
        }

        Assert.Equal(expected, Crc64Service.Finalize(crc));
    }

    [Fact]
    public void IncrementalUpdateAndFinalize_WhenEmpty_ReturnsZero()
    {
        Assert.Equal("0", Crc64Service.Finalize(Crc64Service.InitialValue));
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }
}
