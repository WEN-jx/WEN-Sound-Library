using System.Security.Cryptography;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// 内容哈希（ARCHITECTURE §6 身份纪律）：流式 SHA-256，64KB 缓冲边读边算，不全量读入内存；
/// 输出 64 位小写 hex；支持 <see cref="CancellationToken"/>。任意 IO 失败原样抛出（由调用方记入报告）。
/// </summary>
public static class ContentHasher
{
    private const int BufferSize = 64 * 1024;

    /// <summary>流式计算文件内容的 SHA-256（64 位小写 hex）。</summary>
    public static async Task<string> ComputeAsync(string path, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer, 0, read);
        }

        var hash = sha.GetHashAndReset();
        return Convert.ToHexStringLower(hash);
    }
}
