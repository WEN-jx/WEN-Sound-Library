using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// AIFF / AIFF-C 探测器（纯解析，不解码）：
/// FORM/AIFF|AIFC 容器；COMM 块取声道、采样帧数、位深、80 位扩展精度采样率；
/// AIFC 的 compressionType 决定编码（NONE/twos/sowt/fl32/fl64/ulaw/alaw/ima4）；
/// 时长优先 numSampleFrames / sampleRate（SSND 缺失时才用数据字节估算）。
/// 任何异常格式返回 <see cref="ProbeResult.Fail"/> 并带原因（禁止静默忽略）。
/// </summary>
public sealed class AiffProbe : IAudioProbe
{
    public AudioFormat Format => AudioFormat.Aiff;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Aiff, $"AIFF 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        var header = new byte[12];
        if (!ReadExact(stream, header))
        {
            return ProbeResult.Fail(AudioFormat.Aiff, "文件过小，不是有效的 AIFF 文件");
        }

        if (Encoding.ASCII.GetString(header, 0, 4) != "FORM")
        {
            return ProbeResult.Fail(AudioFormat.Aiff, "不是有效的 AIFF 文件（缺少 FORM 标识）");
        }

        var formType = Encoding.ASCII.GetString(header, 8, 4);
        if (formType is not ("AIFF" or "AIFC"))
        {
            return ProbeResult.Fail(AudioFormat.Aiff, $"不是 AIFF/AIFF-C（FORM 类型 '{formType}'）");
        }

        var isCompressed = formType == "AIFC";

        var channels = 0;
        var sampleSize = 0;
        var sampleRate = 0;
        long sampleFrames = 0;
        string? compression = null;
        var hasComm = false;
        long ssndDataBytes = -1;

        while (stream.Position + 8 <= fileSize)
        {
            var chunkHeader = new byte[8];
            if (!ReadExact(stream, chunkHeader))
            {
                return ProbeResult.Fail(AudioFormat.Aiff, "块头读取失败（文件截断）");
            }

            var chunkId = Encoding.ASCII.GetString(chunkHeader, 0, 4);
            var chunkSize = BinaryPrimitives.ReadInt32BigEndian(chunkHeader.AsSpan(4, 4));
            if (chunkSize < 0)
            {
                return ProbeResult.Fail(AudioFormat.Aiff, $"块 '{chunkId.Trim()}' 声明长度为负数");
            }

            var chunkStart = stream.Position;

            switch (chunkId)
            {
                case "COMM":
                {
                    if (chunkSize < 18)
                    {
                        return ProbeResult.Fail(AudioFormat.Aiff, $"COMM 块长度 {chunkSize} < 18，非法");
                    }

                    var comm = new byte[Math.Min(chunkSize, 64)];
                    if (!ReadExact(stream, comm))
                    {
                        return ProbeResult.Fail(AudioFormat.Aiff, "COMM 块读取失败（文件截断）");
                    }

                    hasComm = true;
                    channels = BinaryPrimitives.ReadUInt16BigEndian(comm.AsSpan(0, 2));
                    sampleFrames = BinaryPrimitives.ReadUInt32BigEndian(comm.AsSpan(2, 4));
                    sampleSize = BinaryPrimitives.ReadUInt16BigEndian(comm.AsSpan(6, 2));
                    sampleRate = (int)Math.Round(ReadExtended80(comm.AsSpan(8, 10)));

                    if (isCompressed && comm.Length >= 22)
                    {
                        compression = Encoding.ASCII.GetString(comm, 18, 4);
                    }

                    break;
                }

                case "SSND":
                {
                    // offset(4) + blockSize(4) + 采样字节；仅用长度兜底估时长。
                    ssndDataBytes = Math.Max(0, chunkSize - 8);
                    break;
                }

                default:
                    break;
            }

            // 块一律按声明长度对齐跳过（偶数补齐）。
            var next = chunkStart + chunkSize + (chunkSize % 2);
            if (next > fileSize)
            {
                return ProbeResult.Fail(AudioFormat.Aiff,
                    $"块 '{chunkId.Trim()}' 声明长度 {chunkSize} 超出文件剩余字节（文件截断）");
            }

            stream.Seek(next, SeekOrigin.Begin);
        }

        if (!hasComm)
        {
            return ProbeResult.Fail(AudioFormat.Aiff, "AIFF 文件中缺少 COMM 块");
        }

        if (channels <= 0 || sampleRate <= 0 || sampleSize <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Aiff,
                $"COMM 块参数非法：channels={channels}, sampleRate={sampleRate}, bits={sampleSize}");
        }

        var codec = ResolveCodec(compression, isCompressed);

        double durationMs;
        if (sampleFrames > 0)
        {
            durationMs = sampleFrames / (double)sampleRate * 1000.0;
        }
        else if (ssndDataBytes > 0)
        {
            var bytesPerFrame = (long)channels * Math.Max(1, sampleSize / 8);
            durationMs = ssndDataBytes / (double)bytesPerFrame / sampleRate * 1000.0;
        }
        else
        {
            return ProbeResult.Fail(AudioFormat.Aiff, "COMM 未声明采样帧数且缺少 SSND 数据块，无法计算时长");
        }

        // 码率统一用 bit/s：PCM 类按采样率×声道×位深算恒定值；压缩类按实际数据量与时长算平均。
        int? bitrate = null;
        if (!isCompressed || compression is "NONE" or "twos" or "sowt")
        {
            bitrate = (int)Math.Round(sampleRate * (double)channels * sampleSize);
        }
        else if (ssndDataBytes > 0 && durationMs > 0)
        {
            bitrate = (int)Math.Round(ssndDataBytes * 8.0 / (durationMs / 1000.0));
        }

        return new ProbeResult(
            AudioFormat.Aiff,
            true,
            null,
            durationMs,
            sampleRate,
            channels,
            sampleSize,
            bitrate,
            codec,
            null);
    }

    private static string ResolveCodec(string? compression, bool isCompressed)
    {
        if (!isCompressed || string.IsNullOrEmpty(compression))
        {
            return "PCM";
        }

        return compression switch
        {
            "NONE" => "PCM",
            "twos" => "PCM (big-endian)",
            "sowt" => "PCM (little-endian)",
            "fl32" or "FL32" => "Float32",
            "fl64" or "FL64" => "Float64",
            "ulaw" or "ULAW" => "µ-law",
            "alaw" or "ALAW" => "A-law",
            "ima4" => "IMA4 ADPCM",
            _ => compression.Trim(),
        };
    }

    /// <summary>AIFF 的 80 位 IEEE 754 扩展精度（1 符号 + 15 指数 + 64 尾数，含显式整数位）。</summary>
    internal static double ReadExtended80(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10)
        {
            return 0;
        }

        var sign = (data[0] & 0x80) != 0 ? -1d : 1d;
        var exponent = ((data[0] & 0x7F) << 8) | data[1];
        var mantissa = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(2, 8));

        if (exponent == 0 && mantissa == 0)
        {
            return 0;
        }

        // 全 1 指数表示 Inf/NaN；音频采样率不该出现，按 0 处理避免污染统计。
        if (exponent == 0x7FFF)
        {
            return 0;
        }

        return sign * Math.ScaleB((double)mantissa, exponent - 16383 - 63);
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
