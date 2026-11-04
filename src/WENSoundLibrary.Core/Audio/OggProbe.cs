using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// OGG 探测器（纯解析，不解码）：覆盖 Vorbis 与 Opus。
/// 第一页 payload 的识别头取声道 / 采样率 / 标称码率；
/// 时长读文件尾部最后一个有效页的 granule position（Opus 固定 48kHz 时钟，需扣除 pre-skip）。
/// </summary>
public sealed class OggProbe : IAudioProbe
{
    public AudioFormat Format => AudioFormat.Ogg;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Ogg, $"OGG 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var page = new byte[27];
        if (!ReadExact(stream, page))
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "文件过小，不是有效的 OGG 文件");
        }

        if (Encoding.ASCII.GetString(page, 0, 4) != "OggS")
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "不是有效的 OGG 文件（缺少 OggS 页标识）");
        }

        var segmentCount = page[26];
        var lacing = new byte[segmentCount];
        if (segmentCount > 0 && !ReadExact(stream, lacing))
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "页段表读取失败（文件截断）");
        }

        var firstPacketLength = 0;
        for (var i = 0; i < segmentCount; i++)
        {
            firstPacketLength += lacing[i];
            if (lacing[i] < 255)
            {
                break;
            }
        }

        if (firstPacketLength <= 0 || firstPacketLength > 4096)
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "首页不含有效的编码识别头");
        }

        var head = new byte[firstPacketLength];
        if (!ReadExact(stream, head))
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "编码识别头读取失败（文件截断）");
        }

        int channels;
        int sampleRate;
        int? nominalBitrate = null;
        string codec;
        var granuleClock = 0;

        if (head.Length >= 30 && Encoding.ASCII.GetString(head, 0, 7) == "\x01vorbis")
        {
            codec = "Vorbis";
            channels = head[11];
            sampleRate = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(12, 4));
            var nominal = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(20, 4));
            if (nominal > 0)
            {
                nominalBitrate = nominal;
            }

            granuleClock = sampleRate;
        }
        else if (head.Length >= 19 && Encoding.ASCII.GetString(head, 0, 8) == "OpusHead")
        {
            codec = "Opus";
            channels = head[9];
            var inputRate = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(12, 4));
            sampleRate = inputRate > 0 ? inputRate : 48000;
            granuleClock = 48000; // Opus granule 固定 48kHz
        }
        else
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "OGG 中未找到 Vorbis/Opus 编码头（不支持 Speex/Theora）");
        }

        if (channels <= 0 || sampleRate <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Ogg, $"编码头参数非法：channels={channels}, sampleRate={sampleRate}");
        }

        var granule = ReadLastGranule(stream, fileSize);
        if (granule is null or <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Ogg, "未能从末页读取 granule position，无法计算时长");
        }

        var durationMs = granule.Value / (double)granuleClock * 1000.0;
        var bitrate = nominalBitrate;
        if (bitrate is null && durationMs > 0)
        {
            bitrate = (int)Math.Round(fileSize * 8.0 / (durationMs / 1000.0));
        }

        return new ProbeResult(
            AudioFormat.Ogg,
            true,
            null,
            durationMs,
            sampleRate,
            channels,
            null, // Vorbis/Opus 是无损/有损变换编码，没有固定位深
            bitrate,
            codec,
            null);
    }

    /// <summary>从文件尾部向前找最后一个可解析的页，返回其 granule position。</summary>
    private static long? ReadLastGranule(FileStream stream, long fileSize)
    {
        const int windowSize = 64 * 1024;
        var size = (int)Math.Min(windowSize, fileSize);
        if (size < 28)
        {
            return null;
        }

        var buffer = new byte[size];
        stream.Seek(fileSize - size, SeekOrigin.Begin);
        var total = 0;
        while (total < size)
        {
            var read = stream.Read(buffer, total, size - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        // 最多回退尝试 8 个 OggS 候选页（末页可能被截断或带尾部标签）。
        var searchEnd = total;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var index = LastIndexOf(buffer, "OggS"u8, searchEnd);
            // 合法页至少 27 字节头（段表长度可以为 0），granule 在头内偏移 6..14。
            if (index < 0 || index + 27 > total)
            {
                return null;
            }

            if (buffer[index + 4] == 0) // 版本号必须为 0
            {
                var granule = BinaryPrimitives.ReadInt64LittleEndian(buffer.AsSpan(index + 6, 8));
                if (granule > 0)
                {
                    return granule;
                }
            }

            searchEnd = index;
        }

        return null;
    }

    private static int LastIndexOf(byte[] haystack, ReadOnlySpan<byte> needle, int limit)
    {
        for (var i = Math.Min(limit, haystack.Length) - needle.Length; i >= 0; i--)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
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
