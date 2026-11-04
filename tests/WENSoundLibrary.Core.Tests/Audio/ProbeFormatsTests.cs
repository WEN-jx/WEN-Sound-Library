using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>
/// 新增容器探测器（AIFF / FLAC / OGG / M4A）的合成样本测试。
/// 全部用内存构造的最小合法容器，验证「时长/采样率/声道/位深/码率/编码」六项一次采全，
/// 以及不支持扩展名必须带原因失败（禁止静默给出空值）。
/// </summary>
[Trait("Data", "Synthetic")]
public sealed class ProbeFormatsTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "wensl-probe-formats-" + Guid.CreateVersion7().ToString("N"));

    public ProbeFormatsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Aiff_Pcm24_48k_Stereo_OneSecond()
    {
        var path = Path.Combine(_root, "tone.aif");
        File.WriteAllBytes(path, SyntheticAiff.Build(channels: 2, sampleRate: 48000, bits: 24, frames: 48000));

        var result = new AiffProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal("PCM", result.Codec);
        Assert.Equal(48000, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Equal(24, result.BitDepth);
        Assert.Equal(2304000, result.Bitrate); // 48000 × 2 × 24（单位 bit/s）
        Assert.InRange(result.DurationMs!.Value, 999, 1001);
    }

    [Fact]
    public void Aiff_NotForm_ReportsReason()
    {
        var path = Path.Combine(_root, "bad.aiff");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("RIFFxxxxWAVE"));

        var result = new AiffProbe().Probe(path, new FileInfo(path).Length);

        Assert.False(result.Success);
        Assert.Contains("FORM", result.Error);
    }

    [Fact]
    public void Flac_16bit_44k1_Stereo_TwoSeconds()
    {
        var path = Path.Combine(_root, "music.flac");
        File.WriteAllBytes(path, SyntheticFlac.Build(sampleRate: 44100, channels: 2, bits: 16, totalSamples: 88200));

        var result = new FlacProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal("FLAC", result.Codec);
        Assert.Equal(44100, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Equal(16, result.BitDepth);
        Assert.InRange(result.DurationMs!.Value, 1999, 2001);
        Assert.NotNull(result.Bitrate);
    }

    [Fact]
    public void Ogg_Vorbis_48k_Stereo_TwoSeconds()
    {
        var path = Path.Combine(_root, "ambience.ogg");
        File.WriteAllBytes(path, SyntheticOgg.BuildVorbis(sampleRate: 48000, channels: 2, granule: 96000, nominalBitrate: 192000));

        var result = new OggProbe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal("Vorbis", result.Codec);
        Assert.Equal(48000, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Null(result.BitDepth); // 变换编码没有固定位深
        Assert.Equal(192000, result.Bitrate);
        Assert.InRange(result.DurationMs!.Value, 1999, 2001);
    }

    [Fact]
    public void Mp4_Aac_44k1_Stereo_TwoSeconds()
    {
        var path = Path.Combine(_root, "sfx.m4a");
        File.WriteAllBytes(path, SyntheticMp4.BuildAac(timescale: 44100, duration: 88200, sampleRate: 44100, channels: 2, bits: 16));

        var result = new Mp4Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal("AAC", result.Codec);
        Assert.Equal(44100, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Equal(16, result.BitDepth);
        Assert.InRange(result.DurationMs!.Value, 1999, 2001);
    }

    [Fact]
    public void Dispatcher_RoutesAllSupportedExtensions()
    {
        Assert.Contains(".aiff", ProbeDispatcher.SupportedExtensions);
        Assert.Contains(".flac", ProbeDispatcher.SupportedExtensions);
        Assert.Contains(".m4a", ProbeDispatcher.SupportedExtensions);

        var unknown = ProbeDispatcher.ProbeFile(Path.Combine(_root, "x.xyz"), 10);
        Assert.False(unknown.Success);
        Assert.Equal(AudioFormat.Other, unknown.Format);
        Assert.Contains(".xyz", unknown.Error);
    }
}

internal static class SyntheticAiff
{
    public static byte[] Build(int channels, int sampleRate, int bits, long frames)
    {
        var bytesPerFrame = channels * (bits / 8);
        var data = new byte[bytesPerFrame * frames];

        var comm = new byte[18];
        BinaryPrimitives.WriteUInt16BigEndian(comm.AsSpan(0, 2), (ushort)channels);
        BinaryPrimitives.WriteUInt32BigEndian(comm.AsSpan(2, 4), (uint)frames);
        BinaryPrimitives.WriteUInt16BigEndian(comm.AsSpan(6, 2), (ushort)bits);
        WriteExtended80(comm.AsSpan(8, 10), sampleRate);

        using var ms = new MemoryStream();
        var body = new List<byte>();
        body.AddRange(Chunk("COMM", comm));
        body.AddRange(Chunk("SSND", [0, 0, 0, 0, 0, 0, 0, 0, .. data]));

        ms.Write(Encoding.ASCII.GetBytes("FORM"));
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, body.Count + 4);
        ms.Write(size);
        ms.Write(Encoding.ASCII.GetBytes("AIFF"));
        ms.Write(body.ToArray());
        return ms.ToArray();
    }

    private static byte[] Chunk(string id, byte[] payload)
    {
        var result = new byte[8 + payload.Length + (payload.Length % 2)];
        Encoding.ASCII.GetBytes(id, result);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(4, 4), payload.Length);
        payload.CopyTo(result, 8);
        return result;
    }

    private static void WriteExtended80(Span<byte> target, int value)
    {
        var exponent = 16383 + 15; // 44100 落在 [2^15, 2^16)
        var mantissa = (ulong)value << 48;
        BinaryPrimitives.WriteUInt16BigEndian(target, (ushort)exponent);
        BinaryPrimitives.WriteUInt64BigEndian(target[2..], mantissa);
    }
}

