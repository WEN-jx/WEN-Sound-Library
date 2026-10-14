using System.Buffers.Binary;
using System.Text;

namespace WENSoundLibrary.Integration.Tests.Utilities;

/// <summary>
/// 合成 WAV 文件生成器（SYNTHETIC DATA，仅用于测试/性能基准）。
/// 生成标准 RIFF/WAVE PCM 文件；可选嵌入 LIST/INFO 元数据以验证探测路径。
/// </summary>
public static class TestWavWriter
{
    public enum EmbedKind { None, ListInfo, Bext }

    public static void Write(string path, int sampleRate = 44100, int channels = 2, int bits = 16,
        double seconds = 1.0, EmbedKind embed = EmbedKind.None, string? infoTitle = null,
        double frequency = 440.0)
    {
        var frames = (int)(sampleRate * seconds);
        var bytesPerSample = bits / 8;
        var dataBytes = frames * channels * bytesPerSample;
        var ms = new MemoryStream();

        void Chunk(string id, ReadOnlySpan<byte> payload)
        {
            ms.Write(Encoding.ASCII.GetBytes(id));
            ms.Write(BitConverter.GetBytes((int)payload.Length));
            ms.Write(payload);
            if (payload.Length % 2 == 1) ms.WriteByte(0);
        }

        var fmt = new byte[16];
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(0, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(2, 4), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(4, 8), sampleRate);
        var byteRate = sampleRate * channels * bytesPerSample;
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(8, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(12, 2), (short)(channels * bytesPerSample));
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(14, 2), (short)bits);

        ms.Write(Encoding.ASCII.GetBytes("RIFF"));
        ms.Write(BitConverter.GetBytes(dataBytes + 4 + 8 + 16 + (embed == EmbedKind.None ? 0 : 64)));
        ms.Write(Encoding.ASCII.GetBytes("WAVE"));
        Chunk("fmt ", fmt);

        if (embed == EmbedKind.Bext)
        {
            var bext = new byte[64];
            Encoding.ASCII.GetBytes("SYNTHETIC-DESC").CopyTo(bext, 0);
            Chunk("bext", bext);
        }
        else if (embed == EmbedKind.ListInfo)
        {
            var info = new MemoryStream();
            info.Write(Encoding.ASCII.GetBytes("INFO"));
            var title = Encoding.ASCII.GetBytes(infoTitle ?? "SYNTHETIC TITLE");
            info.Write(Encoding.ASCII.GetBytes("INAM"));
            info.Write(BitConverter.GetBytes(title.Length));
            info.Write(title);
            if (title.Length % 2 == 1) info.WriteByte(0);
            Chunk("LIST", info.ToArray());
        }

        // data chunk（正弦波，采样值不依赖采样率假设）
        ms.Write(Encoding.ASCII.GetBytes("data"));
        ms.Write(BitConverter.GetBytes(dataBytes));
        var buffer = new byte[bytesPerSample];
        for (var f = 0; f < frames; f++)
        {
            var sample = Math.Sin(2 * Math.PI * frequency * f / sampleRate);
            for (var c = 0; c < channels; c++)
            {
                switch (bits)
                {
                    case 16:
                        BinaryPrimitives.WriteInt16LittleEndian(buffer, (short)(sample * short.MaxValue));
                        break;
                    case 24:
                        var v = (int)(sample * 8388607);
                        buffer[0] = (byte)v;
                        buffer[1] = (byte)(v >> 8);
                        buffer[2] = (byte)(v >> 16);
                        break;
                    case 32:
                        BinaryPrimitives.WriteInt32LittleEndian(buffer, (int)(sample * int.MaxValue));
                        break;
                    default:
                        throw new NotSupportedException($"bits={bits}");
                }
                ms.Write(buffer);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, ms.ToArray());
    }

    /// <summary>快捷创建：目录下 N 个命名一致的合成文件。</summary>
    public static int WriteSeries(string directory, string prefix, int count,
        int sampleRate = 44100, int channels = 2, int bits = 16, double seconds = 0.5)
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; i < count; i++)
        {
            Write(Path.Combine(directory, $"{prefix}{i:0000}.wav"), sampleRate, channels, bits, seconds);
        }
        return count;
    }
}
