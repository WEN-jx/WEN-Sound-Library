using System.Security.Cryptography;
using System.Text;
using WENSoundLibrary.Core.Audio;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>ContentHasher 单元测试（已知 SHA-256 向量 + 多缓冲一致性）。</summary>
[Trait("Data", "Synthetic")]
public sealed class ContentHasherTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "wensl-hash-tests-" + Guid.CreateVersion7().ToString("N"));

    public ContentHasherTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task ComputeAsync_KnownVectorAbc_ReturnsExpectedSha256Prefix()
    {
        var path = Path.Combine(_root, "abc.bin");
        await File.WriteAllTextAsync(path, "abc");

        var hash = await ContentHasher.ComputeAsync(path);

        // sha256("abc") = ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
        Assert.Equal("ba7816bf8f01cfea", hash[..16]);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, hash.ToLowerInvariant()); // 全小写 hex
    }

    [Fact]
    public async Task ComputeAsync_MultiBufferFile_MatchesReferenceHash()
    {
        // 200KB > 64KB 缓冲：必须跨缓冲一致。
        var bytes = new byte[200 * 1024];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(i * 31 % 256);
        }

        var path = Path.Combine(_root, "big.bin");
        await File.WriteAllBytesAsync(path, bytes);

        var expected = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var actual = await ContentHasher.ComputeAsync(path);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ComputeAsync_Cancelled_ThrowsOperationCanceled()
    {
        var path = Path.Combine(_root, "abc2.bin");
        await File.WriteAllTextAsync(path, "abc");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ContentHasher.ComputeAsync(path, cts.Token));
    }

    [Fact]
    public async Task ComputeAsync_EmptyFile_ReturnsSha256OfEmpty()
    {
        var path = Path.Combine(_root, "empty.bin");
        await File.WriteAllTextAsync(path, string.Empty);

        var hash = await ContentHasher.ComputeAsync(path);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>())), hash);
    }
}
