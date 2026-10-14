using System.Buffers.Binary;
using System.Text;
using WENSoundLibrary.Core.Audio;
using WENSoundLibrary.Core.Scan;

namespace WENSoundLibrary.Core.Tests.Audio;

/// <summary>
/// 合成 MP3 帧构造器（SYNTHETIC DATA）：MPEG1 Layer III、44.1kHz、立体声、128kbps CBR，
/// 帧长 = floor(144*128000/44100) = 417 字节；可选 Xing/VBRI 头与 ID3v2 头。
/// </summary>
internal static class SyntheticMp3
{
    public const int FrameLength = 417;
    public const int SamplesPerFrame = 1152;

    public static byte[] BuildCbr(int frames = 20)
    {
        var buffer = new byte[frames * FrameLength];
        for (var i = 0; i < frames; i++)
        {
            WriteFrameHeader(buffer.AsSpan(i * FrameLength, 4));
        }

        return buffer;
    }

    /// <summary>VBR：首帧携带 Xing 头（frames 字段覆盖真实帧数），其后跟随若干普通帧。</summary>
    public static byte[] BuildXingVbr(int xingFrames = 50, int actualFrames = 10)
    {
        var buffer = new byte[actualFrames * FrameLength];
        WriteFrameHeader(buffer.AsSpan(0, 4));
        var sideInfo = 32; // MPEG1 立体声
        var xingPos = 4 + sideInfo;
        Encoding.ASCII.GetBytes("Xing").CopyTo(buffer, xingPos);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(xingPos + 4, 4), 0x00000001); // frames flag
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(xingPos + 8, 4), (uint)xingFrames);
        for (var i = 1; i < actualFrames; i++)
        {
            WriteFrameHeader(buffer.AsSpan(i * FrameLength, 4));
        }

        return buffer;
    }

    /// <summary>VBR：首帧携带 VBRI 头（offset 4+36，frames 在 +14）。</summary>
    public static byte[] BuildVbriVbr(int vbriFrames = 40, int actualFrames = 8)
    {
        var buffer = new byte[actualFrames * FrameLength];
        WriteFrameHeader(buffer.AsSpan(0, 4));
        var pos = 4 + 36;
        Encoding.ASCII.GetBytes("VBRI").CopyTo(buffer, pos);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(pos + 4, 2), 1);     // version
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(pos + 6, 2), 0);     // delay
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(pos + 8, 2), 0);     // quality
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(pos + 10, 4), (uint)(actualFrames * FrameLength)); // bytes
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(pos + 14, 4), (uint)vbriFrames); // frames
        for (var i = 1; i < actualFrames; i++)
        {
            WriteFrameHeader(buffer.AsSpan(i * FrameLength, 4));
        }

        return buffer;
    }

    /// <summary>ID3v2.3 头（syncsafe 尺寸）+ 标签体 + 音频区。</summary>
    public static byte[] WithId3v2(byte[] audio, int tagBodySize = 16)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("ID3"));
        ms.WriteByte(3);
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.Write(SyncSafe(tagBodySize));
        ms.Write(new byte[tagBodySize]);
        ms.Write(audio);
        return ms.ToArray();
    }

    /// <summary>音频区 + ID3v1 尾（128 字节 "TAG"）。</summary>
    public static byte[] WithId3v1(byte[] audio)
    {
        var tail = new byte[128];
        Encoding.ASCII.GetBytes("TAG").CopyTo(tail, 0);
        var result = new byte[audio.Length + tail.Length];
        audio.CopyTo(result, 0);
        tail.CopyTo(result, audio.Length);
        return result;
    }

    public static byte[] BrokenHeader()
    {
        var buffer = new byte[4096];
        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = (byte)(i * 7 % 251);
        }

        return buffer;
    }

    private static void WriteFrameHeader(Span<byte> at)
    {
        at[0] = 0xFF;
        at[1] = 0xFB; // MPEG1 Layer III, 无 CRC
        at[2] = 0x90; // 128kbps, 44100Hz, 无 padding
        at[3] = 0x00; // 立体声
    }

    private static byte[] SyncSafe(int size) =>
        [(byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F)];

    public static string TempPath(string name) =>
        Path.Combine(Path.GetTempPath(), "wensl-audio-tests-" + Guid.CreateVersion7().ToString("N"), name);
}

