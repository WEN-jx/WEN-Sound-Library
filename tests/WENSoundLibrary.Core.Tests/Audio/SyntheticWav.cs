using System.Buffers.Binary;
using System.Text;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>
/// 合成 WAV 构造器（SYNTHETIC DATA，仅测试用；与 Integration.Tests 的 TestWavWriter 相互独立，
/// 因为 Core.Tests 不引用 Integration 程序集）。支持 fmt/data/LIST-INFO/bext 及各类残缺形态。
/// </summary>
internal static class SyntheticWav
{
    public static byte[] Build(
        int sampleRate = 44100,
        int channels = 2,
        int bits = 16,
        int frames = 100,
        bool includeFmt = true,
        bool includeData = true,
        bool listInfo = false,
        string? infoTitle = null,
        bool bext = false,
        int riffMagic = 0)
    {
        var bytesPerSample = bits / 8;
        var dataBytes = frames * channels * bytesPerSample;
        var ms = new MemoryStream();

        void Chunk(string id, ReadOnlySpan<byte> payload)
        {
            ms.Write(Encoding.ASCII.GetBytes(id));
            ms.Write(BitConverter.GetBytes((int)payload.Length));
            ms.Write(payload);
            if (payload.Length % 2 == 1)
            {
                ms.WriteByte(0);
            }
        }

        var fmt = new byte[16];
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(0, 2), 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(2, 4), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(4, 8), sampleRate);
        var byteRate = sampleRate * channels * bytesPerSample;
        BinaryPrimitives.WriteInt32LittleEndian(fmt.AsSpan(8, 4), byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(12, 2), (short)(channels * bytesPerSample));
        BinaryPrimitives.WriteInt16LittleEndian(fmt.AsSpan(14, 2), (short)bits);

        var headLength = 12 + (includeFmt ? 8 + 16 : 0) + (bext ? 8 + 65 : 0) + (listInfo ? 8 + 4 + 8 + (infoTitle?.Length ?? 14) : 0) + (includeData ? 8 : 0);
        var riffSize = riffMagic == 0 ? dataBytes + headLength - 8 : riffMagic;

        ms.Write(Encoding.ASCII.GetBytes("RIFF"));
        ms.Write(BitConverter.GetBytes(riffSize));
        ms.Write(Encoding.ASCII.GetBytes("WAVE"));

        if (includeFmt)
        {
            Chunk("fmt ", fmt);
        }

        if (bext)
        {
            var payload = new byte[65];
            Encoding.ASCII.GetBytes("SYNTHETIC-DESC").CopyTo(payload, 0);
            Chunk("bext", payload);
        }

        if (listInfo)
        {
            var title = Encoding.ASCII.GetBytes(infoTitle ?? "SYNTHETIC TITLE");
            var info = new MemoryStream();
            info.Write(Encoding.ASCII.GetBytes("INFO"));
            info.Write(Encoding.ASCII.GetBytes("INAM"));
            info.Write(BitConverter.GetBytes(title.Length));
            info.Write(title);
            if (title.Length % 2 == 1)
            {
                info.WriteByte(0);
            }

            Chunk("LIST", info.ToArray());
        }

        if (includeData)
        {
            ms.Write(Encoding.ASCII.GetBytes("data"));
            ms.Write(BitConverter.GetBytes(dataBytes));
            ms.Write(new byte[dataBytes]);
        }

        return ms.ToArray();
    }

    public static void Write(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(path, bytes);
    }

    public static string TempPath(string name) =>
        Path.Combine(Path.GetTempPath(), "wensl-audio-tests-" + Guid.CreateVersion7().ToString("N"), name);
}
