using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// FLAC 探测器（纯解析，不解码）：
/// fLaC 标识 + METADATA_BLOCK 走查；STREAMINFO 的 20 位采样率、3 位声道、5 位位深、36 位总采样数；
/// 时长 = totalSamples / sampleRate；码率按「文件字节 - 元数据字节」除以时长估算（FLAC 无损码率随内容浮动）。
/// </summary>
public sealed class FlacProbe : IAudioProbe
{
    public AudioFormat Format => AudioFormat.Flac;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Flac, $"FLAC 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var magic = new byte[4];
        if (!ReadExact(stream, magic))
        {
            return ProbeResult.Fail(AudioFormat.Flac, "文件过小，不是有效的 FLAC 文件");
        }

        if (Encoding.ASCII.GetString(magic) != "fLaC")
        {
            return ProbeResult.Fail(AudioFormat.Flac, "不是有效的 FLAC 文件（缺少 fLaC 标识）");
        }

        var header = new byte[4];
        var metdataEnd = -1L;
        ProbeResult? result = null;

        while (true)
        {
            if (!ReadExact(stream, header))
            {
                return ProbeResult.Fail(AudioFormat.Flac, "元数据块头读取失败（文件截断）");
            }

            var isLast = (header[0] & 0x80) != 0;
            var blockType = header[0] & 0x7F;
            var length = (header[1] << 16) | (header[2] << 8) | header[3];

            if (length < 0 || stream.Position + length > fileSize)
            {
                return ProbeResult.Fail(AudioFormat.Flac, $"元数据块长度 {length} 超出文件剩余字节（文件截断）");
            }

            if (blockType == 0)
            {
                // STREAMINFO 必须存在且长度恰为 34。
                if (length != 34)
                {
                    return ProbeResult.Fail(AudioFormat.Flac, $"STREAMINFO 长度 {length} ≠ 34，非法");
                }

                var info = new byte[34];
                if (!ReadExact(stream, info))
                {
                    return ProbeResult.Fail(AudioFormat.Flac, "STREAMINFO 读取失败（文件截断）");
                }

                var sampleRate = (info[10] << 12) | (info[11] << 4) | (info[12] >> 4);
                var channels = ((info[12] >> 1) & 0x07) + 1;
                var bits = (((info[12] & 0x01) << 4) | (info[13] >> 4)) + 1;
                var totalSamples = ((long)(info[13] & 0x0F) << 32)
                                   | BinaryPrimitives.ReadUInt32BigEndian(info.AsSpan(14, 4));

                if (sampleRate <= 0)
                {
                    return ProbeResult.Fail(AudioFormat.Flac, "STREAMINFO 采样率为 0，非法");
                }

                if (totalSamples <= 0)
                {
                    return ProbeResult.Fail(AudioFormat.Flac, "STREAMINFO 总采样数为 0，无法计算时长");
                }

                metdataEnd = stream.Position;
                var durationMs = totalSamples / (double)sampleRate * 1000.0;
                var audioBytes = Math.Max(0, fileSize - metdataEnd);
                var bitrate = durationMs > 0
                    ? (int)Math.Round(audioBytes * 8.0 / (durationMs / 1000.0))
                    : (int?)null;

                result = new ProbeResult(
                    AudioFormat.Flac,
                    true,
                    null,
                    durationMs,
                    sampleRate,
                    channels,
                    bits,
                    bitrate,
                    "FLAC",
                    null);
            }
            else
            {
                stream.Seek(length, SeekOrigin.Current);
            }

            if (isLast)
            {
                break;
            }

            if (stream.Position + 4 > fileSize)
            {
                return ProbeResult.Fail(AudioFormat.Flac, "元数据链未正常结束（文件截断）");
            }
        }

        return result ?? ProbeResult.Fail(AudioFormat.Flac, "FLAC 文件中缺少 STREAMINFO 块");
    }

    private static bool ReadExact(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