internal static class SyntheticFlac
{
    public static byte[] Build(int sampleRate, int channels, int bits, long totalSamples)
    {
        var info = new byte[34];
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(0, 2), 4096);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(2, 2), 4096);

        // 20 位采样率 + 3 位声道数-1 + 5 位位深-1，从第 10 字节起。
        var packed = ((long)sampleRate << 44) | ((long)(channels - 1) << 41) | ((long)(bits - 1) << 36) | totalSamples;
        for (var i = 0; i < 8; i++)
        {
            info[10 + i] = (byte)(packed >> (56 - 8 * i));
        }

        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("fLaC"));
        // 最后一个元数据块：type=0(STREAMINFO)，长度 34。
        ms.Write([0x80, 0x00, 0x00, 0x22]);
        ms.Write(info);
        ms.Write(new byte[256]); // 伪造的音频帧，让码率非零
        return ms.ToArray();
    }
}

internal static class SyntheticOgg
{
    public static byte[] BuildVorbis(int sampleRate, int channels, long granule, int nominalBitrate)
    {
        var head = new byte[30];
        Encoding.ASCII.GetBytes("\x01vorbis", head);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(7, 4), 0);
        head[11] = (byte)channels;
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(12, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(16, 4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(20, 4), nominalBitrate);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(24, 4), 0);
        head[28] = 0xB8;
        head[29] = 1;

        using var ms = new MemoryStream();
        ms.Write(Page(granule: 0, segments: [30], payload: head));
        ms.Write(new byte[512]);
        ms.Write(Page(granule, segments: [], payload: []));
        return ms.ToArray();
    }

    private static byte[] Page(long granule, byte[] segments, byte[] payload)
    {
        var page = new byte[27 + segments.Length + payload.Length];
        Encoding.ASCII.GetBytes("OggS", page);
        page[4] = 0;
        page[5] = 0;
        BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6, 8), granule);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(14, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(page.AsSpan(18, 4), 0);
        page[26] = (byte)segments.Length;
        segments.CopyTo(page, 27);
        payload.CopyTo(page, 27 + segments.Length);
        return page;
    }
}

internal static class SyntheticMp4
{
    public static byte[] BuildAac(long timescale, long duration, int sampleRate, int channels, int bits)
    {
        var mvhd = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(12, 4), (uint)timescale);
        BinaryPrimitives.WriteUInt32BigEndian(mvhd.AsSpan(16, 4), (uint)duration);

        var entry = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(0, 4), 36);
        Encoding.ASCII.GetBytes("mp4a", entry.AsSpan(4, 4));
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(24, 2), (ushort)channels);
        BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(26, 2), (ushort)bits);
        BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(32, 4), (uint)sampleRate << 16);

        var stsdPayload = new byte[8 + entry.Length];
        BinaryPrimitives.WriteUInt32BigEndian(stsdPayload.AsSpan(4, 4), 1);
        entry.CopyTo(stsdPayload, 8);

        var stbl = Box("stbl", Box("stsd", stsdPayload));
        var minf = Box("minf", stbl);
        var mdia = Box("mdia", minf);
        var trak = Box("trak", mdia);
        var moov = Box("moov", [.. Box("mvhd", mvhd), .. trak]);
        var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("M4A isomiso2"));

        return [.. ftyp, .. moov, .. Box("mdat", new byte[1024])];
    }

    private static byte[] Box(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)box.Length);
        Encoding.ASCII.GetBytes(type, box.AsSpan(4, 4));
        payload.CopyTo(box, 8);
        return box;
    }
}
