using System.Buffers.Binary;

namespace WENSoundLibrary.Core.Tests.Playback.Utilities;

/// <summary>
/// 合成 16 位 PCM WAV 生成器（SYNTHETIC DATA，仅用于 Stage 3a 播放/波形测试）。
/// 波形为正弦波，便于断言峰值量级（≈[-1,1]）。
/// </summary>
internal static class SyntheticWavFile
{
    public static string Create(string directory, double seconds = 0.5,
        int sampleRate = 44100, int channels = 2, double frequency = 440.0)
    {
        var frames = (int)(sampleRate * seconds);
        var bytesPerSample = 2;
        var dataBytes = frames * channels * bytesPerSample;
        using var ms = new MemoryStream();

        var fmt = new byte[16];
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(0, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(2, 2), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(4, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(8, 4), sampleRate * channels * bytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(12, 2), (short)(channels * bytesPerSample));
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(14, 2), 16);

        ms.Write("RIFF"u8);
        ms.Write(BitConverter.GetBytes(dataBytes + 4 + 8 + 16));
        ms.Write("WAVE"u8);
        ms.Write("fmt "u8);
        ms.Write(BitConverter.GetBytes(16));
        ms.Write(fmt);
        ms.Write("data"u8);
        ms.Write(BitConverter.GetBytes(dataBytes));

        Span<byte> frame = stackalloc byte[bytesPerSample];
        for (var f = 0; f < frames; f++)
        {
            var sample = Math.Sin(2 * Math.PI * frequency * f / sampleRate);
            BinaryPrimitives.WriteInt16LittleEndian(frame, (short)(sample * short.MaxValue));
            for (var c = 0; c < channels; c++) ms.Write(frame);
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"synthetic-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    /// <summary>写入非音频内容（用于验证"不可读文件抛异常"路径）。</summary>
    public static string CreateCorrupt(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"corrupt-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, "NOT-A-FILE"u8.ToArray());
        return path;
    }
}
