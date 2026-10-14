using System.Buffers;
using System.Buffers.Binary;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// MP3 探测器（纯解析，不解码；施工单 Stage 2 §3.1）：
/// 跳过 ID3v2 头与 ID3v1 尾；帧头解析（MPEG1/2/2.5 Layer I/II/III 位速率表、采样率表、帧长）；
/// Xing/VBRI 头存在时以其帧数计时长，否则逐帧计数；VBR 报告平均比特率；
/// 找不到有效帧等异常返回 <see cref="ProbeResult.Fail"/> 并带原因（禁止静默忽略）。
/// </summary>
public sealed class Mp3Probe : IAudioProbe
{
    public AudioFormat Format => AudioFormat.Mp3;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Mp3, $"MP3 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = stream.Length;
        if (length == 0)
        {
            return ProbeResult.Fail(AudioFormat.Mp3, "文件为空（0 字节），不是有效的 MP3");
        }

        if (length < 4)
        {
            return ProbeResult.Fail(AudioFormat.Mp3, "文件过小，不包含有效 MPEG 帧");
        }

        // 读取整个音频区域（MP3 单文件通常数 MB；一次性读入避免跨缓冲同步搜索的复杂度）。
        var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(length, int.MaxValue));
        try
        {
            stream.Seek(0, SeekOrigin.Begin);
            var readTotal = 0;
            while (readTotal < length)
            {
                var read = stream.Read(buffer, readTotal, (int)length - readTotal);
                if (read == 0)
                {
                    break;
                }

                readTotal += read;
            }

            var region = buffer.AsSpan(0, readTotal);

            var start = SkipId3v2(region);
            var end = StripId3v1(region);

            if (end - start < 4)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "跳出 ID3 头后剩余数据不足以容纳一个 MPEG 帧");
            }

            var audio = region[start..end];

            // 定位第一个有效帧头。
            var firstFrame = FindFrame(audio, 0);
            if (firstFrame < 0)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "未找到有效的 MPEG 帧头（同步字）");
            }

            var (version, layer, bitrateBps, sampleRate, channels, _, frameLength, samplesPerFrame, channelMode) =
                ParseFrameHeader(audio.Slice(firstFrame, Math.Min(4, audio.Length - firstFrame)));
            if (frameLength <= 0 || firstFrame + frameLength > audio.Length)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "首帧长度非法（文件截断或元数据损坏）");
            }

            // Xing/VBRI：存在时优先以其帧数计时长。
            long? xingFrames = null;
            var isVbr = false;
            var sideInfoSize = channelMode == 3 ? (version == 1 ? 17 : 9) : (version == 1 ? 32 : 17);
            var xingPos = firstFrame + 4 + sideInfoSize;
            if (xingPos + 8 <= audio.Length)
            {
                var tag = Encoding_Latin1(audio.Slice(xingPos, 4));
                if (tag is "Xing" or "Info")
                {
                    isVbr = true;
                    var flags = BinaryPrimitives.ReadUInt32BigEndian(audio.Slice(xingPos + 4, 4));
                    if ((flags & 0x1) != 0 && xingPos + 12 <= audio.Length)
                    {
                        xingFrames = BinaryPrimitives.ReadUInt32BigEndian(audio.Slice(xingPos + 8, 4));
                    }
                }
            }

            var vbriPos = firstFrame + 4 + 36;
            if (xingFrames is null && vbriPos + 18 <= audio.Length)
            {
                var tag = Encoding_Latin1(audio.Slice(vbriPos, 4));
                if (tag == "VBRI")
                {
                    isVbr = true;
                    xingFrames = BinaryPrimitives.ReadUInt32BigEndian(audio.Slice(vbriPos + 14, 4));
                }
            }

            // 逐帧走完音频区：统计帧数与总字节（VBR 平均比特率需要）。
            long frames = 0;
            long totalBytes = 0;
            var pos = firstFrame;
            while (pos + 4 <= audio.Length)
            {
                var framePos = FindFrame(audio, pos);
                if (framePos < 0)
                {
                    break;
                }

                var header = audio.Slice(framePos, Math.Min(4, audio.Length - framePos));
                var parsed = ParseFrameHeader(header);
                if (parsed.FrameLength <= 0 || framePos + parsed.FrameLength > audio.Length)
                {
                    // 尾部垃圾字节：向前滑过假同步。
                    var next = FindFrame(audio, framePos + 1);
                    if (next < 0)
                    {
                        break;
                    }

                    pos = next;
                    continue;
                }

                frames++;
                totalBytes += parsed.FrameLength;
                pos = framePos + parsed.FrameLength;
            }

            if (frames == 0)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "MPEG 帧同步后无法走通任何完整帧（文件损坏）");
            }

            var effectiveFrames = xingFrames ?? frames;
            var durationSeconds = effectiveFrames * (double)samplesPerFrame / sampleRate;
            if (durationSeconds <= 0)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "计算出的时长非正数（采样率或帧数异常）");
            }

            int bitrate;
            if (isVbr)
            {
                // VBR：按音频字节 / 时长得平均比特率；Xing bytes 字段优先，否则用统计字节数。
                var audioBytes = totalBytes;
                bitrate = (int)Math.Round(audioBytes * 8.0 / durationSeconds);
            }
            else
            {
                bitrate = bitrateBps;
            }

            if (bitrate <= 0)
            {
                return ProbeResult.Fail(AudioFormat.Mp3, "计算出的比特率非正数（位速率索引非法）");
            }

            var versionName = version switch
            {
                1 => "MPEG1",
                2 => "MPEG2",
                25 => "MPEG2.5",
                _ => "MPEG?",
            };
            var layerName = layer switch
            {
                1 => "Layer III",
                2 => "Layer II",
                3 => "Layer I",
                _ => "Layer?",
            };

            var codec = "mp3";

            return new ProbeResult(
                AudioFormat.Mp3,
                Success: true,
                Error: null,
                DurationMs: durationSeconds * 1000.0,
                SampleRate: sampleRate,
                Channels: channels,
                BitDepth: null,
                Bitrate: bitrate,
                Codec: codec,
                EmbeddedMetaJson: null);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string Encoding_Latin1(ReadOnlySpan<byte> span) => System.Text.Encoding.Latin1.GetString(span);

    private static int SkipId3v2(ReadOnlySpan<byte> region)
    {
        if (region.Length >= 10 && region[0] == (byte)'I' && region[1] == (byte)'D' && region[2] == (byte)'3')
        {
            var flags = region[5];
            var size = (region[6] << 21) | (region[7] << 14) | (region[8] << 7) | region[9];
            var footer = (flags & 0x10) != 0 ? 10 : 0;
            return 10 + size + footer;
        }

        return 0;
    }

    private static int StripId3v1(ReadOnlySpan<byte> region)
    {
        if (region.Length >= 128 &&
            region[^128] == (byte)'T' && region[^127] == (byte)'A' && region[^126] == (byte)'G')
        {
            return region.Length - 128;
        }

        return region.Length;
    }

    /// <summary>从 pos 起找下一个合法帧头；找不到返回 -1。</summary>
    private static int FindFrame(ReadOnlySpan<byte> region, int pos)
    {
        for (var i = pos; i + 4 <= region.Length; i++)
        {
            if (region[i] != 0xFF || (region[i + 1] & 0xE0) != 0xE0)
            {
                continue;
            }

            var parsed = ParseFrameHeader(region.Slice(i, Math.Min(4, region.Length - i)));
            if (parsed.BitrateBps > 0 && parsed.SampleRate > 0 && parsed.FrameLength > 0)
            {
                return i;
            }
        }

        return -1;
    }

    private readonly record struct FrameHeaderInfo(
        int Version,
        int Layer,
        int BitrateBps,
        int SampleRate,
        int Channels,
        int Padding,
        int FrameLength,
        int SamplesPerFrame,
        int ChannelMode);

    private static FrameHeaderInfo ParseFrameHeader(ReadOnlySpan<byte> header)
    {
        var b1 = header[1];
        var b2 = header[2];

        var versionBits = (b1 >> 3) & 0x3;
        var layerBits = (b1 >> 1) & 0x3;
        var bitrateIndex = (b2 >> 4) & 0xF;
        var sampleRateIndex = (b2 >> 2) & 0x3;
        var padding = (b2 >> 1) & 0x1;
        var channelModeBits = (header[3] >> 6) & 0x3;

        // 版本：比特 11=MPEG1, 10=MPEG2, 00=MPEG2.5；01 保留（非法）。
        var version = versionBits switch
        {
            3 => 1,
            2 => 2,
            0 => 25,
            _ => 0,
        };
        var layer = layerBits switch
        {
            1 => 3, // 01 = Layer III
            2 => 2, // 10 = Layer II
            3 => 1, // 11 = Layer I
            _ => 0,  // 00 保留（非法）
        };

        if (version == 0 || layer == 0 || bitrateIndex is 0 or 15 || sampleRateIndex == 3)
        {
            return default;
        }

        var bitrateKbps = BitrateTable(version, layer, bitrateIndex);
        if (bitrateKbps <= 0)
        {
            return default;
        }

        var sampleRate = SampleRateTable(version, sampleRateIndex);
        var bitrateBps = bitrateKbps * 1000;

        var samplesPerFrame = layer switch
        {
            1 => 384,                                       // Layer I
            2 => 1152,                                      // Layer II
            3 => version == 1 ? 1152 : 576,                 // Layer III：MPEG1 1152，MPEG2/2.5 576
            _ => 0,
        };

        int frameLength;
        if (layer == 1)
        {
            // Layer I: (12 * bitrate / sampleRate + padding) * 4
            frameLength = ((12 * bitrateBps / sampleRate) + padding) * 4;
        }
        else
        {
            // Layer II/III: floor(samplesPerFrame/8 * bitrate / sampleRate) + padding
            frameLength = (samplesPerFrame / 8 * bitrateBps / sampleRate) + padding;
        }

        var channels = channelModeBits == 3 ? 1 : 2;

        return new FrameHeaderInfo(version, layer, bitrateBps, sampleRate, channels, padding, frameLength, samplesPerFrame, channelModeBits);
    }

    private static int BitrateTable(int version, int layer, int index)
    {
        var table = (version, layer) switch
        {
            (1, 1) => new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448, 0 },
            (1, 2) => new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384, 0 },
            (1, 3) => new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 },
            (_, 1) => new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256, 0 },
            (_, 2) => new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 },
            (_, 3) => new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 },
            _ => Array.Empty<int>(),
        };

        return table.Length > index ? table[index] : 0;
    }

    private static int SampleRateTable(int version, int index)
    {
        var table = version switch
        {
            1 => new[] { 44100, 48000, 32000, 0 },
            2 => new[] { 22050, 24000, 16000, 0 },
            25 => new[] { 11025, 12000, 8000, 0 },
            _ => Array.Empty<int>(),
        };

        return table.Length > index ? table[index] : 0;
    }
}
