using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// MP4/M4A 探测器（纯解析，不解码）：走 box 树取 moov/mvhd 的 timescale+duration，
/// 再从 trak/mdia/mdhd 兜底，stsd 的音频采样条目取声道 / 位深 / 采样率与编码（mp4a=AAC、alac=ALAC）。
/// 只支持音频容器（.m4a/.mp4/.m4b）；视频文件同样能返回其音轨参数。
/// </summary>
public sealed class Mp4Probe : IAudioProbe
{
    public AudioFormat Format => AudioFormat.Mp4;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Mp4, $"MP4 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var header = new byte[8];
        if (!ReadExact(stream, header) || Encoding.ASCII.GetString(header, 4, 4) != "ftyp")
        {
            return ProbeResult.Fail(AudioFormat.Mp4, "不是有效的 MP4 文件（缺少 ftyp box）");
        }

        // 只把 moov 读进内存：它是元数据容器，通常几十 KB；mdat 是媒体数据，直接跳过。
        byte[]? moov = null;
        stream.Seek(0, SeekOrigin.Begin);
        while (stream.Position + 8 <= fileSize)
        {
            var boxHeader = new byte[8];
            if (!ReadExact(stream, boxHeader))
            {
                break;
            }

            var size = BinaryPrimitives.ReadUInt32BigEndian(boxHeader.AsSpan(0, 4));
            var type = Encoding.ASCII.GetString(boxHeader, 4, 4);
            long boxSize = size;

            if (size == 1)
            {
                var large = new byte[8];
                if (!ReadExact(stream, large))
                {
                    break;
                }

                boxSize = BinaryPrimitives.ReadInt64BigEndian(large);
            }
            else if (size == 0)
            {
                boxSize = fileSize - (stream.Position - 8);
            }

            if (boxSize < 8)
            {
                break;
            }

            var payloadStart = stream.Position;

            if (type == "moov")
            {
                var length = boxSize - 8;
                if (length <= 0 || length > 32 * 1024 * 1024)
                {
                    return ProbeResult.Fail(AudioFormat.Mp4, $"moov box 长度异常（{length} 字节）");
                }

                moov = new byte[length];
                if (!ReadExact(stream, moov))
                {
                    return ProbeResult.Fail(AudioFormat.Mp4, "moov box 读取失败（文件截断）");
                }

                break;
            }

            var next = payloadStart + (boxSize - 8);
            if (next <= stream.Position && boxSize > 8)
            {
                next = stream.Position;
            }

            if (next > fileSize)
            {
                break;
            }

            stream.Seek(next, SeekOrigin.Begin);
        }

        if (moov is null)
        {
            return ProbeResult.Fail(AudioFormat.Mp4, "MP4 文件中缺少 moov box");
        }

        long timescale = 0;
        long duration = 0;
        var channels = 0;
        var bits = 0;
        long sampleRate = 0;
        string? codec = null;

        WalkBoxes(moov, 0, moov.Length, (type, payload, depth) =>
        {
            switch (type)
            {
                case "mvhd" when payload.Length >= 20:
                    ReadMvhd(payload, ref timescale, ref duration);
                    break;

                case "mdhd" when timescale == 0 && payload.Length >= 20:
                    ReadMdhd(payload, ref timescale, ref duration);
                    break;

                case "stsd" when codec is null && payload.Length >= 16:
                    ReadStsd(payload, ref codec, ref channels, ref bits, ref sampleRate);
                    break;
            }

            _ = depth;
        });