/// <summary>MP3 探测器单元测试（合成数据）。</summary>
[Trait("Data", "Synthetic")]
public sealed class Mp3ProbeTests : IDisposable
{
    private readonly string _root = SyntheticMp3.TempPath("mp3");

    public Mp3ProbeTests() => Directory.CreateDirectory(_root);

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

    private string Write(byte[] bytes, string name = "a.mp3")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void Probe_Cbr_ParsesFrameHeaderFields()
    {
        var path = Write(SyntheticMp3.BuildCbr(20));

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(AudioFormat.Mp3, result.Format);
        Assert.Equal(44100, result.SampleRate);
        Assert.Equal(2, result.Channels);
        Assert.Equal(128000, result.Bitrate);
        Assert.Equal("mp3", result.Codec);
        Assert.Null(result.BitDepth); // 有损压缩无位深
        var expectedMs = 20.0 * SyntheticMp3.SamplesPerFrame / 44100 * 1000;
        Assert.Equal(expectedMs, result.DurationMs!.Value, 1);
    }

    [Fact]
    public void Probe_XingVbr_UsesXingFrameCountForDuration()
    {
        var path = Write(SyntheticMp3.BuildXingVbr(xingFrames: 50, actualFrames: 10));

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        var expectedMs = 50.0 * SyntheticMp3.SamplesPerFrame / 44100 * 1000;
        Assert.Equal(expectedMs, result.DurationMs!.Value, 1);
    }

    [Fact]
    public void Probe_VbriVbr_UsesVbriFrameCountForDuration()
    {
        var path = Write(SyntheticMp3.BuildVbriVbr(vbriFrames: 40, actualFrames: 8));

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        var expectedMs = 40.0 * SyntheticMp3.SamplesPerFrame / 44100 * 1000;
        Assert.Equal(expectedMs, result.DurationMs!.Value, 1);
    }

    [Fact]
    public void Probe_Id3v2Prefix_SkipsTagAndParsesAudio()
    {
        var path = Write(SyntheticMp3.WithId3v2(SyntheticMp3.BuildCbr(15)));

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(44100, result.SampleRate);
        var expectedMs = 15.0 * SyntheticMp3.SamplesPerFrame / 44100 * 1000;
        Assert.Equal(expectedMs, result.DurationMs!.Value, 1);
    }

    [Fact]
    public void Probe_Id3v1Tail_DoesNotBreakParsing()
    {
        var path = Write(SyntheticMp3.WithId3v1(SyntheticMp3.BuildCbr(12)));

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        var expectedMs = 12.0 * SyntheticMp3.SamplesPerFrame / 44100 * 1000;
        Assert.Equal(expectedMs, result.DurationMs!.Value, 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Probe_TooSmallFile_FailsWithReason(int size)
    {
        var path = Write(new byte[size]);

        var result = new Mp3Probe().Probe(path, size);

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void Probe_BrokenHeader_FailsWithReason()
    {
        var path = Write(SyntheticMp3.BrokenHeader());

        var result = new Mp3Probe().Probe(path, new FileInfo(path).Length);

        Assert.False(result.Success);
        Assert.Contains("帧", result.Error);
    }

    [Fact]
    public void Dispatcher_UppercaseMp3Extension_DispatchesCaseInsensitive()
    {
        var path = Write(SyntheticMp3.BuildCbr(5), "LOUD.MP3");

        var result = ProbeDispatcher.ProbeFile(path, new FileInfo(path).Length);

        Assert.True(result.Success, result.Error);
        Assert.Equal(AudioFormat.Mp3, result.Format);
    }
}
