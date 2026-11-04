using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Audio;

/// <summary>
/// WAV 探测器（纯解析，不解码；ARCHITECTURE §5 / 施工单 Stage 2 §3.1）：
/// RIFF 与 RF64 容器；fmt / bext / LIST-INFO / id3 块；
/// 时长优先 data 块帧数（dataSize / blockAlign → 秒），无 data 块时用 byteRate 按剩余字节估算；
/// 位深/采样率/声道/比特率；任何异常格式返回 <see cref="ProbeResult.Fail"/> 并带原因（禁止静默忽略）。
/// </summary>
public sealed class WavProbe : IAudioProbe
{
    /// <summary>
    /// WAV format tag → 编码名。除 PCM/浮点外，音效库里常见 ADPCM（tag=2）、
    /// A-law/µ-law 与内嵌 MP3；这些容器同样能用 byteRate 算时长，不该整体判失败。
    /// </summary>
    private static readonly Dictionary<int, string> CodecNames = new()
    {
        [0x0001] = "pcm",
        [0x0002] = "ADPCM",
        [0x0003] = "float",
        [0x0006] = "A-law",
        [0x0007] = "µ-law",
        [0x0011] = "IMA ADPCM",
        [0x0050] = "MPEG",
        [0x0055] = "MP3",
        [0x00FF] = "AAC",
        [0x0161] = "WMA",
    };

    public AudioFormat Format => AudioFormat.Wav;

    public ProbeResult Probe(string path, long fileSize)
    {
        try
        {
            return ProbeCore(path, fileSize);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException or EndOfStreamException)
        {
            return ProbeResult.Fail(AudioFormat.Wav, $"WAV 解析失败：{ex.Message}");
        }
    }

    private static ProbeResult ProbeCore(string path, long fileSize)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = new byte[12];
        if (!ReadExact(stream, header))
        {
            return ProbeResult.Fail(AudioFormat.Wav, "文件过小，不是有效的 RIFF/RF64 WAV 文件");
        }

        var riff = Encoding.ASCII.GetString(header, 0, 4);
        var isRf64 = riff == "RF64";
        if (!isRf64 && riff != "RIFF")
        {
            return ProbeResult.Fail(AudioFormat.Wav, $"不是有效的 WAV 文件（缺少 RIFF/RF64 标识，实际 '{riff}'）");
        }

        var wave = Encoding.ASCII.GetString(header, 8, 4);
        if (wave != "WAVE")
        {
            return ProbeResult.Fail(AudioFormat.Wav, $"不是有效的 WAV 文件（缺少 WAVE 标识，实际 '{wave}'）");
        }

        // ds64（仅 RF64）：保存 64 位尺寸，后续块尺寸 0xFFFFFFFF 时回退。
        long ds64DataSize = -1;
        long dataOffset = -1;
        long dataSize = -1;

        var formatTag = 0;
        var channels = 0;
        var sampleRate = 0;
        var byteRate = 0L;
        var blockAlign = 0;
        var bits = 0;
        var validBits = 0;
        int? extensibleCode = null;

        string? bextDescription = null;
        string? infoTitle = null;
        string? infoArtist = null;
        string? infoProduct = null;
        string? infoComment = null;
        string? infoCreationDate = null;
        string? infoGenre = null;
        string? id3Title = null;
        string? id3Artist = null;
        string? id3Album = null;
        bool hasData = false;
        bool hasFmt = false;
        long fmtEnd = -1; // fmt 块载荷结束位置（无 data 块时按其余字节估算时长）

        while (stream.Position + 8 <= fileSize)
        {
            var chunkHeader = new byte[8];
            if (!ReadExact(stream, chunkHeader))
            {
                return ProbeResult.Fail(AudioFormat.Wav, "块头读取失败（文件截断）");
            }

            var chunkId = Encoding.ASCII.GetString(chunkHeader, 0, 4);
            var declared = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader.AsSpan(4, 4));
            long chunkSize = declared;