        if (timescale <= 0 || duration <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Mp4, "MP4 中未找到有效的 timescale/duration（无音轨或已损坏）");
        }

        if (sampleRate <= 0)
        {
            // 采样率缺失时用时长与声道兜底没有意义；直接报原因，避免给出看似精确的假数据。
            return ProbeResult.Fail(AudioFormat.Mp4, "MP4 音轨缺少采样率信息（stsd 音频条目损坏）");
        }

        var durationMs = duration / (double)timescale * 1000.0;
        if (durationMs <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Mp4, "MP4 时长计算结果为 0");
        }

        var bitrate = (int)Math.Round(fileSize * 8.0 / (durationMs / 1000.0));

        return new ProbeResult(
            AudioFormat.Mp4,
            true,
            null,
            durationMs,
            (int)sampleRate,
            channels > 0 ? channels : null,
            bits > 0 ? bits : null,
            bitrate,
            codec ?? "MP4 Audio",
            null);
    }

    private static void ReadMvhd(ReadOnlySpan<byte> payload, ref long timescale, ref long duration)
    {
        var version = payload[0];
        if (version == 1 && payload.Length >= 32)
        {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            duration = BinaryPrimitives.ReadInt64BigEndian(payload.Slice(24, 8));
        }
        else if (payload.Length >= 20)
        {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            duration = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
        }
    }

    private static void ReadMdhd(ReadOnlySpan<byte> payload, ref long timescale, ref long duration)
    {
        var version = payload[0];
        if (version == 1 && payload.Length >= 32)
        {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            duration = BinaryPrimitives.ReadInt64BigEndian(payload.Slice(24, 8));
        }
        else if (payload.Length >= 20)
        {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            duration = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
        }
    }

    private static void ReadStsd(ReadOnlySpan<byte> payload, ref string? codec, ref int channels, ref int bits, ref long sampleRate)
    {
        // version/flags(4) + entryCount(4)，随后是采样条目：size(4) + format(4) + …
        if (payload.Length < 16)
        {
            return;
        }

        var entryCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
        if (entryCount == 0)
        {
            return;
        }

        var offset = 8;
        var entrySize = (int)BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(offset, 4));
        if (entrySize < 36 || offset + entrySize > payload.Length)
        {
            return;
        }

        var entry = payload.Slice(offset, entrySize);
        var format = Encoding.ASCII.GetString(entry.Slice(4, 4));

        // AudioSampleEntry 固定区：reserved(6)+dataRefIndex(2)+version(2)+revision(2)+vendor(4)
        // + channelcount(2)+samplesize(2)+compressionId(2)+packetSize(2)+sampleRate(4, 16.16)
        channels = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(24, 2));
        bits = BinaryPrimitives.ReadUInt16BigEndian(entry.Slice(26, 2));
        var rateFixed = BinaryPrimitives.ReadUInt32BigEndian(entry.Slice(32, 4));
        sampleRate = rateFixed >> 16;

        codec = format switch
        {
            "mp4a" => "AAC",
            "alac" => "ALAC",
            "ac-3" => "AC-3",
            "ec-3" => "E-AC-3",
            "lpcm" => "PCM",
            "Opus" => "Opus",
            _ => format.Trim(),
        };

        // ALAC 的真实位深/声道在 alac 配置盒里，采样条目给的是 16/2 的占位值。
        if (format == "alac")
        {
            var inner = entry.Length > 36 ? entry.Slice(36) : ReadOnlySpan<byte>.Empty;
            var alac = FindBox(inner, "alac"u8);
            if (alac.Length >= 28)
            {
                // alac 配置：… bitDepth@9, numChannels@13, sampleRate@20
                var depth = alac[9];
                var ch = alac[13];
                var rate = BinaryPrimitives.ReadUInt32BigEndian(alac.Slice(20, 4));
                if (depth > 0)
                {
                    bits = depth;
                }

                if (ch > 0)
                {
                    channels = ch;
                }

                if (rate > 0)
                {
                    sampleRate = rate;
                }
            }
        }
    }

    private static ReadOnlySpan<byte> FindBox(ReadOnlySpan<byte> data, ReadOnlySpan<byte> type)
    {
        var offset = 0;
        while (offset + 8 <= data.Length)
        {
            var size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            var boxType = data.Slice(offset + 4, 4);
            if (size < 8 || offset + size > data.Length)
            {
                break;
            }

            if (boxType.SequenceEqual(type))
            {
                return data.Slice(offset + 8, size - 8);
            }

            offset += size;
        }

        return ReadOnlySpan<byte>.Empty;
    }

    /// <summary>递归走 box：容器盒子继续下钻，叶子盒子回调 (type, payload)。</summary>
    private static void WalkBoxes(ReadOnlySpan<byte> data, int start, int end, Action<string, ReadOnlySpan<byte>, int> onLeaf)
    {
        WalkBoxesCore(data, start, end, onLeaf, 0);
    }

    private static void WalkBoxesCore(ReadOnlySpan<byte> data, int start, int end, Action<string, ReadOnlySpan<byte>, int> onLeaf, int depth)
    {
        if (depth > 8)
        {
            return;
        }

        var offset = start;
        while (offset + 8 <= end)
        {
            var size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            if (size < 8 || offset + size > end)
            {
                return;
            }

            var type = Encoding.ASCII.GetString(data.Slice(offset + 4, 4));
            var payload = data.Slice(offset + 8, size - 8);

            if (IsContainer(type))
            {
                WalkBoxesCore(data, offset + 8, offset + size, onLeaf, depth + 1);
            }
            else
            {
                onLeaf(type, payload, depth);
            }

            offset += size;
        }
    }

    private static bool IsContainer(string type) => type switch
    {
        "moov" or "trak" or "mdia" or "minf" or "stbl" or "udta" or "dinf" or "edts" or "moof" or "traf" => true,
        _ => false,
    };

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