            if (chunkId == "ds64")
            {
                var ds64 = new byte[Math.Min(declared, fileSize - stream.Position)];
                if (!ReadExact(stream, ds64))
                {
                    return ProbeResult.Fail(AudioFormat.Wav, "ds64 块读取失败（文件截断）");
                }

                if (ds64.Length >= 16)
                {
                    ds64DataSize = BinaryPrimitives.ReadInt64LittleEndian(ds64.AsSpan(8, 8));
                }

                AlignEven(stream, ds64.Length);
                continue;
            }

            if (declared == 0xFFFFFFFF && ds64DataSize >= 0)
            {
                // RF64 大块：尺寸取 ds64 报告的 dataSize（仅 data 块有意义）。
                chunkSize = chunkId == "data" ? ds64DataSize : fileSize - stream.Position;
            }

            var chunkStart = stream.Position;
            var remaining = fileSize - chunkStart;
            if (chunkSize > remaining)
            {
                return ProbeResult.Fail(AudioFormat.Wav,
                    $"块 '{chunkId.Trim()}' 声明长度 {chunkSize} 超出文件剩余 {remaining} 字节（文件截断）");
            }

            switch (chunkId)
            {
                case "fmt ":
                {
                    if (chunkSize < 16)
                    {
                        return ProbeResult.Fail(AudioFormat.Wav, $"fmt 块长度 {chunkSize} < 16，非法 WAV 格式块");
                    }

                    var fmt = new byte[chunkSize];
                    if (!ReadExact(stream, fmt))
                    {
                        return ProbeResult.Fail(AudioFormat.Wav, "fmt 块读取失败（文件截断）");
                    }

                    hasFmt = true;
                    fmtEnd = chunkStart + chunkSize;
                    formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(0, 2));
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2, 2));
                    sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(4, 4));
                    byteRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.AsSpan(8, 4));
                    blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(12, 2));
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14, 2));

                    if (formatTag == 0xFFFE && chunkSize >= 40)
                    {
                        var cbSize = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(16, 18));
                        if (cbSize >= 22)
                        {
                            validBits = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(18, 20));
                            extensibleCode = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(24, 26));
                        }
                    }

                    break;
                }

                case "data":
                {
                    hasData = true;
                    dataOffset = chunkStart;
                    dataSize = chunkSize;
                    // data 通常是最大块，跳过即可（不需要读内容）。
                    stream.Seek(chunkStart + chunkSize, SeekOrigin.Begin);
                    break;
                }

                case "bext":
                {
                    var payload = new byte[chunkSize];
                    if (!ReadExact(stream, payload))
                    {
                        return ProbeResult.Fail(AudioFormat.Wav, "bext 块读取失败（文件截断）");
                    }

                    bextDescription = ReadCString(payload, 0, 256);
                    break;
                }

                case "LIST":
                {
                    var payload = new byte[chunkSize];
                    if (!ReadExact(stream, payload))
                    {
                        return ProbeResult.Fail(AudioFormat.Wav, "LIST 块读取失败（文件截断）");
                    }

                    if (payload.Length >= 4 && Encoding.ASCII.GetString(payload, 0, 4) == "INFO")
                    {
                        ParseListInfo(payload, ref infoTitle, ref infoArtist, ref infoProduct,
                            ref infoComment, ref infoCreationDate, ref infoGenre);
                    }

                    break;
                }

                case "id3 ":
                case "ID3 ":
                {
                    var payload = new byte[chunkSize];
                    if (!ReadExact(stream, payload))
                    {
                        return ProbeResult.Fail(AudioFormat.Wav, "id3 块读取失败（文件截断）");
                    }

                    ParseId3(payload, ref id3Title, ref id3Artist, ref id3Album);
                    break;
                }

                default:
                    // 未知块：按声明长度跳过（带 even 对齐补齐）。
                    break;
            }

            if (stream.Position < chunkStart + chunkSize)
            {
                stream.Seek(chunkStart + chunkSize, SeekOrigin.Begin);
            }

            AlignEven(stream, Math.Max(chunkSize, 0));
        }

        // 走查结束后残留 1..7 字节：不足以构成下一个块头 → 文件被截断。
        var trailing = fileSize - stream.Position;
        if (trailing > 0 && trailing < 8)
        {
            return ProbeResult.Fail(AudioFormat.Wav,
                $"块走查结束后残留 {trailing} 字节（不足一个块头，文件截断）");
        }

        if (!hasFmt)
        {
            return ProbeResult.Fail(AudioFormat.Wav, "WAV 文件中缺少 fmt 块");
        }

        var effectiveTag = formatTag == 0xFFFE ? extensibleCode ?? 1 : formatTag;
        if (!CodecNames.ContainsKey(effectiveTag))
        {
            return ProbeResult.Fail(AudioFormat.Wav, $"不支持的 WAV 音频格式 tag=0x{effectiveTag:X4}");
        }

        if (channels <= 0 || sampleRate <= 0 || byteRate <= 0 || bits <= 0)
        {
            return ProbeResult.Fail(AudioFormat.Wav,
                $"fmt 块参数非法：channels={channels}, sampleRate={sampleRate}, byteRate={byteRate}, bits={bits}");
        }

        var effectiveBits = validBits > 0 ? validBits : bits;

        // 时长：优先 data 块帧数（dataSize / blockAlign → 秒 = dataSize / byteRate）；无 data 块用 byteRate 估算。
        double durationMs;
        if (hasData && dataSize >= 0 && blockAlign > 0)
        {
            durationMs = dataSize / (double)byteRate * 1000.0;
        }
        else if (byteRate > 0 && dataOffset >= 0)
        {
            // 有 data 位置但尺寸不可用：按 dataOffset 之后的剩余音频字节估算。
            var audioBytes = Math.Max(0, fileSize - dataOffset);
            durationMs = audioBytes / (double)byteRate * 1000.0;
        }
        else if (byteRate > 0)
        {
            // 无 data 块：fmt 载荷之后的字节视为音频数据（元数据块按头部开销计），按 byteRate 估算。
            var audioBytes = fmtEnd >= 0 ? Math.Max(0, fileSize - fmtEnd) : 0;
            durationMs = audioBytes / (double)byteRate * 1000.0;
        }
        else
        {
            return ProbeResult.Fail(AudioFormat.Wav, "无法计算时长：缺少 data 块且 byteRate 无效");
        }

        var codec = CodecNames[effectiveTag];
        var bitrate = byteRate * 8;

        var meta = BuildMetaJson(bextDescription, infoTitle, infoArtist, infoProduct, infoComment,
            infoCreationDate, infoGenre, id3Title, id3Artist, id3Album);

        return new ProbeResult(
            AudioFormat.Wav,
            Success: true,
            Error: null,
            DurationMs: durationMs,
            SampleRate: sampleRate,
            Channels: channels,
            BitDepth: effectiveBits,
            Bitrate: (int?)bitrate,
            Codec: codec,
            EmbeddedMetaJson: meta);
    }

    private static void AlignEven(Stream stream, long chunkSize)
    {
        // RIFF 要求奇数长度块后跟 1 字节补齐；块读取已按声明长度完成，仅当跨块时修正。
        if (chunkSize % 2 == 1)
        {
            stream.Seek(1, SeekOrigin.Current);
        }
    }

    private static void ParseListInfo(
        byte[] payload,
        ref string? title,
        ref string? artist,
        ref string? product,
        ref string? comment,
        ref string? creationDate,
        ref string? genre)
    {
        var pos = 4; // 跳过 "INFO"
        while (pos + 8 <= payload.Length)
        {
            var field = Encoding.ASCII.GetString(payload, pos, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(pos + 4, 4));
            pos += 8;
            if (size > payload.Length - pos)
            {
                return; // 截断的 INFO 子块
            }

            var value = ReadCString(payload, pos, (int)size);
            pos += (int)size;
            if (size % 2 == 1 && pos < payload.Length)
            {
                pos++;
            }

            switch (field)
            {
                case "INAM": title = value; break;
                case "IART": artist = value; break;
                case "IPRD": product = value; break;
                case "ICMT": comment = value; break;
                case "ICRD": creationDate = value; break;
                case "IGNR": genre = value; break;
            }
        }
    }

    private static void ParseId3(byte[] payload, ref string? title, ref string? artist, ref string? album)
    {
        if (payload.Length < 10 || Encoding.ASCII.GetString(payload, 0, 3) != "ID3")
        {
            return;
        }

        var versionMajor = payload[3];
        var flags = payload[5];
        var tagSize = (payload[6] << 21) | (payload[7] << 14) | (payload[8] << 7) | payload[9];
        var pos = 10;
        var end = Math.Min(payload.Length, 10 + tagSize);

        while (versionMajor >= 3 && pos + 10 <= end)
        {
            var frameId = Encoding.ASCII.GetString(payload, pos, 4);
            if (frameId.Trim('\0').Length == 0)
            {
                break;
            }

            var frameSize = versionMajor == 4
                ? ((payload[pos + 4] << 21) | (payload[pos + 5] << 14) | (payload[pos + 6] << 7) | payload[pos + 7])
                : BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(pos + 4, 4));
            pos += 10;
            if (frameSize <= 0 || pos + frameSize > end)
            {
                break;
            }

            var frame = payload.AsSpan(pos, frameSize);
            var text = DecodeId3Text(frame);
            pos += frameSize;

            switch (frameId)
            {
                case "TIT2": title = text; break;
                case "TPE1": artist = text; break;
                case "TALB": album = text; break;
            }
        }

        _ = flags;
    }

    private static string? DecodeId3Text(ReadOnlySpan<byte> frame)
    {
        if (frame.Length == 0)
        {
            return null;
        }

        var encoding = frame[0];
        var body = frame[1..];
        try
        {
            return encoding switch
            {
                0 => Encoding.Latin1.GetString(body).TrimEnd('\0'),
                1 => DecodeUtf16(body, bigEndian: true).TrimEnd('\0'),
                2 => DecodeUtf16(body, bigEndian: false).TrimEnd('\0'),
                3 => Encoding.UTF8.GetString(body).TrimEnd('\0'),
                _ => null,
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string DecodeUtf16(ReadOnlySpan<byte> body, bool bigEndian)
    {
        var chars = new char[body.Length / 2];
        for (var i = 0; i < chars.Length; i++)
        {
            var lo = bigEndian ? body[(i * 2) + 1] : body[i * 2];
            var hi = bigEndian ? body[i * 2] : body[(i * 2) + 1];
            chars[i] = (char)((hi << 8) | lo);
        }

        return new string(chars);
    }

    private static string? BuildMetaJson(
        string? bextDescription,
        string? infoTitle,
        string? infoArtist,
        string? infoProduct,
        string? infoComment,
        string? infoCreationDate,
        string? infoGenre,
        string? id3Title,
        string? id3Artist,
        string? id3Album)
    {
        var fields = new (string Key, string? Value)[]
        {
            ("bextDescription", bextDescription),
            ("title", infoTitle),
            ("artist", infoArtist),
            ("product", infoProduct),
            ("comment", infoComment),
            ("creationDate", infoCreationDate),
            ("genre", infoGenre),
            ("id3Title", id3Title),
            ("id3Artist", id3Artist),
            ("id3Album", id3Album),
        };

        var sb = new StringBuilder();
        sb.Append('{');
        var first = true;
        foreach (var (key, value) in fields)
        {
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            sb.Append('"').Append(key).Append("\":");
            AppendJsonString(sb, value!);
        }

        sb.Append('}');
        return sb.Length == 2 ? null : sb.ToString();
    }

    private static void AppendJsonString(StringBuilder sb, string value)
    {
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
    }

    private static string? ReadCString(byte[] buffer, int offset, int maxLength)
    {
        var span = buffer.AsSpan(offset, Math.Min(maxLength, buffer.Length - offset));
        var end = span.IndexOf((byte)0);
        var text = end >= 0 ? span[..end] : span;
        return text.Length == 0 ? null : Encoding.Latin1.GetString(text);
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
